using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using WaveSync.Interop;

namespace WaveSync.Wpf;

internal sealed record SpeakerProbeTarget(string Id, string Name, bool Direct, bool Participating);

public partial class MicrophoneCheckWindow : Window
{
    private bool _busy;
    private bool _cancelRepeat;
    private readonly SpeakerProbeTarget[] _targets;
    private readonly Func<bool> _configurationUnchanged;
    private readonly string? _managedSource;
    private readonly Func<DelayPreviewRow[], bool> _tryDelays;
    private DelayPreviewRow[]? _pendingPreview;
    private readonly Dictionary<string, (string Name, AcousticSummary Summary)> _summaries = new(StringComparer.OrdinalIgnoreCase);
    internal MicrophoneCheckWindow(SpeakerProbeTarget[] speakers, Func<bool> configurationUnchanged, string? managedSource, Func<DelayPreviewRow[], bool> tryDelays)
    {
        _targets = speakers;
        _configurationUnchanged = configurationUnchanged;
        _managedSource = managedSource;
        _tryDelays = tryDelays;
        InitializeComponent();
        ManagedPathBox.IsEnabled = managedSource != null;
        PathHelpText.Text = managedSource != null
            ? "Managed path uses the real loopback, jitter buffer and renderer at zero extra delay, with DSP bypassed and a fixed low-level cap. Pause all other audio and disable monitoring."
            : "Managed-path measurement requires CABLE Input as Windows default. Isolated testing remains available.";
        ManagedPathBox.Checked += (_, _) => ClearSummary();
        ManagedPathBox.Unchecked += (_, _) => ClearSummary();
        SpeakerBox.ItemsSource = speakers;
        SpeakerBox.SelectedIndex = -1;
        Refresh();
        MicBox.SelectionChanged += (_, _) => ClearSummary();
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
    }
    private void Refresh()
    {
        try
        {
            var items = new AudioEngineNative.MicInfo[64];
            var code = AudioEngineNative.ListMicrophones(items, items.Length, out int count);
            if (code != 0 || count < 0 || count > items.Length) throw new InvalidOperationException($"Enumeration failed ({code}).");
            MicBox.ItemsSource = items.Take(count).Where(m => !string.IsNullOrWhiteSpace(m.Id)).ToArray();
            MicBox.SelectedIndex = -1;
            ResultText.Text = count == 0 ? "No active recording endpoints. Check Windows microphone settings." : "Select a physical microphone. Microphone is off.";
        }
        catch (Exception ex) { MicBox.ItemsSource = null; ResultText.Text = ex.Message; }
    }
    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();
    private async void OnCheck(object sender, RoutedEventArgs e)
    {
        if (_busy || MicBox.SelectedItem is not AudioEngineNative.MicInfo mic) { ResultText.Text = "Select a recording endpoint first."; return; }
        if (mic.Name.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase) || mic.Name.Contains("Stereo Mix", StringComparison.OrdinalIgnoreCase))
        { ResultText.Text = "Choose a physical microphone, not a loopback input."; return; }
        _busy = true;
        SetControls(false);
        ResultText.Text = $"Checking {mic.Name}… speak normally now.";
        try
        {
            var result = await Task.Run(() => { var code = AudioEngineNative.CheckMicrophone(mic.Id, out var report); return (code, report); });
            if (result.code != 0)
            {
                ResultText.Text = $"Microphone check failed ({result.code}). Check Windows microphone permission, connection or format (float32/PCM16 supported). No audio retained.";
                return;
            }
            var r = result.report;
            string level = r.Rms > 0 ? $"{20 * Math.Log10(r.Rms):F1} dBFS RMS" : "silent";
            bool usable = r.Rms >= .001 && r.Clipped == 0 && r.Invalid == 0 && r.TimestampErrors == 0 && r.Discontinuities == 0;
            ResultText.Text = $"{(usable ? "Signal and packet timing check passed" : "Check signal level or packet timing before calibration")}\n{r.SampleRate:N0} Hz · {r.Channels} channels · {r.Frames:N0} frames\nSignal: {level} · Peak: {r.Peak:P0}\nClipped samples: {r.Clipped} · Invalid samples: {r.Invalid}\nTimestamp errors: {r.TimestampErrors} · Discontinuities: {r.Discontinuities}\nMicrophone is off. No delays changed. This is not yet a speaker latency measurement.";
        }
        catch (Exception ex) { ResultText.Text = $"Check failed: {ex.Message}"; }
        finally { _busy = false; SetControls(true); }
    }
    private void SetControls(bool enabled)
    {
        CheckBtn.IsEnabled = RefreshBtn.IsEnabled = DoneBtn.IsEnabled = MicBox.IsEnabled = SpeakerBox.IsEnabled = SpeakerBtn.IsEnabled = MeasureBtn.IsEnabled = RepeatBtn.IsEnabled = ClearSummaryBtn.IsEnabled = PreviewDelayBtn.IsEnabled = enabled;
        ManagedPathBox.IsEnabled = enabled && _managedSource != null;
        TryDelayBtn.IsEnabled = enabled && _pendingPreview != null;
    }

    private async void OnSpeakerTest(object sender, RoutedEventArgs e)
    {
        if (_busy || SpeakerBox.SelectedItem is not SpeakerProbeTarget target) { SpeakerResult.Text = "Select a physical speaker first."; return; }
        if (System.Windows.MessageBox.Show($"Play one short test sound through {target.Name}? Keep device volume low and pause other audio.", "AutoSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _busy = true;
        SetControls(false);
        SpeakerResult.Text = $"Testing {target.Name}…";
        try
        {
            var code = await Task.Run(() => AudioEngineNative.TestSpeaker(target.Id));
            SpeakerResult.Text = code == 0 ? "Test stream completed. Did you hear the chirp on the selected speaker? This does not measure latency yet." :
                $"Test failed ({code}). Check device connection and supported mix format. No settings changed.";
        }
        catch (Exception ex) { SpeakerResult.Text = $"Test failed: {ex.Message}"; }
        finally { _busy = false; SetControls(true); }
    }
    private async void OnMeasure(object sender, RoutedEventArgs e)
    {
        if (_busy || SpeakerBox.SelectedItem is not SpeakerProbeTarget target || MicBox.SelectedItem is not AudioEngineNative.MicInfo mic)
        { MeasureResult.Text = "Select a physical speaker and microphone."; return; }
        if (mic.Name.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase) || mic.Name.Contains("Stereo Mix", StringComparison.OrdinalIgnoreCase))
        { MeasureResult.Text = "Choose a physical microphone, not a loopback input."; return; }
        if (System.Windows.MessageBox.Show($"Play one short chirp on {target.Name} and briefly capture {mic.Name}? Lower the device volume, pause other audio, and confirm monitoring is disabled. No recording is saved or sent.", "AutoSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _busy = true;
        SetControls(false);
        MeasureResult.Text = "Measuring… keep the room quiet.";
        try
        {
            var result = await Task.Run(() => { var code = AudioEngineNative.MeasureSpeaker(target.Id,mic.Id,out var report); return (code,report); });
            var r = result.report;
            MeasureResult.Text = result.code != 0 ? $"Measurement unavailable ({result.code}). Check connection, format, microphone permission or packet continuity. No changes made." :
                r.Accepted != 1 ? "No reliable chirp detected. Check that the selected speaker is audible, the mic is near the listening position and the room is quiet." :
                $"Speaker: {target.Name}\nEstimated test-stream arrival: {r.LagSamples / 8.0:F1} ms\nCorrelation: {r.Score:F2} · Competing arrival: {r.CompetingScore:F2}\nSoftware start bracket: {r.StartBracketMs:F2} ms\nDiagnostic only: this is not calibrated full-engine latency. Repeat to assess stability. No delays changed.";
        }
        catch (Exception ex) { MeasureResult.Text = $"Measurement failed: {ex.Message}"; }
        finally { _busy = false; SetControls(true); }
    }
    private void InvalidatePreview()
    {
        _pendingPreview = null;
        TryDelayBtn.IsEnabled = false;
    }

    private void ClearSummary()
    {
        InvalidatePreview();
        _summaries.Clear();
        SummaryText.Text = "No stable results.";
        RepeatResult.Text = "No repeatability result yet.";
        RepeatProgress.Value = 0;
        DelayPreviewText.Text = "Measure every participating speaker first.";
    }

    private void UpdateSummary()
    {
        InvalidatePreview();
        DelayPreviewText.Text = "Measurements changed. Recalculate the preview.";
        SummaryText.Text = _summaries.Count == 0 ? "No stable results." :
            string.Join("\n", _summaries.Values.OrderBy(v => v.Summary.MedianMs).Select(v =>
                $"{v.Name}: {v.Summary.MedianMs:F1} ms (spread {v.Summary.SpreadMs:F1} ms)"));
    }

    private void OnClearSummary(object sender, RoutedEventArgs e) => ClearSummary();
    private void OnCancelRepeat(object sender, RoutedEventArgs e)
    {
        _cancelRepeat = true;
        CancelRepeatBtn.IsEnabled = false;
        RepeatResult.Text = "Cancelling after the active trial returns. No result will be retained.";
    }

    private async void OnRepeat(object sender, RoutedEventArgs e)
    {
        if (_busy || SpeakerBox.SelectedItem is not SpeakerProbeTarget target || MicBox.SelectedItem is not AudioEngineNative.MicInfo mic)
        { RepeatResult.Text = "Select a physical speaker and microphone."; return; }
        if (mic.Name.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase) || mic.Name.Contains("Stereo Mix", StringComparison.OrdinalIgnoreCase))
        { RepeatResult.Text = "Choose a physical microphone, not a loopback input."; return; }
        var managed = ManagedPathBox.IsChecked == true && _managedSource != null;
        if (managed && !_configurationUnchanged())
        { ClearSummary(); RepeatResult.Text = "Routing changed. Close diagnostics and reopen."; return; }
        var mode = managed ? "managed WaveSync baseline (DSP off, zero delay)" : "isolated test stream";
        if (System.Windows.MessageBox.Show($"Play three quiet chirps on {target.Name} via {mode}, capturing {mic.Name} briefly for each trial? Lower playback volume, pause all other audio, disable monitoring, and keep the mic still. The temporary path may carry other audio if it is not paused. No audio is saved or sent. No delays change.", "AutoSync", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _busy = true;
        _cancelRepeat = false;
        SetControls(false);
        CancelRepeatBtn.IsEnabled = true;
        RepeatProgress.Value = 0;
        _summaries.Remove(target.Id);
        UpdateSummary();
        try
        {
            var trials = new List<AcousticTrial>();
            for (int i = 0; i < AcousticRepeat.TrialCount; i++)
            {
                if (_cancelRepeat) break;
                RepeatResult.Text = $"Trial {i + 1} of {AcousticRepeat.TrialCount} · keep the room quiet.";
                if (managed && !_configurationUnchanged())
                { ClearSummary(); RepeatResult.Text = "Routing changed. Measurements cleared."; return; }
                var result = await Task.Run(() =>
                {
                    AudioEngineNative.AcousticReport report;
                    int code = managed
                        ? AudioEngineNative.MeasureManagedPath(_managedSource!, target.Id, mic.Id, out report)
                        : AudioEngineNative.MeasureSpeaker(target.Id, mic.Id, out report);
                    return (code, report);
                });
                if (_cancelRepeat) break;
                if (result.code != 0 || result.report.Accepted != 1)
                {
                    RepeatResult.Text = $"Trial {i + 1} rejected ({(result.code == 0 ? "unreliable chirp" : $"error {result.code}")}). No stable result retained. Check the mic, device and room.";
                    return;
                }
                var r = result.report;
                trials.Add(new(r.LagSamples, r.Score, r.CompetingScore, r.StartBracketMs));
                RepeatProgress.Value = i + 1;
                if (i + 1 < AcousticRepeat.TrialCount) await Task.Delay(500);
            }
            if (_cancelRepeat) { RepeatResult.Text = "Cancelled. No result retained; microphone is off."; return; }
            if (managed && !_configurationUnchanged()) { ClearSummary(); RepeatResult.Text = "Routing changed. Measurements cleared."; return; }
            var summary = AcousticRepeat.Summarize(trials);
            if (summary == null)
            {
                RepeatResult.Text = "Repeatability check failed: arrival estimates differ by more than 12 ms or confidence/timing is insufficient. No stable result retained.";
                return;
            }
            _summaries[target.Id] = (target.Name, summary);
            UpdateSummary();
            RepeatResult.Text = $"Stable {mode} estimate: {summary.MedianMs:F1} ms\nTrial spread: {summary.SpreadMs:F1} ms · Lowest correlation: {summary.WorstCorrelation:F2}\nLargest software start bracket: {summary.WorstStartBracketMs:F2} ms\nDiagnostic only. Normal concurrent playback timing is not verified. No delays changed.";
        }
        catch (Exception ex) { RepeatResult.Text = $"Repeatability check failed: {ex.Message}"; }
        finally { _busy = false; CancelRepeatBtn.IsEnabled = false; SetControls(true); }
    }

    private void OnPreviewDelay(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        InvalidatePreview();
        if (!_configurationUnchanged())
        {
            ClearSummary();
            DelayPreviewText.Text = "Playback configuration changed or could not be verified. Close diagnostics, refresh devices and measure again.";
            return;
        }
        var participants = _targets.Where(d => d.Participating).ToArray();
        if (participants.Length < 2 || participants.Length > 16)
        {
            DelayPreviewText.Text = "Select two to sixteen participating physical speakers in the main window, then reopen diagnostics.";
            return;
        }
        var missing = participants.Where(d => !_summaries.ContainsKey(d.Id)).Select(d => d.Name).ToArray();
        if (missing.Length > 0)
        {
            DelayPreviewText.Text = "Run three measurements for: " + string.Join(", ", missing);
            return;
        }
        var plan = DelayPreview.Build(participants.Select(d => new DelayPreviewInput(d.Id, d.Name, d.Direct, _summaries[d.Id].Summary.MedianMs)).ToArray());
        if (plan.Error == null && ManagedPathBox.IsChecked == true && _managedSource != null && plan.Rows.All(d => !d.Direct))
        {
            _pendingPreview = plan.Rows;
            TryDelayBtn.IsEnabled = true;
        }
        DelayPreviewText.Text = plan.Error ?? (string.Join("\n", plan.Rows.Select(d =>
            $"{d.Name}: {d.ArrivalMs:F1} ms arrival → {(d.Direct ? "direct (fixed)" : $"+{d.ExtraDelayMs} ms")}")) +
            (ManagedPathBox.IsChecked == true ? "\n\nManaged single-output baseline, zero extra delay and DSP bypassed." : "\n\nIsolated test-stream comparison.") + "\nAbsolute extra-delay estimates, not increments. Normal concurrent playback and DSP may change timing. No settings applied.");
    }

    private void OnTryDelay(object sender, RoutedEventArgs e)
    {
        if (_busy || _pendingPreview == null || ManagedPathBox.IsChecked != true || _managedSource == null) return;
        if (!_configurationUnchanged())
        {
            ClearSummary();
            DelayPreviewText.Text = "Playback configuration changed. Reopen diagnostics and remeasure.";
            return;
        }
        try
        {
            if (_tryDelays(_pendingPreview)) Close();
        }
        catch (Exception ex)
        {
            InvalidatePreview();
            DelayPreviewText.Text = $"Delay trial refused: {ex.Message}. Recalculate before retrying.";
        }
    }

    private void OnDone(object sender, RoutedEventArgs e) => Close();
}
