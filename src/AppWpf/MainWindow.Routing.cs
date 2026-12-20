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

}
