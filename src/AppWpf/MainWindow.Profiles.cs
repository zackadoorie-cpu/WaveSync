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

public partial class MainWindow
{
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
            if (old != null)
            {
                var visible = Devices.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var disconnected = old.Devices.Where(d => !visible.Contains(d.Id)).ToArray();
                var note = disconnected.Length == 0 ? "" :
                    $"\n\n{disconnected.Length} saved speaker(s) are disconnected. Replacing this profile saves currently available speakers. Reconnect them first to keep their settings.";
                if (MessageBox.Show($"Replace profile {old.Name}?{note}", "WaveSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            }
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
                ShowMixer();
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

}
