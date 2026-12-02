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
    private bool _syncingVolume;
    private bool _checkingUpdate;
    private bool _microphoneCheckOpen;
    private bool _routingSetupOpen;
    private bool _profileSwitchOpen;
    private string? _managedSessionSource;
    private TrialDelayReceipt? _lastDelayTrial;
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
        ProfileBox.ItemsSource = TrayProfiles.Names(_profiles.Load());
        ProfileBox.Text = selected ?? "";
    }

    private void RememberDevices()
    {
        foreach (var d in Devices.Where(d => !d.IsVirtualCable))
        {
            _deviceMemory.TryGetValue(d.Id, out var prior);
            var visible = new ProfileDevice(d.Id, d.Name, d.IsSelected, d.VolumePercent, d.DelayMs, d.HighPassHz, d.Protect, d.BassDb, d.MidDb, d.TrebleDb, d.EqEnabled, d.DynamicsMode, d.Leveling);
            _deviceMemory[d.Id] = ProfileSelection.Remember(visible, prior, d.IsDefault, d.RequestedSelected);
        }
    }

    private void OnSaveProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = ProfileBox.Text.Trim();
            var old = _profiles.Load().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (old != null && MessageBox.Show($"Replace profile {old.Name}?", "WaveSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            RememberDevices();
            // Save an exact snapshot of visible physical endpoints, not stale
            // disconnected selections or the virtual source.
            var saved = ProfileSelection.Snapshot(Devices.Where(d => !d.IsVirtualCable).Select(d => _deviceMemory[d.Id]));
            _profiles.Save(new SpeakerProfile(name, saved));
            RefreshProfileNames(name);
            StatusText.Text = $"Saved {name}: {saved.Count(d => d.Selected)} enabled, {saved.Count(d => !d.Selected)} disabled. Enhancements included.";
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Profile not saved", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    internal bool CanSwitchProfile => !_isExiting && !_checkingUpdate && !_microphoneCheckOpen && !_routingSetupOpen && !_profileSwitchOpen;

    internal string[] GetTrayProfileNames() => TrayProfiles.Names(_profiles.Load());

    internal void LoadTrayProfile(string name)
    {
        Dispatcher.Invoke(() => LoadSavedProfile(name, fromTray: true));
    }

    private void OnLoadProfile(object sender, RoutedEventArgs e) => LoadSavedProfile(ProfileBox.Text.Trim(), fromTray: false);

    private void LoadSavedProfile(string name, bool fromTray)
    {
        if (!CanSwitchProfile) return;
        _profileSwitchOpen = true;
        bool resume = false;
        bool openRouting = false;
        bool success = false;
        string? resumeSource = null;
        string[]? resumeIds = null;
        string notice = "";
        try
        {
            // Resolve the requested saved configuration before stopping audio.
            var p = TrayProfiles.Find(_profiles.Load(), name);
            if (_service.IsRunning)
            {
                var prompt = fromTray
                    ? $"Switch to {p.Name}? WaveSync will stop, load the exact saved configuration, and attempt to resume only if all selected devices are available and routing matches."
                    : "Stop multi-output and load the saved speaker configuration? Playback will stay stopped until you start it again.";
                if (MessageBox.Show(prompt, "WaveSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                _service.Stop();
                _managedSessionSource = null;
                SetIdleUi("Stopped for profile load.");
                resume = fromTray;
            }
            RememberDevices();
            var previous = new Dictionary<string, ProfileDevice>(_deviceMemory, StringComparer.OrdinalIgnoreCase);
            var previouslyLoaded = _profileLoaded;
            _deviceMemory.Clear();
            foreach (var d in ProfileSelection.Snapshot(p.Devices)) _deviceMemory[d.Id] = d;
            _profileLoaded = true;
            if (!LoadDevices(remember: false))
            {
                _deviceMemory.Clear();
                foreach (var d in previous.Values) _deviceMemory[d.Id] = d;
                _profileLoaded = previouslyLoaded;
                LoadDevices(remember: false);
                throw new InvalidOperationException("Device refresh failed. Profile not applied.");
            }
            ProfileBox.Text = p.Name;
            var available = Devices.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = ProfileSelection.Snapshot(p.Devices).Count(d => d.Selected && !available.Contains(d.Id));
            _lastDelayTrial = null;
            UndoTrialBtn.IsEnabled = false;
            var conflict = Devices.FirstOrDefault(d => ProfileSelection.DirectConflict(d.IsDefault,d.IsVirtualCable,d.RequestedSelected));
            var source = Devices.SingleOrDefault(d => d.IsDefault);
            var requested = Devices.Count(d => !d.IsVirtualCable && d.RequestedSelected);
            if (conflict != null || source == null || missing > 0 || requested == 0) resume = false;
            if (source != null && !source.IsVirtualCable && Devices.All(d=>!d.IsSecondary||!d.IsSelected)) resume = false;
            if (resume && source != null)
            {
                resumeSource = source.Id;
                resumeIds = ProfileSelection.Snapshot(p.Devices).Where(d=>d.Selected).Select(d=>d.Id).ToArray();
            }
            notice = conflict != null
                ? $"Loaded {p.Name}. Windows still plays {conflict.Name} directly. Managed routing required to exclude it."
                : $"Loaded {p.Name}: {requested} enabled; {missing} selected device(s) missing.";
            StatusText.Text = notice + (resume ? " Resuming…" : " WaveSync stopped.");
            success = true;
            if (conflict != null)
            {
                openRouting = MessageBox.Show($"The profile excludes {conflict.Name}, but Windows currently plays it directly. Saved selection retained. Open routing setup to enable full speaker control?", "Profile routing", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes;
            }
        }
        catch (Exception ex)
        {
            resume = false;
            MessageBox.Show(ex.Message, "Profile not loaded", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _profileSwitchOpen = false; }
        if (openRouting) { _trayManager.ShowWindow(); OnManagedRouting(this,new RoutedEventArgs()); }
        if (!success) return;
        if (resume)
        {
            // Reuse the existing start path including its managed-routing
            // confirmation; no separate native or tray-only playback path.
            TogglePlayback(resumeSource,resumeIds);
            notice += _service.IsRunning ? " Playback resumed." : " Playback remains stopped.";
        }
        else notice += " WaveSync remains stopped.";
        if (fromTray) _trayManager.NotifyProfileLoaded(notice);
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
                bool virtualCable = RoutingSetup.IsCableInput(dev.Name);
                bool requested = ProfileSelection.Requested(prev, dev.IsDefault, virtualCable, _profileLoaded, _initialEnumeration && Devices.Count < 2);
                bool isSelected = ProfileSelection.DisplaySelected(requested, dev.IsDefault, virtualCable);
                double vol = known ? prev!.Volume : 100;
                double delay = dev.IsDefault ? 0 : (known ? prev!.Delay : 0);
                bool canVolume = true;
                if (dev.IsDefault)
                {
                    try { vol = WindowsEndpointVolume.Read(dev.Id); }
                    catch { canVolume = false; vol = 0; }
                }

                Devices.Add(new DeviceItem
                {
                    Id = dev.Id,
                    Name = dev.Name,
                    IsDefault = dev.IsDefault,
                    IsVirtualCable = virtualCable,
                    CanAdjustVolume = canVolume && !virtualCable,
                    IsSelected = isSelected,
                    DirectRequestedSelection = requested,
                    VolumePercent = vol,
                    DelayMs = delay,
                    HighPassHz = known ? prev!.HighPassHz : 0,
                    Protect = known && prev!.Protect,
                    BassDb = known ? prev!.BassDb : 0,
                    MidDb = known ? prev!.MidDb : 0,
                    TrebleDb = known ? prev!.TrebleDb : 0,
                    EqEnabled = known && prev!.EqEnabled,
                    DynamicsMode = known ? prev!.DynamicsMode : 0,
                    Leveling = known && prev!.Leveling
                });
            }

            if (!_service.IsRunning)
            {
                StatusText.Text = Devices.Count == 0
                    ? "No playback devices found."
                    : $"{Devices.Count} devices — select and start.";
                StatusText.Foreground = MutedTextBrush;
            }
            var directConflict = Devices.FirstOrDefault(d => ProfileSelection.DirectConflict(d.IsDefault,d.IsVirtualCable,d.RequestedSelected));
            RoutingText.Text = directConflict == null ? GetRoutingSnapshot().Status : "Profile excludes Windows default · enable managed routing";
            if (directConflict != null && !_service.IsRunning)
                StatusText.Text = $"Windows still plays {directConflict.Name} directly; saved profile selection retained.";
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

    private RoutingSnapshot GetRoutingSnapshot() =>
        RoutingSetup.Inspect(Devices.Select(d => new RoutingEndpoint(d.Id, d.Name, d.IsDefault, d.IsSelected)));

    private void OnManagedRouting(object sender, RoutedEventArgs e)
    {
        if (_routingSetupOpen || _microphoneCheckOpen || _checkingUpdate || _isExiting) return;
        _routingSetupOpen = true;
        try
        {
            if (_service.IsRunning)
            {
                if (MessageBox.Show("Stop multi-output and open the routing setup? Playback through secondary speakers will pause.", "Speaker routing", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                _service.Stop();
                _managedSessionSource = null;
                SetIdleUi("Stopped for routing setup.");
            }
            var wizard = new RoutingWizard(() => LoadDevices() ? Devices.Select(d => new RoutingEndpoint(d.Id, d.Name, d.IsDefault, d.IsSelected)).ToArray() : null) { Owner = this };
            wizard.ShowDialog();
            LoadDevices();
        }
        catch (Exception ex) { StatusText.Text = $"Routing setup unavailable: {ex.Message}"; }
        finally { _routingSetupOpen = false; }
    }

    private void OnMicrophoneCheck(object sender, RoutedEventArgs e)
    {
        if (_microphoneCheckOpen || _routingSetupOpen || _checkingUpdate || _isExiting) return;
        if (_service.IsRunning)
        {
            if (MessageBox.Show("Stop multi-output for the microphone check?", "AutoSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _service.Stop();
            _managedSessionSource = null;
            SetIdleUi("Stopped for microphone check.");
        }
        _microphoneCheckOpen = true;
        try
        {
            if (!LoadDevices()) return;
            var source = Devices.SingleOrDefault(d => d.IsDefault);
            if (source == null) throw new InvalidOperationException("No Windows default playback source.");
            var targets = Devices.Where(d => !d.IsVirtualCable).Select(d => new SpeakerProbeTarget(d.Id, d.Name, d.IsDefault, d.IsDefault || d.IsSelected)).ToArray();
            var initialSource = source.Id;
            bool ConfigurationUnchanged()
            {
                if (_service.IsRunning || !LoadDevices()) return false;
                var current = Devices.SingleOrDefault(d => d.IsDefault);
                if (current == null || !string.Equals(current.Id, initialSource, StringComparison.OrdinalIgnoreCase)) return false;
                var now = Devices.Where(d => !d.IsVirtualCable && (d.IsDefault || d.IsSelected)).Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return now.SetEquals(targets.Where(d => d.Participating).Select(d => d.Id));
            }
            bool TryDelays(DelayPreviewRow[] rows)
            {
                if (!source.IsVirtualCable || !ConfigurationUnchanged()) throw new InvalidOperationException("Managed routing or participants changed.");
                var receipt = CalibrationTrial.Prepare(initialSource, CurrentTrialStates(), rows);
                if (receipt.Changes.All(d => Math.Abs(d.Before-d.After)<.001))
                {
                    MessageBox.Show("Current delays already match these estimates.", "AutoSync", MessageBoxButton.OK, MessageBoxImage.Information);
                    return false;
                }
                var details = string.Join("\n", receipt.Changes.Select(d => $"{d.Name}: {d.Before:F1} → {d.After} ms"));
                var replace = _lastDelayTrial == null ? "" : "\nThis replaces the previous session undo record.";
                if (MessageBox.Show($"Try these experimental absolute delays?\n\n{details}\n\nMeasured with one managed renderer, DSP off. Concurrent playback is not verified. Start playback manually and listen. Undo is available while this application remains open; profiles are unchanged.{replace}", "Review AutoSync trial", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
                if (!ConfigurationUnchanged() || !CalibrationTrial.Matches(receipt,initialSource,CurrentTrialStates(),false))
                    throw new InvalidOperationException("Playback settings changed during review");
                SetTrialDelays(receipt, false);
                _lastDelayTrial = receipt;
                UndoTrialBtn.IsEnabled = true;
                StatusText.Text = "Experimental delays set. Start and listen; stop before Undo AutoSync.";
                return true;
            }
            new MicrophoneCheckWindow(targets, ConfigurationUnchanged, source.IsVirtualCable ? source.Id : null, TryDelays) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) { StatusText.Text = $"Microphone check unavailable: {ex.Message}"; }
        finally { _microphoneCheckOpen = false; }
    }

    private TrialDelayState[] CurrentTrialStates() => Devices.Where(d => d.IsSecondary && d.IsSelected)
        .Select(d => new TrialDelayState(d.Id,d.Name,d.DelayMs)).ToArray();

    private void SetTrialDelays(TrialDelayReceipt receipt,bool undo)
    {
        if (_service.IsRunning) throw new InvalidOperationException("Stop playback first.");
        var items = receipt.Changes.Select(change => (Change:change, Item:Devices.Single(d =>
            string.Equals(d.Id,change.Id,StringComparison.OrdinalIgnoreCase)&&d.IsSecondary&&d.IsSelected))).ToArray();
        _loadingDevices = true;
        try
        {
            foreach (var pair in items) pair.Item.DelayMs = undo ? pair.Change.Before : pair.Change.After;
            RememberDevices();
        }
        finally { _loadingDevices = false; }
    }

    private void OnUndoTrial(object sender,RoutedEventArgs e)
    {
        if (_lastDelayTrial == null || _routingSetupOpen || _microphoneCheckOpen || _checkingUpdate || _isExiting) return;
        if (_service.IsRunning)
        { MessageBox.Show("Stop multi-output before undoing AutoSync.", "AutoSync", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        try
        {
            var receipt = _lastDelayTrial;
            bool CanRestore()
            {
                if (_service.IsRunning || !LoadDevices()) return false;
                var source = Devices.SingleOrDefault(d => d.IsDefault);
                return source != null && source.IsVirtualCable && CalibrationTrial.Matches(receipt,source.Id,CurrentTrialStates(),true);
            }
            if (!CanRestore()) throw new InvalidOperationException("Source, selection or delays changed since the trial. Undo will not overwrite later edits. Restore manually or return to the original configuration.");
            var details = string.Join("\n",receipt.Changes.Select(d=>$"{d.Name}: {d.After} → {d.Before:F1} ms"));
            if (MessageBox.Show($"Restore pre-trial delays?\n\n{details}", "Undo AutoSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (!CanRestore()) throw new InvalidOperationException("Playback settings changed during review.");
            SetTrialDelays(receipt,true);
            _lastDelayTrial = null;
            UndoTrialBtn.IsEnabled = false;
            StatusText.Text = "Previous delays restored. Start playback when ready.";
        }
        catch (Exception ex) { MessageBox.Show(ex.Message,"Undo AutoSync",MessageBoxButton.OK,MessageBoxImage.Warning); }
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
                _service.SetFilter(item.Id, (uint)item.HighPassHz, item.Protect);
                ApplyEq(item);
                _service.SetDynamics(item.Id, (uint)item.DynamicsMode);
                _service.SetLeveling(item.Id, item.Leveling);
            }
            else
            {
                _service.RemoveOutput(item.Id);
            }
        }
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingDevices || _syncingVolume || _isExiting || sender is not System.Windows.Controls.Slider slider || slider.DataContext is not DeviceItem item) return;
        try
        {
            if (item.IsDefault && item.CanAdjustVolume)
            {
                // Ignore initial binding and layout changes, which are not user gestures.
                if (!slider.IsLoaded || (!slider.IsKeyboardFocusWithin && !slider.IsMouseCaptureWithin)) return;
                _syncingVolume = true;
                item.VolumePercent = WindowsEndpointVolume.Write(item.Id, e.NewValue);
            }
            else if (_service.IsRunning && item.IsSelected && item.IsSecondary)
                _service.SetVolume(item.Id, (float)(e.NewValue / 100.0));
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Volume unavailable: {ex.Message}";
            if (item.IsDefault)
            {
                _syncingVolume = true;
                try { item.VolumePercent = WindowsEndpointVolume.Read(item.Id); } catch { }
            }
        }
        finally { _syncingVolume = false; }
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate || _isExiting || _routingSetupOpen || _microphoneCheckOpen) return;
        _checkingUpdate = true;
        UpdateBtn.IsEnabled = false;
        try
        {
            StatusText.Text = "Checking GitHub releases…";
            var release = await ReleaseUpdater.CheckAsync();
            if (_isExiting) return;
            if (release == null)
            {
                StatusText.Text = $"No newer published package (current {ReleaseUpdater.CurrentVersion}).";
                return;
            }
            if (MessageBox.Show($"WaveSync Enhanced {release.Version} is available. Download and verify it in a separate folder? Your current version and profiles will be kept.", "Update available", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                StatusText.Text = "Update declined.";
                return;
            }
            StatusText.Text = $"Downloading {release.Version}…";
            var exe = await ReleaseUpdater.DownloadAsync(release);
            if (_isExiting) return;
            StatusText.Text = $"Verified update: {release.Version}";
            if (MessageBox.Show("Update downloaded and checksum verified. Stop multi-output and launch the new version now? Choose No to open its folder instead.", "Update ready", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                if (_service.IsRunning) { _service.Stop(); SetIdleUi("Stopped for update."); }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
                ExitApplication();
            }
            else
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(exe)!) { UseShellExecute = true });
            }
        }
        catch (Exception ex) { if (!_isExiting) StatusText.Text = $"Update failed: {ex.Message}"; }
        finally { _checkingUpdate = false; if (!_isExiting) UpdateBtn.IsEnabled = true; }
    }

    private void OnLevelingChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingDevices || _isExiting || sender is not System.Windows.Controls.CheckBox cb ||
            cb.DataContext is not DeviceItem item || !item.IsSecondary) return;
        item.Leveling = cb.IsChecked == true;
        if (!_service.IsRunning || !item.IsSelected) return;
        try { _service.SetLeveling(item.Id, item.Leveling); }
        catch (Exception ex) { StatusText.Text = $"Leveling unavailable: {ex.Message}"; }
    }

    private void OnDynamicsChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loadingDevices || _isExiting || sender is not System.Windows.Controls.ComboBox cb ||
            cb.DataContext is not DeviceItem item || !cb.IsLoaded || cb.SelectedIndex < 0) return;
        item.DynamicsMode = cb.SelectedIndex;
        if (!_service.IsRunning || !item.IsSelected || !item.IsSecondary) return;
        try { _service.SetDynamics(item.Id, (uint)item.DynamicsMode); }
        catch (Exception ex) { StatusText.Text = $"Dynamics unavailable: {ex.Message}"; }
    }

    private void ApplyEq(DeviceItem item) =>
        _service.SetEq(item.Id, item.BassDb, item.MidDb, item.TrebleDb, item.EqEnabled);

    private void OnEqToggle(object sender, RoutedEventArgs e)
    {
        if (_loadingDevices || _isExiting || sender is not System.Windows.Controls.CheckBox cb || cb.DataContext is not DeviceItem item || !item.IsSecondary) return;
        item.EqEnabled = cb.IsChecked == true;
        TryLiveEq(item);
    }

    private void OnEqBandChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingDevices || sender is not System.Windows.Controls.Slider slider || slider.DataContext is not DeviceItem item || !slider.IsLoaded || (!slider.IsMouseCaptureWithin && !slider.IsKeyboardFocusWithin)) return;
        var value = (int)Math.Round(e.NewValue);
        switch (slider.Tag as string)
        {
            case "Bass": item.BassDb = value; break;
            case "Mid": item.MidDb = value; break;
            case "Treble": item.TrebleDb = value; break;
        }
        TryLiveEq(item);
    }

    private void TryLiveEq(DeviceItem item)
    {
        if (_loadingDevices || _isExiting || !_service.IsRunning || !item.IsSelected || !item.IsSecondary) return;
        try { ApplyEq(item); }
        catch (Exception ex) { StatusText.Text = $"EQ unavailable: {ex.Message}"; }
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingDevices || _isExiting || !_service.IsRunning || sender is not FrameworkElement fe ||
            fe.DataContext is not DeviceItem item || !item.IsSelected || !item.IsSecondary) return;
        try { _service.SetFilter(item.Id, (uint)item.HighPassHz, item.Protect); }
        catch (Exception ex) { StatusText.Text = $"Filter unavailable: {ex.Message}"; }
    }

    private void OnHighPassChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingDevices || _isExiting || sender is not System.Windows.Controls.Slider slider ||
            slider.DataContext is not DeviceItem item || !item.IsSecondary || !slider.IsLoaded ||
            (!slider.IsKeyboardFocusWithin && !slider.IsMouseCaptureWithin)) return;
        item.HighPassHz = (int)Math.Round(e.NewValue);
        OnFilterChanged(sender, e);
    }

    private void OnDelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loadingDevices && _service.IsRunning && sender is FrameworkElement fe && fe.DataContext is DeviceItem item)
        {
            if (item.IsSelected && item.IsSecondary) _service.SetDelay(item.Id, (uint)Math.Round(e.NewValue));
        }
    }

    private void OnActionClick(object sender, RoutedEventArgs e) => TogglePlayback();

    private void TogglePlayback(string? expectedSource = null,string[]? expectedIds = null)
    {
        if (_microphoneCheckOpen || _routingSetupOpen || _checkingUpdate || _profileSwitchOpen || _isExiting) return;
        try
        {
            if (!_service.IsRunning)
            {
                if (!LoadDevices()) return;
                var source = Devices.FirstOrDefault(d => d.IsDefault);
                if (source == null) throw new InvalidOperationException("No Windows default playback source found. Refresh devices.");
                if (ProfileSelection.DirectConflict(source.IsDefault,source.IsVirtualCable,source.RequestedSelected))
                {
                    MessageBox.Show("The current profile excludes the Windows default speaker, which WaveSync cannot silence in direct mode. Enable managed routing or change the Windows default to a requested speaker.", "Profile routing", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var selected = Devices.Where(d => d.IsSelected && d.IsSecondary).ToList();
                if (selected.Count == 0)
                {
                    MessageBox.Show(source.IsVirtualCable ? "No physical speakers selected. Enable a speaker before starting." : "Only the Windows default speaker is selected. It already plays directly; no multi-output stream is needed.", "WaveSync", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                if (source.IsVirtualCable && MessageBox.Show("Use CABLE Input as a silent source? Confirm that CABLE Output listening/monitoring is disabled. All sound will be routed only to the selected speakers while WaveSync is running.", "Managed routing", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                if (expectedIds != null)
                {
                    if (!LoadDevices()) return;
                    source = Devices.SingleOrDefault(d=>d.IsDefault);
                    var actual = Devices.Where(d=>!d.IsVirtualCable&&d.RequestedSelected).Select(d=>d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (source == null || !string.Equals(source.Id,expectedSource,StringComparison.OrdinalIgnoreCase) || !actual.SetEquals(expectedIds))
                        throw new InvalidOperationException("Routing or saved speaker availability changed. Playback remains stopped.");
                    selected = Devices.Where(d=>d.IsSecondary&&d.IsSelected).ToList();
                }
                // Clear stale native selections left by an earlier failed start.
                _service.Stop();
                _managedSessionSource = source.IsVirtualCable ? source.Id : null;
                _service.SetManagedSource(_managedSessionSource);
                foreach (var item in selected)
                {
                    _service.AddOutput(item.Id);
                    _service.SetVolume(item.Id, (float)(item.VolumePercent / 100.0));
                    _service.SetDelay(item.Id, (uint)Math.Round(item.DelayMs));
                _service.SetFilter(item.Id, (uint)item.HighPassHz, item.Protect);
                ApplyEq(item);
                _service.SetDynamics(item.Id, (uint)item.DynamicsMode);
                _service.SetLeveling(item.Id, item.Leveling);
                }

                _service.Start();
                if (expectedIds != null && _service.GetStatus().OutputCount != selected.Count)
                {
                    _service.Stop();
                    _managedSessionSource = null;
                    SetIdleUi("Not all profile outputs started. Playback remains stopped.");
                    throw new InvalidOperationException("Not all selected outputs started. Check the speaker connections.");
                }
                _telemetryTimer.Start();
                SetActiveUi();
            }
            else
            {
                _service.Stop();
                _managedSessionSource = null;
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
        if (_microphoneCheckOpen || _routingSetupOpen || _profileSwitchOpen) return;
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
        if (_telemetryTimer.IsEnabled)
        {
            var st = _service.GetStatus();
            if (!st.IsRunning)
            {
                var managed = _managedSessionSource != null;
                _managedSessionSource = null;
                LoadDevices();
                SetIdleUi(managed ? "Managed source changed or disconnected. Select source and restart." : "Audio engine stopped. Refresh and restart.");
                return;
            }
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
    private int _highPassHz;
    private bool _protect;
    private int _bassDb, _midDb, _trebleDb;
    private bool _eqEnabled;
    private int _dynamicsMode;
    private bool _leveling;
    public bool Leveling { get => _leveling; set { if (_leveling == value) return; _leveling = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Leveling))); } }
    public int DynamicsMode { get => _dynamicsMode; set { value = Math.Clamp(value, 0, 2); if (_dynamicsMode == value) return; _dynamicsMode = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DynamicsMode))); } }
    public int BassDb { get => _bassDb; set => SetBand(ref _bassDb, value, nameof(BassDb)); }
    public int MidDb { get => _midDb; set => SetBand(ref _midDb, value, nameof(MidDb)); }
    public int TrebleDb { get => _trebleDb; set => SetBand(ref _trebleDb, value, nameof(TrebleDb)); }
    private void SetBand(ref int field, int value, string name) { value = Math.Clamp(value, -6, 6); if (field == value) return; field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    public bool EqEnabled { get => _eqEnabled; set { if (_eqEnabled == value) return; _eqEnabled = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EqEnabled))); } }
    public int HighPassHz
    {
        get => _highPassHz;
        set { if (_highPassHz == value) return; _highPassHz = Math.Clamp(value, 0, 500); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HighPassHz))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HighPassDisplay))); }
    }
    public string HighPassDisplay => IsDefault ? "—" : HighPassHz == 0 ? "Off" : $"{HighPassHz} Hz";
    public bool Protect
    {
        get => _protect;
        set { if (_protect == value) return; _protect = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Protect))); }
    }

    public required string Id { get; set; }
    public required string Name { get; set; }
    public bool IsDefault { get; set; }

    public bool IsVirtualCable { get; set; }
    public bool DirectRequestedSelection { get; set; }
    public bool RequestedSelected => !IsVirtualCable && (IsDefault ? DirectRequestedSelection : IsSelected);
    public bool IsSecondary => !IsDefault && !IsVirtualCable;
    public bool CanAdjustVolume { get; set; } = true;
    public string VolumeHint => IsDefault ? "Windows master volume (all apps on this endpoint)." : "WaveSync output gain.";
    public string DelayLabel => IsDefault ? "Direct" : "Delay";
    public string DelayDisplay => IsDefault ? "—" : $"{DelayMs:0}";

    public string RoleLabel => IsVirtualCable ? (IsDefault ? "Virtual source · no speaker output" : "Virtual source · select in Windows") : IsDefault ? (!DirectRequestedSelection ? "Windows direct · excluded by profile" : CanAdjustVolume ? "Windows volume · direct playback" : "Windows volume unavailable") : "Secondary output";

    public string BadgeText => IsVirtualCable ? "Source" : IsDefault ? "Default" : (IsSelected ? "Selected" : "Off");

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
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeText)));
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
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DelayDisplay)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
