using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using WaveSync.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using MessageBox = System.Windows.MessageBox;

namespace WaveSync.Wpf;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    private readonly AudioEngineService _service;
    private readonly DispatcherTimer _telemetryTimer;
    private readonly TrayIconManager _trayManager;
    private bool _isExiting = false;
    public ObservableCollection<DeviceItem> Devices { get; } = [];

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var helper = new WindowInteropHelper(this);
            int darkMode = 1;
            DwmSetWindowAttribute(helper.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
        }
        catch { }
    }

    public MainWindow()
    {
        InitializeComponent();

        DevicesList.ItemsSource = Devices;
        _service = new AudioEngineService();
        _trayManager = new TrayIconManager(this);

        _service.DeviceEventOccurred += (id, eventType) =>
        {
            Dispatcher.Invoke(() =>
            {
                StatusText.Text = $"⚡ [Hardware Event] {eventType} — Device: {id}";
                LoadDevices();
            });
        };

        _telemetryTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _telemetryTimer.Tick += OnTelemetryTick;

        LoadDevices();
    }

    private void LoadDevices()
    {
        try
        {
            _service.RefreshDevices();
            var list = _service.GetDevices();

            // Preserve selection, volume, and delay if previously present
            var prevDevices = Devices.ToDictionary(d => d.Id, d => (d.IsSelected, d.VolumePercent, d.DelayMs));

            Devices.Clear();
            foreach (var dev in list)
            {
                bool isSelected = prevDevices.TryGetValue(dev.Id, out var prev)
                    ? prev.IsSelected
                    : (dev.IsDefault || Devices.Count < 2);

                double vol = prevDevices.TryGetValue(dev.Id, out prev) ? prev.VolumePercent : 100;
                double delay = prevDevices.TryGetValue(dev.Id, out prev) ? prev.DelayMs : 0;

                Devices.Add(new DeviceItem
                {
                    Id = dev.Id,
                    Name = dev.Name,
                    IsDefault = dev.IsDefault,
                    IsSelected = isSelected,
                    VolumePercent = vol,
                    DelayMs = delay
                });
            }

            if (!_service.IsRunning)
            {
                StatusText.Text = $"Ready — {Devices.Count} devices available. Select devices and click Start.";
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        LoadDevices();
    }

    private void OnDeviceSelectionChanged(object sender, RoutedEventArgs e)
    {
        // If already running, add/remove from engine
        if (_service.IsRunning && sender is FrameworkElement fe && fe.DataContext is DeviceItem item)
        {
            if (item.IsSelected)
            {
                _service.AddOutput(item.Id);
                _service.SetVolume(item.Id, (float)(item.VolumePercent / 100.0));
                _service.SetDelay(item.Id, (uint)Math.Round(item.DelayMs));
            }
            else
            {
                _service.RemoveOutput(item.Id);
            }
        }
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is DeviceItem item)
        {
            if (_service.IsRunning)
            {
                _service.SetVolume(item.Id, (float)(e.NewValue / 100.0));
            }
        }
    }

    private void OnDelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is DeviceItem item)
        {
            if (_service.IsRunning)
            {
                _service.SetDelay(item.Id, (uint)Math.Round(e.NewValue));
            }
        }
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_service.IsRunning)
            {
                var selected = Devices.Where(d => d.IsSelected).ToList();
                if (selected.Count == 0)
                {
                    MessageBox.Show("Please select at least one device to play through.", "WaveSync", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                foreach (var item in selected)
                {
                    _service.AddOutput(item.Id);
                    _service.SetVolume(item.Id, (float)(item.VolumePercent / 100.0));
                    _service.SetDelay(item.Id, (uint)Math.Round(item.DelayMs));
                }

                _service.Start();
                _telemetryTimer.Start();

                ActionBtnIcon.Text = "⏹";
                ActionBtnText.Text = "Stop Multi-Output";
                ActionBtn.Background = new SolidColorBrush(Color.FromRgb(229, 57, 53)); // Red
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0, 230, 118)); // Green
                StatusText.Text = "Active — Audio is streaming simultaneously to all selected speakers!";
                StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0, 230, 118));
            }
            else
            {
                _service.Stop();
                _telemetryTimer.Stop();

                ActionBtnIcon.Text = "▶";
                ActionBtnText.Text = "Start Multi-Output";
                ActionBtn.Background = new LinearGradientBrush(
                    Color.FromRgb(124, 77, 255),
                    Color.FromRgb(0, 229, 255),
                    new Point(0, 0),
                    new Point(1, 0)
                );
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0, 229, 255)); // Cyan
                StatusText.Text = "Stopped — Ready to start.";
                StatusText.Foreground = new SolidColorBrush(Color.FromRgb(176, 190, 208));
                TelemetryText.Text = "Frames: 0  •  Sample Rate: 48,000 Hz  •  Active Outputs: 0  •  Underruns: 0";
            }

            _trayManager.UpdateSyncState(_service.IsRunning);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed: {ex.Message}", "WaveSync Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void ToggleSync()
    {
        Dispatcher.Invoke(() =>
        {
            OnActionClick(this, new RoutedEventArgs());
        });
    }

    public void ExitApplication()
    {
        _isExiting = true;
        _telemetryTimer.Stop();
        if (_service.IsRunning)
        {
            _service.Stop();
        }
        _service.Dispose();
        _trayManager.Dispose();
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            _trayManager.NotifyMinimizedToTray();
            return;
        }
        base.OnClosing(e);
    }

    private void OnTelemetryTick(object? sender, EventArgs e)
    {
        if (_service.IsRunning)
        {
            var st = _service.GetStatus();
            TelemetryText.Text = $"Frames: {st.FramesCaptured:N0}  •  Sample Rate: {st.CaptureSampleRate:N0} Hz  •  Active Outputs: {st.OutputCount}  •  Underruns: {st.BufferUnderruns}";
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _telemetryTimer.Stop();
        if (_service.IsRunning)
        {
            _service.Stop();
        }
        _service.Dispose();
        _trayManager.Dispose();
        base.OnClosed(e);
    }
}

