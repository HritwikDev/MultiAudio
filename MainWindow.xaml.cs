using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace MultiOutputAudio
{
    public partial class MainWindow : Window
    {
        private readonly MultiOutputAudioEngine _engine = new();
        private readonly ObservableCollection<DeviceItem> _devices = new();

        private AppTheme _windowTheme;
        private bool _syncingThemeToggle;
        private double _scrollAnimFrom;
        private double _scrollAnimTo;
        private double _lastScrollOffset;
        private DateTime _scrollAnimStart;
        private bool _scrollAnimating;
        private const double SmoothScrollMilliseconds = 280;

        private enum StatusTone
        {
            Idle,
            Running,
            Warning,
            Error
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public MainWindow()
        {
            InitializeComponent();

            // Apply the saved (or Windows) palette before the first frame is shown, so dark
            // mode users never see a white flash on startup.
            _windowTheme = ThemeManager.LoadPreference();
            _syncingThemeToggle = true;
            ThemeToggle.IsChecked = _windowTheme == AppTheme.Dark;
            _syncingThemeToggle = false;
            ThemeManager.Apply(_windowTheme);

            SourceComboBox.ItemsSource = _devices;
            TargetsItemsControl.ItemsSource = _devices;

            _engine.PlaybackStopped += Engine_PlaybackStopped;

            LoadDevices();
            Closing += MainWindow_Closing;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ApplyTitleBarTheme(_windowTheme);
        }

        // ============================ Theme ============================

        private void ThemeToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingThemeToggle) return;

            var theme = ThemeToggle.IsChecked == true ? AppTheme.Dark : AppTheme.Light;
            if (theme == _windowTheme) return;

            SwitchTheme(theme, animate: true);
            ThemeManager.SavePreference(theme);
        }

        private void SwitchTheme(AppTheme theme, bool animate)
        {
            _windowTheme = theme;
            ApplyTitleBarTheme(theme);

            if (!animate || !IsLoaded)
            {
                ThemeManager.Apply(theme);
                return;
            }

            try
            {
                var dpi = VisualTreeHelper.GetDpi(RootLayout);
                var width = (int)Math.Ceiling(RootLayout.ActualWidth * dpi.DpiScaleX);
                var height = (int)Math.Ceiling(RootLayout.ActualHeight * dpi.DpiScaleY);

                if (width <= 0 || height <= 0)
                {
                    ThemeManager.Apply(theme);
                    return;
                }

                // Snapshot the current look, swap the palette underneath, then crossfade the
                // snapshot away so the colour change glides instead of snapping.
                ThemeFadeImage.BeginAnimation(OpacityProperty, null);
                ThemeFadeImage.Visibility = Visibility.Collapsed;

                var snapshot = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                snapshot.Render(RootLayout);
                snapshot.Freeze();
                ThemeFadeImage.Source = snapshot;

                ThemeManager.Apply(theme);

                ThemeFadeImage.Visibility = Visibility.Visible;
                ThemeFadeImage.Opacity = 1;

                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(320))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
                };
                fade.Completed += (_, _) =>
                {
                    if (ReferenceEquals(ThemeFadeImage.Source, snapshot))
                    {
                        ThemeFadeImage.Visibility = Visibility.Collapsed;
                        ThemeFadeImage.Source = null;
                    }
                };
                ThemeFadeImage.BeginAnimation(OpacityProperty, fade);
            }
            catch
            {
                ThemeFadeImage.Visibility = Visibility.Collapsed;
                ThemeFadeImage.Source = null;
                ThemeManager.Apply(theme);
            }
        }

        private void ApplyTitleBarTheme(AppTheme theme)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            var dark = theme == AppTheme.Dark ? 1 : 0;
            // 20 is DWMWA_USE_IMMERSIVE_DARK_MODE on Windows 10 2004+ / Windows 11;
            // 19 is the attribute number on earlier Windows 10 builds.
            if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
        }

        // ============================ Smooth wheel scrolling ============================

        private void ContentScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Delta == 0 || ContentScrollViewer.ScrollableHeight <= 0)
                return;

            e.Handled = true;

            // Accumulate from the pending target so repeated notches glide in one motion.
            var baseOffset = _scrollAnimating ? _scrollAnimTo : ContentScrollViewer.VerticalOffset;
            var delta = -(e.Delta / 120.0) * 108.0;
            StartSmoothScroll(baseOffset + delta);
        }

        private void StartSmoothScroll(double target)
        {
            _scrollAnimFrom = ContentScrollViewer.VerticalOffset;
            _scrollAnimTo = Math.Clamp(target, 0, ContentScrollViewer.ScrollableHeight);
            if (Math.Abs(_scrollAnimTo - _scrollAnimFrom) < 0.5)
                return;

            _scrollAnimStart = DateTime.UtcNow;
            if (!_scrollAnimating)
            {
                _scrollAnimating = true;
                CompositionTarget.Rendering += OnSmoothScrollFrame;
            }
        }

        private void OnSmoothScrollFrame(object? sender, EventArgs e)
        {
            var progress = Math.Min(1.0, (DateTime.UtcNow - _scrollAnimStart).TotalMilliseconds / SmoothScrollMilliseconds);
            var eased = 1 - Math.Pow(1 - progress, 3);
            var offset = _scrollAnimFrom + (_scrollAnimTo - _scrollAnimFrom) * eased;

            _lastScrollOffset = offset;
            ContentScrollViewer.ScrollToVerticalOffset(offset);

            if (progress >= 1)
                StopSmoothScroll();
        }

        private void StopSmoothScroll()
        {
            if (!_scrollAnimating) return;
            _scrollAnimating = false;
            CompositionTarget.Rendering -= OnSmoothScrollFrame;
        }

        private void ContentScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (!_scrollAnimating) return;

            // The layout changed under us — let the browser clamp the offset itself.
            if (Math.Abs(e.ExtentHeightChange) > 0.01 || Math.Abs(e.ViewportHeightChange) > 0.01)
            {
                StopSmoothScroll();
                return;
            }

            // The user grabbed the scrollbar: stop animating and hand control back.
            if (Math.Abs(e.VerticalOffset - _lastScrollOffset) > 1.5)
                StopSmoothScroll();
        }

        // ============================ Devices ============================

        private void LoadDevices()
        {
            // Remember what the user had picked so a refresh does not wipe their setup.
            var saved = _devices.ToDictionary(
                device => device.Id,
                device => (device.IsSelected, device.Volume, device.ChannelMode),
                StringComparer.OrdinalIgnoreCase);
            var previousSourceId = (SourceComboBox.SelectedItem as DeviceItem)?.Id;
            var oldItems = _devices.ToList();

            foreach (var device in oldItems)
                device.PropertyChanged -= Device_PropertyChanged;

            // Detach the selection first, then release the old COM objects once WPF has
            // finished tearing down the containers that were bound to them.
            SourceComboBox.SelectedItem = null;
            _devices.Clear();
            if (oldItems.Count > 0)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background,
                    new Action(() => DisposeDevices(oldItems)));
            }

            IReadOnlyList<MMDevice> devices;
            try
            {
                devices = MultiOutputAudioEngine.GetActiveOutputDevices();
            }
            catch (Exception ex)
            {
                SetStatus("Device error", StatusTone.Error);
                ShowStatus($"Could not read playback devices: {ex.Message}", isError: true);
                UpdateEmptyState();
                UpdateSelectionState();
                return;
            }

            var defaultDevice = MultiOutputAudioEngine.GetDefaultOutputDevice();

            foreach (var device in devices)
            {
                var item = new DeviceItem(device);

                if (saved.TryGetValue(item.Id, out var state))
                {
                    item.Volume = state.Volume;
                    item.ChannelMode = state.ChannelMode;
                    item.IsSelected = state.IsSelected;
                }

                item.PropertyChanged += Device_PropertyChanged;
                _devices.Add(item);
            }

            var desiredSource =
                _devices.FirstOrDefault(d => string.Equals(d.Id, previousSourceId, StringComparison.OrdinalIgnoreCase))
                ?? _devices.FirstOrDefault(d => defaultDevice != null &&
                                                string.Equals(d.Id, defaultDevice.ID, StringComparison.OrdinalIgnoreCase))
                ?? _devices.FirstOrDefault();

            SourceComboBox.SelectedItem = desiredSource;

            // The descriptor used only to pick the default is a separate COM object from the
            // enumerated list items, so it can be released now.
            try { defaultDevice?.Dispose(); } catch { /* best effort */ }

            UpdateSourceFlags();
            UpdateEmptyState();
            UpdateSelectionState();

            if (_devices.Count == 0)
            {
                SetStatus("No devices", StatusTone.Warning);
                ShowStatus("No active playback devices were found. Connect a speaker or headphones, then press Refresh devices.",
                    isError: false);
            }
            else if (!_engine.IsRunning)
            {
                SetStatus("Idle", StatusTone.Idle);
                ShowStatus($"Found {_devices.Count} playback device{(_devices.Count == 1 ? "" : "s")}. " +
                           "Pick your outputs to begin.", isError: false);
            }
        }

        private void SourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_engine.IsRunning) return;
            UpdateSourceFlags();
            UpdateSelectionState();
        }

        private void Device_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not DeviceItem item) return;

            switch (e.PropertyName)
            {
                case nameof(DeviceItem.Volume):
                    if (_engine.IsRunning && item.IsSelected && !item.IsSource)
                        _engine.SetVolume(item.Id, (float)item.Volume);
                    break;

                case nameof(DeviceItem.ChannelMode):
                    if (_engine.IsRunning && item.IsSelected && !item.IsSource)
                        _engine.SetChannelMode(item.Id, item.ChannelMode);
                    break;

                case nameof(DeviceItem.IsSelected):
                    UpdateSelectionState();
                    break;
            }
        }

        private void UpdateSourceFlags()
        {
            var source = SourceComboBox.SelectedItem as DeviceItem;

            foreach (var device in _devices)
            {
                device.IsSource = source != null &&
                                  string.Equals(device.Id, source.Id, StringComparison.OrdinalIgnoreCase);
            }

            SourceHintText.Text = source == null
                ? "Pick the device whose audio you want to mirror."
                : $"Listening to “{source.Name}”. It is skipped as an output to prevent feedback.";
        }

        private void UpdateEmptyState()
        {
            var none = _devices.Count == 0;
            NoTargetsText.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            TargetsItemsControl.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateSelectionState()
        {
            var available = _devices.Count(device => !device.IsSource);
            var selected = _devices.Count(device => device.IsSelected && !device.IsSource);

            SelectionSummaryText.Text = available == 0
                ? "No outputs available"
                : $"{selected} of {available} selected";

            StartButton.IsEnabled = !_engine.IsRunning && selected > 0 && SourceComboBox.SelectedItem != null;
            SelectAllButton.IsEnabled = !_engine.IsRunning && available > 0;
            ClearButton.IsEnabled = !_engine.IsRunning && selected > 0;
        }

        private void SelectAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning) return;
            foreach (var device in _devices.Where(device => !device.IsSource))
                device.IsSelected = true;
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning) return;
            foreach (var device in _devices)
                device.IsSelected = false;
        }

        // ============================ Mirroring ============================

        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning) return;

            var source = SourceComboBox.SelectedItem as DeviceItem;
            if (source == null)
            {
                SetStatus("Pick a source", StatusTone.Warning);
                ShowStatus("Choose a source device first.", isError: false);
                return;
            }

            var targets = _devices.Where(device => device.IsSelected && !device.IsSource).ToList();
            if (targets.Count == 0)
            {
                SetStatus("Pick outputs", StatusTone.Warning);
                ShowStatus("Select at least one output device.", isError: false);
                return;
            }

            try
            {
                _engine.Start(source.Device, targets.Select(target => (target.Device, target.ChannelMode)));

                // The sliders may have been adjusted before Start, so push current values now.
                foreach (var target in targets)
                    _engine.SetVolume(target.Id, (float)target.Volume);

                SetMirroringUi(true);
                SetStatus("Mirroring", StatusTone.Running);
                ShowStatus($"Mirroring to {targets.Count} device{(targets.Count == 1 ? "" : "s")}. " +
                           "Adjust volume or routing at any time.", isError: false);
            }
            catch (Exception ex)
            {
                _engine.Stop();
                SetMirroringUi(false);
                SetStatus("Couldn't start", StatusTone.Error);
                ShowStatus(ex.Message, isError: true);
            }
        }

        private void StopButton_Click(object sender, RoutedEventArgs e)
        {
            _engine.Stop();
            SetMirroringUi(false);
            SetStatus("Idle", StatusTone.Idle);
            ShowStatus("Stopped. Your devices are back to normal.", isError: false);
        }

        private void SetMirroringUi(bool running)
        {
            foreach (var device in _devices)
                device.IsLocked = running;

            SourceComboBox.IsEnabled = !running;
            RefreshButton.IsEnabled = !running;
            StopButton.IsEnabled = running;

            UpdateSelectionState();
        }

        private void Engine_PlaybackStopped(string message)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _engine.Stop();
                SetMirroringUi(false);
                SetStatus("Stopped", StatusTone.Error);
                ShowStatus(message, isError: true);
            }));
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning) return;
            LoadDevices();
        }

        // ============================ Status ============================

        private void ShowStatus(string message, bool isError)
        {
            StatusText.Text = message;
            // Resource references follow the active palette when the theme changes.
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DangerBrush" : "SubtleInkBrush");
        }

        private void SetStatus(string text, StatusTone tone)
        {
            StatusPillText.Text = text;

            string dotKey;
            string backgroundKey;
            string textKey;

            switch (tone)
            {
                case StatusTone.Running:
                    dotKey = "SuccessBrush";
                    backgroundKey = "SuccessSoftBrush";
                    textKey = "SuccessBrush";
                    break;
                case StatusTone.Warning:
                    dotKey = "WarningBrush";
                    backgroundKey = "WarningSoftBrush";
                    textKey = "WarningBrush";
                    break;
                case StatusTone.Error:
                    dotKey = "DangerBrush";
                    backgroundKey = "DangerSoftBrush";
                    textKey = "DangerBrush";
                    break;
                default:
                    dotKey = "MutedBrush";
                    backgroundKey = "SurfaceAltBrush";
                    textKey = "SubtleInkBrush";
                    break;
            }

            StatusDot.SetResourceReference(Shape.FillProperty, dotKey);
            StatusPill.SetResourceReference(Border.BackgroundProperty, backgroundKey);
            StatusPillText.SetResourceReference(TextBlock.ForegroundProperty, textKey);
        }

        private static void DisposeDevices(IEnumerable<DeviceItem> items)
        {
            foreach (var device in items.Select(item => item.Device).Distinct())
            {
                try { device.Dispose(); } catch { /* best effort */ }
            }
        }

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            StopSmoothScroll();
            _engine.PlaybackStopped -= Engine_PlaybackStopped;
            _engine.Dispose();
        }
    }
}
