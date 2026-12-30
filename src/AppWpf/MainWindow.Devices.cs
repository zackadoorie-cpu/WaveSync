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
                    Alias = _speakerNames.GetValueOrDefault(dev.Id),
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
            RefreshMixer();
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

}
