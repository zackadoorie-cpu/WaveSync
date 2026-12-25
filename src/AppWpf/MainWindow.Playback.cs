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
                case nameof(DeviceItem.VolumePercent):
                    _service.SetVolume(item.Id, (float)(item.VolumePercent / 100.0));
                    break;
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
                        ShowMixer();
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

}
