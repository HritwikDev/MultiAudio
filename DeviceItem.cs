using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using NAudio.CoreAudioApi;

namespace MultiOutputAudio
{
    /// <summary>
    /// A human-readable entry for the per-device output-mode picker.
    /// The enum itself stays free of UI text so the audio layer has no display concerns.
    /// </summary>
    public sealed class ChannelModeOption
    {
        public ChannelMode Mode { get; }
        public string Label { get; }

        public ChannelModeOption(ChannelMode mode, string label)
        {
            Mode = mode;
            Label = label;
        }

        // Used by UI Automation (and any text fallback) instead of the type name.
        public override string ToString() => Label;
    }

    /// <summary>
    /// Bindable row for one playback device. The same instance is used by the source
    /// picker and the output list, so selection, volume and routing mode stay in sync.
    /// </summary>
    public sealed class DeviceItem : INotifyPropertyChanged
    {
        /// <summary>Backs the per-row output-mode ComboBox; one shared list for every row.</summary>
        public static IReadOnlyList<ChannelModeOption> ChannelModes { get; } = new[]
        {
            new ChannelModeOption(ChannelMode.Stereo, "Stereo"),
            new ChannelModeOption(ChannelMode.Mono, "Mono"),
            new ChannelModeOption(ChannelMode.LeftOnly, "Left only"),
            new ChannelModeOption(ChannelMode.RightOnly, "Right only")
        };

        public MMDevice Device { get; }
        public string Name => Device.FriendlyName;
        public string Id => Device.ID;

        private bool _isSelected;
        private bool _isSource;
        private bool _isLocked;
        private double _volume = 1.0;
        private ChannelMode _channelMode = ChannelMode.Stereo;

        public DeviceItem(MMDevice device) => Device = device;

        // Used by UI Automation (and any text fallback) instead of the type name.
        public override string ToString() => Name;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                // The source device can never be an output: that would capture and
                // re-render our own audio, producing a feedback loop.
                if (value && !CanToggle) return;
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEditable));
                OnPropertyChanged(nameof(Summary));
            }
        }

        public bool IsSource
        {
            get => _isSource;
            set
            {
                if (_isSource == value) return;
                _isSource = value;
                if (value && _isSelected)
                {
                    _isSelected = false;
                    OnPropertyChanged(nameof(IsSelected));
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanToggle));
                OnPropertyChanged(nameof(IsEditable));
                OnPropertyChanged(nameof(Summary));
            }
        }

        public bool IsLocked
        {
            get => _isLocked;
            set
            {
                if (_isLocked == value) return;
                _isLocked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanToggle));
                OnPropertyChanged(nameof(IsEditable));
            }
        }

        /// <summary>True when the checkbox may be toggled (not the source, not mirroring).</summary>
        public bool CanToggle => !IsSource && !IsLocked;

        /// <summary>True when routing mode and volume can be edited for this row.</summary>
        public bool IsEditable => !IsSource && IsSelected;

        public double Volume
        {
            get => _volume;
            set
            {
                var clamped = Math.Clamp(value, 0.0, 1.0);
                if (Math.Abs(_volume - clamped) < 0.0001) return;
                _volume = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Summary));
            }
        }

        public ChannelMode ChannelMode
        {
            get => _channelMode;
            set
            {
                if (_channelMode == value) return;
                _channelMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ChannelModeLabel));
                OnPropertyChanged(nameof(Summary));
            }
        }

        public string ChannelModeLabel =>
            ChannelModes.First(option => option.Mode == _channelMode).Label;

        public string Summary => IsSource
            ? "Used as the audio source — not mirrored to itself"
            : $"{ChannelModeLabel} · {Volume:P0}";

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
