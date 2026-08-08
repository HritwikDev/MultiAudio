using System.ComponentModel;
using System.Runtime.CompilerServices;
using NAudio.CoreAudioApi;

namespace MultiOutputAudio
{
    public sealed class DeviceItem : INotifyPropertyChanged
    {
        public MMDevice Device { get; }
        public string Name => Device.FriendlyName;
        public string Id => Device.ID;

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(); }
        }

        private double _volume = 1.0;
        public double Volume
        {
            get => _volume;
            set { _volume = value; OnPropertyChanged(); }
        }

        public DeviceItem(MMDevice device) => Device = device;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
