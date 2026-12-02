using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Collections.Generic;
using System.IO;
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

    // Icon-matched palette
    private static readonly Brush ActionStartBrush = CreateActionGradient();
    private static readonly SolidColorBrush DangerBrush = Freeze(Color.FromRgb(0xC4, 0x4B, 0x4B));
    private static readonly SolidColorBrush IdleDotBrush = Freeze(Color.FromRgb(0x3E, 0x92, 0xE6));
    private static readonly SolidColorBrush ActiveDotBrush = Freeze(Color.FromRgb(0x78, 0x35, 0xF3));
    private static readonly SolidColorBrush MutedTextBrush = Freeze(Color.FromRgb(0x8B, 0x93, 0xB0));
    private static readonly SolidColorBrush ActiveTextBrush = Freeze(Color.FromRgb(0xD4, 0xC4, 0xFF));

    private readonly AudioEngineService _service;
    private readonly DispatcherTimer _telemetryTimer;
    private readonly TrayIconManager _trayManager;
    private bool _isExiting;
    private bool _loadingDevices;
    private bool _profileLoaded;
    private bool _initialEnumeration = true;
    private readonly Dictionary<string, ProfileDevice> _deviceMemory = new(StringComparer.OrdinalIgnoreCase);
    private readonly ProfileStore _profiles = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveSyncEnhanced", "profiles.json"));

    public ObservableCollection<DeviceItem> Devices { get; } = [];

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Brush CreateActionGradient()
    {
        var brush = new LinearGradientBrush(
            Color.FromRgb(0x5B, 0x19, 0xE2),
            Color.FromRgb(0x3E, 0x92, 0xE6),
            new Point(0, 0),
            new Point(1, 0));
        brush.Freeze();
        return brush;
    }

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

        _telemetryTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _telemetryTimer.Tick += OnTelemetryTick;

        _service.DeviceEventOccurred += (id, eventType) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_isExiting) return;
                bool wasRunning = _telemetryTimer.IsEnabled;
                StatusText.Text = $"Device change: {eventType}";
                LoadDevices();

                if (wasRunning && !_service.IsRunning)
                {
                    SetIdleUi("Stopped — could not follow the new default device.");
                }
            });
        };

        LoadDevices();
        try { RefreshProfileNames(); }
        catch (Exception ex) { StatusText.Text = $"Profiles unavailable: {ex.Message}"; }
    }

    private void RefreshProfileNames(string? selected = null)
    {
        ProfileBox.ItemsSource = _profiles.Load().Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        ProfileBox.Text = selected ?? "";
    }

    private void RememberDevices()
    {
        foreach (var d in Devices)
            _deviceMemory[d.Id] = new ProfileDevice(d.Id, d.Name, d.IsSelected, d.VolumePercent, d.DelayMs);
    }

    private void OnSaveProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = ProfileBox.Text.Trim();
            var old = _profiles.Load().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (old != null && MessageBox.Show($"Replace profile {old.Name}?", "WaveSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            RememberDevices();
            var saved = new Dictionary<string, ProfileDevice>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in _deviceMemory.Values) saved[d.Id] = d;
            _profiles.Save(new SpeakerProfile(name, saved.Values.ToArray()));
            RefreshProfileNames(name);
            StatusText.Text = $"Saved profile: {name}";
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Profile not saved", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void OnLoadProfile(object sender, RoutedEventArgs e)
    {
        if (_service.IsRunning)
        {
            MessageBox.Show("Stop multi-output before loading a profile.", "WaveSync", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var p = _profiles.Load().FirstOrDefault(p => string.Equals(p.Name, ProfileBox.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            if (p == null) throw new InvalidOperationException("Choose an existing profile.");
            var previous = new Dictionary<string, ProfileDevice>(_deviceMemory, StringComparer.OrdinalIgnoreCase);
            var previouslyLoaded = _profileLoaded;
            _deviceMemory.Clear();
            foreach (var d in p.Devices) _deviceMemory[d.Id] = d;
            _profileLoaded = true;
            if (!LoadDevices(remember: false))
            {
                _deviceMemory.Clear();
                foreach (var d in previous.Values) _deviceMemory[d.Id] = d;
                _profileLoaded = previouslyLoaded;
                throw new InvalidOperationException("Device refresh failed. Profile not applied.");
            }
            var available = Devices.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = p.Devices.Count(d => d.Selected && !available.Contains(d.Id));
            StatusText.Text = $"Loaded {p.Name}. {missing} selected device(s) missing. Start when ready.";
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Profile not loaded", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = ProfileBox.Text.Trim();
            if (MessageBox.Show($"Delete profile {name}?", "WaveSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _profiles.Delete(name);
            RefreshProfileNames();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Profile not deleted", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void SetIdleUi(string status)
    {
        _telemetryTimer.Stop();
        ActionBtnText.Text = "Start multi-output";
        ActionBtn.Background = ActionStartBrush;
        StatusDot.Fill = IdleDotBrush;
        StatusText.Text = status;
        StatusText.Foreground = MutedTextBrush;
        TelemetryText.Text = "Idle";
        _trayManager.UpdateSyncState(false);
    }

    private void SetActiveUi()
    {
        ActionBtnText.Text = "Stop multi-output";
        ActionBtn.Background = DangerBrush;
        StatusDot.Fill = ActiveDotBrush;
        StatusText.Text = "Streaming to selected devices.";
        StatusText.Foreground = ActiveTextBrush;
    }

    private bool LoadDevices(bool remember = true)
    {
        _loadingDevices = true;
        try
        {
            _service.RefreshDevices();
            var list = _service.GetDevices();

            if (remember) RememberDevices();

            Devices.Clear();
            foreach (var dev in list)
            {
                bool known = _deviceMemory.TryGetValue(dev.Id, out var prev);
                bool isSelected = dev.IsDefault || (known ? prev!.Selected : (!_profileLoaded && _initialEnumeration && Devices.Count < 2));
                double vol = known ? prev!.Volume : 100;
                double delay = known ? prev!.Delay : 0;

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
                StatusText.Text = Devices.Count == 0
                    ? "No playback devices found."
                    : $"{Devices.Count} devices — select and start.";
                StatusText.Foreground = MutedTextBrush;
            }
            _initialEnumeration = false;
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
            StatusText.Foreground = DangerBrush;
            return false;
        }
        finally { _loadingDevices = false; }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => LoadDevices();

    private void OnDeviceSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!_loadingDevices && _service.IsRunning && sender is FrameworkElement fe && fe.DataContext is DeviceItem item)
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
        if (!_loadingDevices && _service.IsRunning && sender is FrameworkElement fe && fe.DataContext is DeviceItem item)
        {
            if (item.IsSelected && item.IsSecondary) _service.SetVolume(item.Id, (float)(e.NewValue / 100.0));
        }
    }

    private void OnDelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loadingDevices && _service.IsRunning && sender is FrameworkElement fe && fe.DataContext is DeviceItem item)
        {
            if (item.IsSelected && item.IsSecondary) _service.SetDelay(item.Id, (uint)Math.Round(e.NewValue));
        }
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_service.IsRunning)
            {
                var selected = Devices.Where(d => d.IsSelected && d.IsSecondary).ToList();
                if (selected.Count == 0)
                {
                    MessageBox.Show("Select at least one secondary output. The default device already plays through Windows.", "WaveSync", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                // Clear stale native selections left by an earlier failed start.
                _service.Stop();
                foreach (var item in selected)
                {
                    _service.AddOutput(item.Id);
                    _service.SetVolume(item.Id, (float)(item.VolumePercent / 100.0));
                    _service.SetDelay(item.Id, (uint)Math.Round(item.DelayMs));
                }

                _service.Start();
                _telemetryTimer.Start();
                SetActiveUi();
            }
            else
            {
                _service.Stop();
                SetIdleUi("Stopped.");
            }

            _trayManager.UpdateSyncState(_service.IsRunning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WaveSync", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void ToggleSync()
    {
        Dispatcher.Invoke(() => OnActionClick(this, new RoutedEventArgs()));
    }

    public void ExitApplication()
    {
        _isExiting = true;
        _telemetryTimer.Stop();
        if (_service.IsRunning) _service.Stop();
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
            TelemetryText.Text =
                $"{st.FramesCaptured:N0} frames  ·  {st.CaptureSampleRate:N0} Hz  ·  {st.OutputCount} outputs  ·  {st.BufferUnderruns} underruns";
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _telemetryTimer.Stop();
        if (_service.IsRunning) _service.Stop();
        _service.Dispose();
        _trayManager.Dispose();
        base.OnClosed(e);
    }
}

public class DeviceItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private double _volumePercent = 100;
    private double _delayMs;

    public required string Id { get; set; }
    public required string Name { get; set; }
    public bool IsDefault { get; set; }

    public bool IsSecondary => !IsDefault;

    public string RoleLabel => IsDefault ? "Windows direct playback" : "Secondary output";

    public string BadgeText => IsDefault ? "Default" : "Synced";

    public Brush BadgeBackground => IsDefault
        ? new SolidColorBrush(Color.FromArgb(40, 0x3E, 0x92, 0xE6))
        : new SolidColorBrush(Color.FromArgb(40, 0x78, 0x35, 0xF3));

    public Brush BadgeForeground => IsDefault
        ? new SolidColorBrush(Color.FromRgb(0x3E, 0x92, 0xE6))
        : new SolidColorBrush(Color.FromRgb(0x9B, 0x6C, 0xFF));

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
