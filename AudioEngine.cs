using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MultiOutputAudio
{
    /// <summary>
    /// Per-device channel routing. Stereo passes the captured left/right through
    /// unchanged; the other modes fold both channels down to a single signal and
    /// write it to both output channels, so the device format never has to change.
    /// </summary>
    public enum ChannelMode
    {
        Stereo,
        Mono,
        LeftOnly,
        RightOnly
    }

    /// <summary>
    /// Sits between the jitter buffer and the volume stage. Rewrites samples in place
    /// per the selected ChannelMode; cheap enough to run on every audio callback.
    /// Mode is settable live so the UI can flip it while a device is playing.
    /// </summary>
    public sealed class ChannelModeSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;

        public ChannelMode Mode { get; set; }
        public WaveFormat WaveFormat => _source.WaveFormat;

        public ChannelModeSampleProvider(ISampleProvider source, ChannelMode mode = ChannelMode.Stereo)
        {
            _source = source;
            Mode = mode;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int samplesRead = _source.Read(buffer, offset, count);

            // Routing only applies to interleaved stereo sources; anything else passes through.
            if (Mode == ChannelMode.Stereo || WaveFormat.Channels != 2)
                return samplesRead;

            for (int i = 0; i < samplesRead - 1; i += 2)
            {
                float left = buffer[offset + i];
                float right = buffer[offset + i + 1];

                float value = Mode switch
                {
                    ChannelMode.Mono => (left + right) * 0.5f,
                    ChannelMode.LeftOnly => left,
                    ChannelMode.RightOnly => right,
                    _ => left
                };

                buffer[offset + i] = value;
                buffer[offset + i + 1] = value;
            }

            return samplesRead;
        }
    }

    /// <summary>
    /// One physical output device: its own jitter buffer + channel routing + volume
    /// stage + WASAPI render client. Kept isolated per device so one slow/busy device
    /// can never stall the others.
    /// </summary>
    public sealed class OutputChannel : IDisposable
    {
        public MMDevice Device { get; }
        public string Name => Device.FriendlyName;

        private readonly BufferedWaveProvider _buffer;
        private readonly ChannelModeSampleProvider _channelModeProvider;
        private readonly VolumeSampleProvider _volumeProvider;
        private readonly WasapiOut _output;
        private volatile bool _disposed;

        /// <summary>Raised when playback ends with an error (not on a normal Stop).</summary>
        public event EventHandler<Exception?>? PlaybackStopped;

        public float Volume
        {
            get => _volumeProvider.Volume;
            set => _volumeProvider.Volume = Math.Clamp(value, 0f, 1f);
        }

        public ChannelMode ChannelMode
        {
            get => _channelModeProvider.Mode;
            set => _channelModeProvider.Mode = value;
        }

        public OutputChannel(MMDevice device, WaveFormat sourceFormat, ChannelMode channelMode = ChannelMode.Stereo, int latencyMs = 50)
        {
            Device = device;

            // ~500ms of headroom absorbs scheduling jitter between the N render threads
            // without audible drift; incoming samples are dropped instead of blocking
            // capture. ReadFully stays on so underruns render as silence, not gaps.
            _buffer = new BufferedWaveProvider(sourceFormat)
            {
                DiscardOnBufferOverflow = true,
                ReadFully = true,
                BufferDuration = TimeSpan.FromMilliseconds(500)
            };

            _channelModeProvider = new ChannelModeSampleProvider(_buffer.ToSampleProvider(), channelMode);
            _volumeProvider = new VolumeSampleProvider(_channelModeProvider);

            WasapiOut? output = null;
            try
            {
                output = new WasapiOut(device, AudioClientShareMode.Shared, true, latencyMs);
                output.Init(_volumeProvider);
            }
            catch (Exception ex)
            {
                try { output?.Dispose(); } catch { /* best effort */ }
                throw new InvalidOperationException(
                    $"\"{device.FriendlyName}\" could not be opened as an output ({ex.Message}).", ex);
            }

            _output = output;
            _output.PlaybackStopped += OnOutputPlaybackStopped;
        }

        public void Start() => _output.Play();

        public void Feed(byte[] buffer, int bytesRecorded)
        {
            if (_disposed) return;
            _buffer.AddSamples(buffer, 0, bytesRecorded);
        }

        private void OnOutputPlaybackStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception != null)
                PlaybackStopped?.Invoke(this, e.Exception);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _output.PlaybackStopped -= OnOutputPlaybackStopped;
            try { _output.Stop(); } catch { /* already stopped */ }
            _output.Dispose();
        }
    }

    /// <summary>
    /// Captures loopback audio from one "source" render device and mirrors it live
    /// to any number of target render devices.
    /// </summary>
    public sealed class MultiOutputAudioEngine : IDisposable
    {
        private WasapiLoopbackCapture? _capture;
        private OutputChannel[] _channels = Array.Empty<OutputChannel>();
        private bool _stopRequested;

        public bool IsRunning { get; private set; }

        /// <summary>
        /// Raised on the UI thread when capture or one output stops unexpectedly.
        /// The message is written for the user and can be shown as-is.
        /// </summary>
        public event Action<string>? PlaybackStopped;

        public static MMDeviceEnumerator CreateEnumerator() => new MMDeviceEnumerator();

        public static IReadOnlyList<MMDevice> GetActiveOutputDevices()
        {
            using var enumerator = CreateEnumerator();
            return enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        }

        public static MMDevice? GetDefaultOutputDevice()
        {
            try
            {
                using var enumerator = CreateEnumerator();
                return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch
            {
                // No playback device (or no default role configured) - callers fall back to the first device.
                return null;
            }
        }

        public void Start(MMDevice sourceDevice, IEnumerable<(MMDevice Device, ChannelMode ChannelMode)> targetDevices, int latencyMs = 50)
        {
            if (sourceDevice == null) throw new ArgumentNullException(nameof(sourceDevice));
            if (targetDevices == null) throw new ArgumentNullException(nameof(targetDevices));

            // One channel per device; silently ignore duplicate rows.
            var targets = targetDevices
                .Where(t => t.Device != null)
                .GroupBy(t => t.Device.ID, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            if (targets.Count == 0)
                throw new InvalidOperationException("Select at least one output device.");

            if (targets.Any(t => string.Equals(t.Device.ID, sourceDevice.ID, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException(
                    "The source device can't also be an output - that would create a feedback loop.");

            Stop();
            _stopRequested = false;

            WasapiLoopbackCapture? capture = null;
            var channels = new List<OutputChannel>();
            try
            {
                capture = new WasapiLoopbackCapture(sourceDevice);
                var format = capture.WaveFormat;

                foreach (var target in targets)
                {
                    var channel = new OutputChannel(target.Device, format, target.ChannelMode, latencyMs);
                    channel.PlaybackStopped += Channel_PlaybackStopped;
                    channels.Add(channel);
                }

                Volatile.Write(ref _channels, channels.ToArray());
                foreach (var channel in channels) channel.Start();

                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                _capture = capture;
                capture.StartRecording();
                IsRunning = true;
            }
            catch (Exception ex)
            {
                if (capture != null)
                {
                    capture.DataAvailable -= OnDataAvailable;
                    capture.RecordingStopped -= OnRecordingStopped;
                }

                Interlocked.Exchange(ref _channels, Array.Empty<OutputChannel>());
                foreach (var channel in channels)
                {
                    channel.PlaybackStopped -= Channel_PlaybackStopped;
                    try { channel.Dispose(); } catch { /* best effort */ }
                }
                try { capture?.Dispose(); } catch { /* best effort */ }

                IsRunning = false;
                throw new InvalidOperationException($"Could not start mirroring: {ex.Message}", ex);
            }
        }

        private void OnDataAvailable(object? sender, WaveInEventArgs e)
        {
            // Fan-out: every active channel gets the same buffer, same instant.
            // The snapshot is swapped atomically in Stop(), so this never races with disposal.
            var channels = Volatile.Read(ref _channels);
            foreach (var channel in channels)
            {
                channel.Feed(e.Buffer, e.BytesRecorded);
            }
        }

        private void OnRecordingStopped(object? sender, StoppedEventArgs e)
        {
            if (_stopRequested) return;

            IsRunning = false;
            StopChannels();
            PlaybackStopped?.Invoke(e.Exception != null
                ? $"Audio capture stopped: {e.Exception.Message}"
                : "Audio capture stopped. The source device may have been disconnected or changed.");
        }

        private void Channel_PlaybackStopped(object? sender, Exception? ex)
        {
            if (ex == null || _stopRequested) return;

            IsRunning = false;
            var name = (sender as OutputChannel)?.Name ?? "An output device";
            PlaybackStopped?.Invoke($"\"{name}\" stopped unexpectedly: {ex.Message}");
        }

        public void SetVolume(string deviceId, float volume)
        {
            var channel = Volatile.Read(ref _channels).FirstOrDefault(c => c.Device.ID == deviceId);
            if (channel != null) channel.Volume = volume;
        }

        public void SetChannelMode(string deviceId, ChannelMode mode)
        {
            var channel = Volatile.Read(ref _channels).FirstOrDefault(c => c.Device.ID == deviceId);
            if (channel != null) channel.ChannelMode = mode;
        }

        public void Stop()
        {
            _stopRequested = true;

            var capture = _capture;
            _capture = null;
            if (capture != null)
            {
                capture.DataAvailable -= OnDataAvailable;
                capture.RecordingStopped -= OnRecordingStopped;
                try { capture.StopRecording(); } catch { /* already stopped */ }
                try { capture.Dispose(); } catch { /* already disposed */ }
            }

            StopChannels();
            IsRunning = false;
        }

        private void StopChannels()
        {
            var channels = Interlocked.Exchange(ref _channels, Array.Empty<OutputChannel>());
            foreach (var channel in channels)
            {
                channel.PlaybackStopped -= Channel_PlaybackStopped;
                try { channel.Dispose(); } catch { /* best effort */ }
            }
        }

        public void Dispose() => Stop();
    }
}