public class DeviceItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private double _volumePercent = 100;

    public required string Id { get; set; }
    public required string Name { get; set; }
    public bool IsDefault { get; set; }

    public string Subtitle => IsDefault ? "Windows Default Playback Endpoint" : "Secondary Endpoint";

    public string DeviceIcon
    {
        get
        {
            string lower = Name.ToLowerInvariant();
            if (lower.Contains("bud") || lower.Contains("headphone") || lower.Contains("earphone") || lower.Contains("airpod") || lower.Contains("aura"))
                return "🎧";
            if (lower.Contains("speaker") || lower.Contains("realtek"))
                return "🔊";
            if (lower.Contains("cam") || lower.Contains("voice") || lower.Contains("mic"))
                return "🎙";
            return "📻";
        }
    }

    public string BadgeText => IsDefault ? "Default Source" : "WaveSync Synced";

    public Brush BadgeBackground => IsDefault
        ? new SolidColorBrush(Color.FromArgb(40, 0, 230, 118))
        : new SolidColorBrush(Color.FromArgb(40, 0, 229, 255));

    public Brush BadgeForeground => IsDefault
        ? new SolidColorBrush(Color.FromRgb(0, 230, 118))
        : new SolidColorBrush(Color.FromRgb(0, 229, 255));

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public double VolumePercent
    {
        get => _volumePercent;
        set
        {
            if (Math.Abs(_volumePercent - value) > 0.01)
            {
                _volumePercent = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumePercent)));
            }
        }
    }

    private double _delayMs = 0;
    public double DelayMs
    {
        get => _delayMs;
        set
        {
            if (Math.Abs(_delayMs - value) > 0.1)
            {
                _delayMs = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DelayMs)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
