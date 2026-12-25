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
        if (_loadingDevices || _isExiting ||
            sender is not FrameworkElement { DataContext: DeviceItem item } || !item.IsSecondary) return;
        QueueMixerRefresh();
        if (!_service.IsRunning) return;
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

}
