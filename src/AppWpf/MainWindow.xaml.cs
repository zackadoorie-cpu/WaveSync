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
    private static readonly SolidColorBrush MutedTextBrush = Freeze(Color.FromRgb(0xB2, 0xBB, 0xD5));
    private static readonly SolidColorBrush ActiveTextBrush = Freeze(Color.FromRgb(0xD4, 0xC4, 0xFF));

    private readonly AudioEngineService _service;
    private readonly DispatcherTimer _telemetryTimer;
    private readonly DispatcherTimer _deviceRefreshTimer;
    private int _refreshPosted;
    private readonly TrayIconManager _trayManager;
    private bool _isExiting;
    private bool _loadingDevices;
    private bool _profileLoaded;
    private bool _initialEnumeration = true;
    private bool _syncingVolume;
    private bool _checkingUpdate;
    private bool _microphoneCheckOpen;
    private bool _routingSetupOpen;
    private bool _profileSwitchOpen;
    private string? _managedSessionSource;
    private TrialDelayReceipt? _lastDelayTrial;
    private sealed class DriftSession(ulong generation)
    {
        internal readonly ulong Generation=generation;
        internal readonly DriftController Controller=new();
        internal int? Applied;
        internal bool Unsupported;
    }
    private readonly Dictionary<string,DriftSession> _driftSessions=new(StringComparer.OrdinalIgnoreCase);
    private bool _driftActive;
    private readonly Dictionary<string,QueueTrend> _queueTrends = new(StringComparer.OrdinalIgnoreCase);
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
            if (DwmSetWindowAttribute(helper.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int)) != 0)
                DwmSetWindowAttribute(helper.Handle, 19, ref darkMode, sizeof(int));
        }
        catch { }
    }

    public MainWindow()
    {
        InitializeComponent();
        Title = $"WaveSync Enhanced — {ReleaseUpdater.CurrentVersion}";
        VersionText.Text = ReleaseUpdater.CurrentVersion;
        VersionText.ToolTip = Environment.ProcessPath ?? "Executable path unavailable";

        InitializeMixer();
        _service = new AudioEngineService();
        _trayManager = new TrayIconManager(this);

        _telemetryTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _telemetryTimer.Tick += OnTelemetryTick;

        _deviceRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _deviceRefreshTimer.Tick += (_,_) =>
        {
            _deviceRefreshTimer.Stop();
            if (_isExiting) return;
            bool wasRunning = _telemetryTimer.IsEnabled;
            LoadDevices();
            if (wasRunning && !_service.IsRunning)
                SetIdleUi("Stopped — could not follow the new default device.");
        };
        _service.DeviceEventOccurred += (_,_) =>
        {
            // Windows can send several notifications for one Bluetooth
            // connection. Coalesce dispatches and let routing settle.
            if (System.Threading.Interlocked.Exchange(ref _refreshPosted,1) != 0) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                System.Threading.Interlocked.Exchange(ref _refreshPosted,0);
                if (_isExiting) return;
                _deviceRefreshTimer.Stop();
                _deviceRefreshTimer.Start();
            }));
        };

        LoadDevices();
        try { RefreshProfileNames(); }
        catch (Exception ex) { StatusText.Text = $"Profiles unavailable: {ex.Message}"; }
    }

    private void SetIdleUi(string status)
    {
        _telemetryTimer.Stop();
        _queueTrends.Clear();
        _driftSessions.Clear();
        _driftActive=false;
        DriftBox.IsChecked=false;
        DriftBox.IsEnabled=true;
        IncludeDefaultBtn.IsEnabled = true;
        foreach(var device in Devices) { device.QueueHealth = ""; device.PlaybackLabel = ""; }
        ActionBtnText.Text = "Start multi-output";
        ActionBtn.Background = ActionStartBrush;
        StatusDot.Fill = IdleDotBrush;
        StatusText.Text = status;
        StatusText.Foreground = MutedTextBrush;
        TelemetryText.Text = "Idle";
        _sessionHealth = "";
        RefreshHealthText();
        _trayManager.UpdateSyncState(false);
    }

    private void SetActiveUi()
    {
        DriftBox.IsEnabled=false;
        IncludeDefaultBtn.IsEnabled = false;
        ActionBtnText.Text = "Stop multi-output";
        ActionBtn.Background = DangerBrush;
        StatusDot.Fill = ActiveDotBrush;
        StatusText.Text = "Streaming to selected devices.";
        StatusText.Foreground = ActiveTextBrush;
    }

    public void ToggleSync()
    {
        Dispatcher.Invoke(() => OnActionClick(this, new RoutedEventArgs()));
    }

    public void ExitApplication()
    {
        if (_microphoneCheckOpen || _routingSetupOpen || _profileSwitchOpen) return;
        _isExiting = true;
        _telemetryTimer.Stop();
        _deviceRefreshTimer.Stop();
        Close(); // OnClosed disposes the native engine and its outputs.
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

    protected override void OnClosed(EventArgs e)
    {
        _telemetryTimer.Stop();
        _deviceRefreshTimer.Stop();
        _isExiting = true;
        // Destruction also stops the engine. Release the tray even if a device
        // has disconnected and native cleanup fails during Windows sign-out.
        try { _service.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        finally { _trayManager.Dispose(); }
        base.OnClosed(e);
    }
}
