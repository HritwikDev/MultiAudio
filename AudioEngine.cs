using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MultiOutputAudio
{
    /// <summary>
    /// One physical output device: its own jitter buffer + volume stage + WASAPI render client.
    /// Kept isolated per device so one slow/busy device can never stall the others.
    /// </summary>
    public sealed class OutputChannel : IDisposable
    {
        public MMDevice Device { get; }

        private readonly BufferedWaveProvider _buffer;
        private readonly VolumeSampleProvider _volumeProvider;
        private readonly WasapiOut _output;

        public float Volume
        {
            get => _volumeProvider.Volume;
            set => _volumeProvider.Volume = Math.Clamp(value, 0f, 1f);
        }

        public OutputChannel(MMDevice device, WaveFormat sourceFormat, int latencyMs = 50)
        {
            Device = device;

            // ~500ms of headroom absorbs scheduling jitter between the N render threads
            // without audible drift; oldest samples are dropped instead of blocking capture.
            _buffer = new BufferedWaveProvider(sourceFormat)
            {
                DiscardOnBufferOverflow = true,
                BufferDuration = TimeSpan.FromMilliseconds(500)
            };

            _volumeProvider = new VolumeSampleProvider(_buffer.ToSampleProvider());

            _output = new WasapiOut(device, AudioClientShareMode.Shared, true, latencyMs);
            _output.Init(_volumeProvider);
        }

        public void Start() => _output.Play();

        public void Feed(byte[] buffer, int bytesRecorded) => _buffer.AddSamples(buffer, 0, bytesRecorded);

        public void Dispose()
        {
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
        private readonly List<OutputChannel> _channels = new();

        public bool IsRunning { get; private set; }

        public static MMDeviceEnumerator CreateEnumerator() => new MMDeviceEnumerator();

        public static IReadOnlyList<MMDevice> GetActiveOutputDevices()
        {
            using var enumerator = CreateEnumerator();
            return enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        }

        public static MMDevice GetDefaultOutputDevice()
        {
            using var enumerator = CreateEnumerator();
            return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }

        public void Start(MMDevice sourceDevice, IEnumerable<MMDevice> targetDevices, int latencyMs = 50)
        {
            if (IsRunning) Stop();

            _capture = new WasapiLoopbackCapture(sourceDevice);
            var format = _capture.WaveFormat;

            foreach (var device in targetDevices)
            {
                var channel = new OutputChannel(device, format, latencyMs);
                channel.Start();
                _channels.Add(channel);
            }

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += (_, _) => IsRunning = false;
            _capture.StartRecording();
            IsRunning = true;
        }

        private void OnDataAvailable(object? sender, WaveInEventArgs e)
        {
            // Fan-out: every active channel gets the same buffer, same instant.
            foreach (var channel in _channels)
            {
                channel.Feed(e.Buffer, e.BytesRecorded);
            }
        }

        public void SetVolume(string deviceId, float volume)
        {
            var channel = _channels.FirstOrDefault(c => c.Device.ID == deviceId);
            if (channel != null) channel.Volume = volume;
        }

        public void Stop()
        {
            if (_capture != null)
            {
                _capture.DataAvailable -= OnDataAvailable;
                try { _capture.StopRecording(); } catch { /* already stopped */ }
                _capture.Dispose();
                _capture = null;
            }

            foreach (var channel in _channels) channel.Dispose();
            _channels.Clear();
            IsRunning = false;
        }

        public void Dispose() => Stop();
    }
}
