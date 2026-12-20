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
            int direct = Devices.Count(d => d.IsDefault && !d.IsVirtualCable);
            TelemetryText.Text = $"{st.CaptureSampleRate:N0} Hz · {st.OutputCount + direct} speakers ({st.OutputCount} synchronized)";
            if (st.OutputCount == 0)
                TelemetryText.Text += " · Waiting for outputs";
            UpdateQueueHealth();
            _sessionHealth = $"Captured {st.FramesCaptured:N0} frames · starvation episodes {st.BufferUnderruns:N0} · overruns {st.BufferOverruns:N0}";
            RefreshHealthText();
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
                item.PlaybackLabel = item.IsDefault && !item.IsVirtualCable ? "Windows playback" : "";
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
                    _driftSessions.Remove(item.Id);item.QueueHealth="Output unavailable — reconnect or retry playback";item.PlaybackLabel="Output unavailable";continue;
                }
                item.PlaybackLabel = "Streaming";
                var h=health.Value;
                if(!_queueTrends.TryGetValue(item.Id,out var trend))_queueTrends[item.Id]=trend=new QueueTrend();
                var reading=new QueueReading(tick,h.Generation,h.SampleRate,h.QueuedFrames,h.CapacityFrames,h.DelayMs,h.Underruns,h.Overruns);
                var report=trend.Add(reading);
                item.QueueHealth=report==null?"Queue sample unavailable":
                    $"Queue {report.QueueMs:F0} ms · {report.State} · Starvation episodes {h.Underruns} · overruns {h.Overruns}"+
                    (report.ChangeMs is double change?$" · 30 s trend {change:+0.0;-0.0;0.0} ms":"");
                if(_driftActive&&!UpdateDrift(item,h,reading))return;
            }
            catch
            {
                if(_driftSessions.TryGetValue(item.Id,out var previous)&&previous.Applied.GetValueOrDefault()!=0)
                {StopDriftTrial("Rate correction could not be verified. Restart playback to continue.");return;}
                _queueTrends.Remove(item.Id);item.QueueHealth="Output telemetry unavailable";item.PlaybackLabel="Health unavailable";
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

}
