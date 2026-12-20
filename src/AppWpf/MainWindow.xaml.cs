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
            DwmSetWindowAttribute(helper.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
        }
        catch { }
    }

    public MainWindow()
    {
        InitializeComponent();
        Title = $"WaveSync Enhanced — {ReleaseUpdater.CurrentVersion}";
        VersionText.Text = ReleaseUpdater.CurrentVersion;
        VersionText.ToolTip = Environment.ProcessPath ?? "Executable path unavailable";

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
            var visible = d.Snapshot();
            _deviceMemory[d.Id] = ProfileSelection.Remember(visible, prior, d.IsDefault, d.RequestedSelected);
        }
    }

    private void OnStartupSettings(object sender,RoutedEventArgs e)
    {
        if(!CanSwitchProfile)return;
        _profileSwitchOpen=true;
        try
        {
            if(!LoadDevices())return;
            var source=Devices.SingleOrDefault(d=>d.IsDefault);
            var dialog=new StartupSettingsWindow(_profiles.Load().ToArray(),source?.Id,source?.IsVirtualCable??false,
                Devices.Where(d=>!d.IsVirtualCable).Select(d=>d.Id).ToArray()) { Owner=this };
            if(dialog.ShowDialog()==true)StatusText.Text="Windows startup preference saved.";
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Startup settings",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{_profileSwitchOpen=false;}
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

    internal void RestoreStartupProfile()
    {
        try
        {
            if(!StartupCommand.TryRead(WindowsStartup.Read(),out var exe,out _)||
               !string.Equals(exe,WindowsStartup.CurrentExe,StringComparison.OrdinalIgnoreCase))return;
            var preference=StartupProfileStore.Local().Load();
            if(preference!=null)LoadSavedProfile(preference.ProfileName,false,preference);
        }
        catch(Exception ex)
        {
            StatusText.Text=$"Startup profile unavailable: {ex.Message}";
            _trayManager.NotifyProfileLoaded(StatusText.Text);
        }
    }

    private void LoadSavedProfile(string name, bool fromTray, StartupProfilePreference? startup=null)
    {
        if (!CanSwitchProfile) return;
        _profileSwitchOpen = true;
        bool resume = false;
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
            if(startup!=null)
            {
                var reason=StartupProfilePolicy.BlockReason(startup,p,source?.Id,source?.IsVirtualCable??false,available);
                resume=reason==null;
                if(resume){resumeSource=source!.Id;resumeIds=StartupProfilePolicy.Requested(p);}
                else notice+=" "+reason;
                StatusText.Text=notice;
            }
            if (conflict != null && startup == null)
            {
                if (fromTray) _trayManager.ShowWindow();
                MixerScroll.ScrollToTop();
            }
        }
        catch (Exception ex)
        {
            resume = false;
            if(startup==null)MessageBox.Show(ex.Message, "Profile not loaded", MessageBoxButton.OK, MessageBoxImage.Warning);
            else {StatusText.Text=$"Startup profile not loaded: {ex.Message}";_trayManager.NotifyProfileLoaded(StatusText.Text);}
        }
        finally { _profileSwitchOpen = false; }
        if (!success) return;
        if (resume)
        {
            // Reuse the existing start path including its managed-routing
            // confirmation; no separate native or tray-only playback path.
            TogglePlayback(resumeSource,resumeIds,unattended:startup!=null);
            notice += _service.IsRunning ? " Playback resumed." : " Playback remains stopped.";
        }
        else notice += " WaveSync remains stopped.";
        if (fromTray||startup!=null) _trayManager.NotifyProfileLoaded(notice);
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
        _queueTrends.Clear();
        _driftSessions.Clear();
        _driftActive=false;
        DriftBox.IsChecked=false;
        DriftBox.IsEnabled=true;
        IncludeDefaultBtn.IsEnabled = true;
        foreach(var device in Devices) device.QueueHealth = "";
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
        DriftBox.IsEnabled=false;
        IncludeDefaultBtn.IsEnabled = false;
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

            var expanded = Devices.Where(d => d.ControlsExpanded).Select(d => d.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var old in Devices) old.PropertyChanged -= OnDeviceDspChanged;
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

                var item = new DeviceItem
                {
                    Id = dev.Id,
                    Name = dev.Name,
                    IsDefault = dev.IsDefault,
                    IsVirtualCable = virtualCable,
                    CanAdjustVolume = canVolume && !virtualCable,
                    IsSelected = isSelected,
                    DirectRequestedSelection = requested,
                    ControlsExpanded = expanded.Contains(dev.Id),
                    VolumePercent = vol,
                    DelayMs = delay
                };
                item.RestoreEnhancements(prev);
                item.PropertyChanged += OnDeviceDspChanged;
                Devices.Add(item);
            }

            if (!_service.IsRunning)
            {
                StatusText.Text = Devices.Count == 0
                    ? "No playback devices found."
                    : $"{Devices.Count} devices — select and start.";
                StatusText.Foreground = MutedTextBrush;
            }
            var directConflict = Devices.FirstOrDefault(d => ProfileSelection.DirectConflict(d.IsDefault,d.IsVirtualCable,d.RequestedSelected));
            RoutingText.Text = GetRoutingSnapshot().Status;
            RoutingNotice.Visibility = directConflict == null ? Visibility.Collapsed : Visibility.Visible;
            IncludeDefaultBtn.Tag = directConflict?.Id;
            IncludeDefaultBtn.IsEnabled = !_service.IsRunning;
            RoutingExplanation.Text = directConflict == null ? "" :
                $"Windows is playing through {directConflict.Name}, which is excluded from your selection. Include it here or use managed routing to leave it out.";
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

    private void OnIncludeDefault(object sender, RoutedEventArgs e)
    {
        if (!CanSwitchProfile || _service.IsRunning || IncludeDefaultBtn.Tag is not string shownId) return;
        // A headset can connect while the notice is visible. Resolve the ID
        // again so a click never authorizes a different Windows endpoint.
        if (!LoadDevices()) return;
        var source = Devices.FirstOrDefault(d => d.IsDefault);
        if (source == null || !ProfileSelection.CanIncludeDirect(shownId, source.Id,
                source.IsDefault, source.IsVirtualCable, source.RequestedSelected))
        {
            StatusText.Text = "The Windows output changed. Review the current speaker selection.";
            return;
        }
        source.DirectRequestedSelection = true;
        RoutingNotice.Visibility = Visibility.Collapsed;
        IncludeDefaultBtn.Tag = null;
        StatusText.Text = $"Included {source.Name}. Click Save to keep this selection in a profile.";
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

    private void AddConfiguredOutput(DeviceItem item)
    {
        _service.AddOutput(item.Id);
        _service.SetVolume(item.Id, (float)(item.VolumePercent / 100.0));
        _service.SetDelay(item.Id, (uint)Math.Round(item.DelayMs));
        _service.SetFilter(item.Id, (uint)item.HighPassHz, item.Protect);
        ApplyEq(item);
        _service.SetDynamics(item.Id, (uint)item.DynamicsMode);
        _service.SetLeveling(item.Id, item.Leveling);
    }

    private void OnDeviceSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingDevices || _isExiting || !_service.IsRunning ||
            sender is not FrameworkElement { DataContext: DeviceItem item } || !item.IsSecondary) return;
        try
        {
            if (item.IsSelected) AddConfiguredOutput(item);
            else _service.RemoveOutput(item.Id);
        }
        catch (AudioEngineException ex)
        {
            // The device may disappear between a click and native activation.
            // Remove partial configuration before another refresh can revive it.
            if (item.IsSelected)
            {
                try { _service.RemoveOutput(item.Id); }
                catch (AudioEngineException cleanup) when (cleanup.NativeErrorCode == 2) { }
                catch (AudioEngineException cleanup)
                {
                    StatusText.Text = $"Check {item.Name} and restart playback. {cleanup.Message}";
                    return;
                }
                item.IsSelected = false;
            }
            else if (ex.NativeErrorCode != 2) item.IsSelected = true;
            StatusText.Text = $"{item.Name} · {ex.Message} Refresh devices and retry.";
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
        if (_checkingUpdate || _isExiting || _routingSetupOpen || _microphoneCheckOpen || _profileSwitchOpen) return;
        _checkingUpdate = true;
        UpdateBtn.IsEnabled = LocalUpdateBtn.IsEnabled = false;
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
            CompleteUpdate(exe);
        }
        catch (Exception ex)
        {
            if (!_isExiting)
            {
                var explanation=ReleaseUpdater.Explain(ex);
                StatusText.Text=explanation;
                if(MessageBox.Show(this,$"{explanation}\n\nDetails: {ex.Message}\n\nCurrent version: {ReleaseUpdater.CurrentVersion}\n\nUse Install ZIP to update without GitHub. Open the official releases page anyway? Your existing installation and profiles have not been overwritten.","Update unavailable",MessageBoxButton.YesNo,MessageBoxImage.Warning)==MessageBoxResult.Yes)
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ReleaseUpdater.ReleasesPage){UseShellExecute=true}); }
                    catch(Exception browserError){MessageBox.Show(this,$"Could not open the browser: {browserError.Message}\n{ReleaseUpdater.ReleasesPage}","GitHub releases",MessageBoxButton.OK,MessageBoxImage.Information);}
                }
            }
        }
        finally { _checkingUpdate = false; if (!_isExiting) UpdateBtn.IsEnabled = LocalUpdateBtn.IsEnabled = true; }
    }

    private void CompleteUpdate(string exe)
    {
            if (MessageBox.Show("Update downloaded and checksum verified. Stop multi-output and launch the new version now? Choose No to open its folder instead.", "Update ready", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                if (_service.IsRunning) { _service.Stop(); SetIdleUi("Stopped for update."); }
                var launch=new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
                launch.ArgumentList.Add("--update-launch");
                try { WindowsStartup.RetargetAfterUpdate(exe); }
                catch(Exception ex)
                {
                    MessageBox.Show($"The update is verified, but its startup entry could not be migrated: {ex.Message}. Open Startup settings in the new version and apply again.","Startup settings",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
                using var process=System.Diagnostics.Process.Start(launch) ?? throw new InvalidOperationException("Could not launch update.");
                ExitApplication();
            }
            else
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(exe)!) { UseShellExecute = true });
            }

    }

    private async void OnInstallLocalUpdate(object sender,RoutedEventArgs e)
    {
        if(_checkingUpdate||_isExiting||_routingSetupOpen||_microphoneCheckOpen||_profileSwitchOpen)return;
        _checkingUpdate=true;UpdateBtn.IsEnabled=LocalUpdateBtn.IsEnabled=false;
        try
        {
            var pick=new Microsoft.Win32.OpenFileDialog
            {
                Title="Select official WaveSync update ZIP",Filter="WaveSync update ZIP (*.zip)|*.zip",CheckFileExists=true
            };
            if(pick.ShowDialog(this)!=true)return;
            var zip=pick.FileName;
            var version=ReleaseUpdater.LocalVersion(zip,ReleaseUpdater.CurrentVersion);
            var checksumPath=zip+".sha256";
            if(!File.Exists(checksumPath))
            {
                var hashPick=new Microsoft.Win32.OpenFileDialog
                {
                    Title="Select separately obtained trusted SHA-256 checksum",Filter="SHA-256 checksum (*.sha256)|*.sha256",CheckFileExists=true
                };
                if(hashPick.ShowDialog(this)!=true)return;
                checksumPath=hashPick.FileName;
            }
            if(new FileInfo(checksumPath).Length>1024)throw new InvalidDataException("Checksum file too large.");
            var hash=File.ReadAllText(checksumPath);
            if(MessageBox.Show(this,$"Install WaveSync {version} from this ZIP and verify it against the selected checksum? Only use a trusted build and checksum. No GitHub connection is required. Your existing installation and profiles are kept.","Offline update",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            StatusText.Text="Verifying local update…";
            var exe=await ReleaseUpdater.InstallLocalAsync(zip,hash);
            if(_isExiting)return;
            StatusText.Text=$"Verified offline update: {version}";
            CompleteUpdate(exe);
        }
        catch(Exception ex){if(!_isExiting){StatusText.Text="Local update failed.";MessageBox.Show(this,ex.Message,"Local update",MessageBoxButton.OK,MessageBoxImage.Warning);}}
        finally{_checkingUpdate=false;if(!_isExiting)UpdateBtn.IsEnabled=LocalUpdateBtn.IsEnabled=true;}
    }

    private void ApplyEq(DeviceItem item) =>
        _service.SetEq(item.Id, item.BassDb, item.MidDb, item.TrebleDb, item.EqEnabled);

    // The model, not a focus-dependent UI event, is authoritative.
    // Restoring a profile attaches the listener only after initialization.
    private void OnDeviceDspChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loadingDevices || _isExiting || !_service.IsRunning ||
            sender is not DeviceItem item || !item.IsSelected || !item.IsSecondary) return;
        try
        {
            switch (e.PropertyName)
            {
                case nameof(DeviceItem.DynamicsMode):
                    _service.SetDynamics(item.Id, (uint)item.DynamicsMode);
                    break;
                case nameof(DeviceItem.Leveling):
                    _service.SetLeveling(item.Id, item.Leveling);
                    break;
                case nameof(DeviceItem.DelayMs):
                    _service.SetDelay(item.Id, (uint)Math.Round(item.DelayMs));
                    break;
                case nameof(DeviceItem.EqEnabled):
                case nameof(DeviceItem.BassDb):
                case nameof(DeviceItem.MidDb):
                case nameof(DeviceItem.TrebleDb):
                    ApplyEq(item);
                    break;
                case nameof(DeviceItem.HighPassHz):
                case nameof(DeviceItem.Protect):
                    _service.SetFilter(item.Id,(uint)item.HighPassHz,item.Protect);
                    break;
            }
        }
        catch (Exception ex) { StatusText.Text = $"Audio enhancement unavailable: {ex.Message}"; }
    }

    private void OnActionClick(object sender, RoutedEventArgs e) => TogglePlayback();

    private void TogglePlayback(string? expectedSource = null,string[]? expectedIds = null,bool unattended=false)
    {
        if (_microphoneCheckOpen || _routingSetupOpen || _checkingUpdate || _profileSwitchOpen || _isExiting) return;
        try
        {
            if (!_service.IsRunning)
            {
                if (!LoadDevices()) return;
                var source = Devices.FirstOrDefault(d => d.IsDefault);
                if (source == null) throw new InvalidOperationException("No Windows default playback source found. Refresh devices.");
                if(unattended&&(source.IsVirtualCable||expectedIds==null||!string.Equals(source.Id,expectedSource,StringComparison.OrdinalIgnoreCase)||!Devices.Where(d=>!d.IsVirtualCable&&d.RequestedSelected).Select(d=>d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(expectedIds)))
                    throw new InvalidOperationException("Startup routing or speakers changed. Start manually.");
                if (ProfileSelection.DirectConflict(source.IsDefault,source.IsVirtualCable,source.RequestedSelected))
                {
                    if (!unattended)
                    {
                        _trayManager.ShowWindow();
                        MixerScroll.ScrollToTop();
                        IncludeDefaultBtn.Focus();
                    }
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
                    if (source == null || (unattended&&source.IsVirtualCable) || !string.Equals(source.Id,expectedSource,StringComparison.OrdinalIgnoreCase) || !actual.SetEquals(expectedIds))
                        throw new InvalidOperationException("Routing or saved speaker availability changed. Playback remains stopped.");
                    selected = Devices.Where(d=>d.IsSecondary&&d.IsSelected).ToList();
                }
                // Clear stale native selections left by an earlier failed start.
                _service.Stop();
                _managedSessionSource = source.IsVirtualCable ? source.Id : null;
                _service.SetManagedSource(_managedSessionSource);
                _driftActive=!unattended&&DriftBox.IsChecked==true;
                _service.ConfigureDrift(_driftActive);
                _driftSessions.Clear();
                foreach (var item in selected) AddConfiguredOutput(item);

                _service.Start();
                var started = _service.GetStatus().OutputCount;
                if (expectedIds != null && started != selected.Count)
                {
                    _service.Stop();
                    _managedSessionSource = null;
                    SetIdleUi("Not all profile outputs started. Playback remains stopped.");
                    throw new InvalidOperationException("Not all selected outputs started. Check the speaker connections.");
                }
                _telemetryTimer.Start();
                SetActiveUi();
                if (started != selected.Count)
                    StatusText.Text = $"Only {started} of {selected.Count} selected outputs started. Check connections and restart playback.";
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
            if(unattended)
            {
                try{_service.Stop();_managedSessionSource=null;SetIdleUi("Automatic streaming unavailable: "+ex.Message);}
                catch{StatusText.Text="Startup playback cleanup failed. Open WaveSync to inspect playback.";}
                _trayManager.NotifyProfileLoaded(StatusText.Text);
            }
            else MessageBox.Show(ex.Message, "WaveSync", MessageBoxButton.OK, MessageBoxImage.Error);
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
            UpdateQueueHealth();
        }
    }

    private void UpdateQueueHealth()
    {
        var tick=Environment.TickCount64;
        var active=Devices.Where(d=>d.IsSecondary&&d.IsSelected).Select(d=>d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var key in _queueTrends.Keys.Where(k=>!active.Contains(k)).ToArray())_queueTrends.Remove(key);
        foreach(var key in _driftSessions.Keys.Where(k=>!active.Contains(k)).ToArray())_driftSessions.Remove(key);
        foreach(var item in Devices)
        {
            if(!item.IsSecondary||!item.IsSelected)
            {
                item.QueueHealth = "";
                continue;
            }
            try
            {
                var health=_service.GetOutputHealth(item.Id);
                if(health==null)
                {
                    _queueTrends.Remove(item.Id);
                    if(_driftSessions.TryGetValue(item.Id,out var previous)&&previous.Applied.GetValueOrDefault()!=0)
                    { StopDriftTrial("Corrected output telemetry lost. Restart playback to continue."); return; }
                    _driftSessions.Remove(item.Id);item.QueueHealth="Output telemetry unavailable";continue;
                }
                var h=health.Value;
                if(!_queueTrends.TryGetValue(item.Id,out var trend))_queueTrends[item.Id]=trend=new QueueTrend();
                var reading=new QueueReading(tick,h.Generation,h.SampleRate,h.QueuedFrames,h.CapacityFrames,h.DelayMs,h.Underruns,h.Overruns);
                var report=trend.Add(reading);
                item.QueueHealth=report==null?"Queue sample unavailable":
                    $"Queue {report.QueueMs:F0} ms · {report.State} · Underruns {h.Underruns} · overruns {h.Overruns}"+
                    (report.ChangeMs is double change?$" · 30 s trend {change:+0.0;-0.0;0.0} ms":"");
                if(_driftActive&&!UpdateDrift(item,h,reading))return;
            }
            catch
            {
                if(_driftSessions.TryGetValue(item.Id,out var previous)&&previous.Applied.GetValueOrDefault()!=0)
                {StopDriftTrial("Rate correction could not be verified. Restart playback to continue.");return;}
                _queueTrends.Remove(item.Id);item.QueueHealth="Output telemetry unavailable";
            }
        }
    }

    private bool UpdateDrift(DeviceItem item,WaveSync.Interop.AudioEngineNative.NativeOutputHealth h,QueueReading reading)
    {
        if(!_driftSessions.TryGetValue(item.Id,out var state)||state.Generation!=h.Generation)
            _driftSessions[item.Id]=state=new DriftSession(h.Generation);
        if(state.Unsupported){item.QueueHealth+="\nRate adjustment unavailable · normal playback";return true;}
        var decision=state.Controller.Add(reading);
        if(state.Applied!=decision.Ppm)
        {
            if(!_service.SetOutputRatePpm(item.Id,h,decision.Ppm))
            {
                // If a previous nonzero rate cannot be restored, stop the
                // stream rather than leave an unverified correction active.
                if(state.Applied.GetValueOrDefault()!=0&&!_service.SetOutputRatePpm(item.Id,h,0))
                {StopDriftTrial("Could not restore nominal stream rate. Restart playback to continue.");return false;}
                state.Applied=0;state.Unsupported=true;
                item.QueueHealth+="\nRate adjustment unavailable · normal playback";
                return true;
            }
            state.Applied=decision.Ppm;
        }
        item.QueueHealth+=$"\n{decision.State} · {decision.Ppm:+0;-0;0} ppm";
        return true;
    }

    private void StopDriftTrial(string message)
    {
        try{_service.Stop();_managedSessionSource=null;SetIdleUi(message);}
        catch(Exception ex){_driftActive=false;StatusText.Text=$"Could not stop corrected playback: {ex.Message}. Exit WaveSync.";}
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
