using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using WaveSync.Interop;

namespace WaveSync.Wpf;

internal sealed record SpeakerProbeTarget(string Id, string Name);

public partial class MicrophoneCheckWindow : Window
{
    private bool _busy;
    internal MicrophoneCheckWindow(SpeakerProbeTarget[] speakers)
    {
        InitializeComponent();
        SpeakerBox.ItemsSource = speakers;
        SpeakerBox.SelectedIndex = -1;
        Refresh();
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
    private void SetControls(bool enabled) =>
        CheckBtn.IsEnabled = RefreshBtn.IsEnabled = DoneBtn.IsEnabled = MicBox.IsEnabled = SpeakerBox.IsEnabled = SpeakerBtn.IsEnabled = MeasureBtn.IsEnabled = enabled;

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
    private void OnDone(object sender, RoutedEventArgs e) => Close();
}
