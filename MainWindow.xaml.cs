using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using NAudio.CoreAudioApi;

namespace MultiOutputAudio
{
    public partial class MainWindow : Window
    {
        private readonly MultiOutputAudioEngine _engine = new();
        private readonly ObservableCollection<DeviceItem> _sources = new();
        private readonly ObservableCollection<DeviceItem> _targets = new();

        public MainWindow()
        {
            InitializeComponent();
            SourceComboBox.ItemsSource = _sources;
            TargetListView.ItemsSource = _targets;
            LoadDevices();
            Closing += MainWindow_Closing;
        }

        private void LoadDevices()
        {
            _sources.Clear();
            _targets.Clear();

            var devices = MultiOutputAudioEngine.GetActiveOutputDevices();
            var defaultDevice = MultiOutputAudioEngine.GetDefaultOutputDevice();

            foreach (var device in devices)
            {
                _sources.Add(new DeviceItem(device));

                var targetItem = new DeviceItem(device);
                targetItem.PropertyChanged += TargetItem_PropertyChanged;
                _targets.Add(targetItem);
            }

            var defaultInSources = _sources.FirstOrDefault(d => d.Id == defaultDevice.ID);
            SourceComboBox.SelectedItem = defaultInSources ?? _sources.FirstOrDefault();
        }

        private void TargetItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not DeviceItem item) return;
            if (e.PropertyName == nameof(DeviceItem.Volume) && _engine.IsRunning)
            {
                _engine.SetVolume(item.Id, (float)item.Volume);
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning) return; // avoid swapping devices mid-stream
            LoadDevices();
        }

        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
            var source = (SourceComboBox.SelectedItem as DeviceItem)?.Device;
            var selectedTargets = _targets.Where(t => t.IsSelected).Select(t => t.Device).ToList();

            if (source == null)
            {
                StatusText.Text = "Pick a source device first.";
                return;
            }
            if (selectedTargets.Count == 0)
            {
                StatusText.Text = "Select at least one target device.";
                return;
            }

            try
            {
                _engine.Start(source, selectedTargets);

                foreach (var target in _targets.Where(t => t.IsSelected))
                {
                    _engine.SetVolume(target.Id, (float)target.Volume);
                }

                StatusText.Text = $"Mirroring \"{source.FriendlyName}\" to {selectedTargets.Count} device(s).";
                StartButton.IsEnabled = false;
                StopButton.IsEnabled = true;
                RefreshButton.IsEnabled = false;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Failed to start: {ex.Message}";
                _engine.Stop();
            }
        }

        private void StopButton_Click(object sender, RoutedEventArgs e)
        {
            _engine.Stop();
            StatusText.Text = "Idle";
            StartButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            RefreshButton.IsEnabled = true;
        }

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            _engine.Dispose();
        }
    }
}
