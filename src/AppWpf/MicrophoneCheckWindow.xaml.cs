using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using WaveSync.Interop;

namespace WaveSync.Wpf;

public partial class MicrophoneCheckWindow : Window
{
    private bool _busy;
    public MicrophoneCheckWindow()
    {
        InitializeComponent();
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
        CheckBtn.IsEnabled = RefreshBtn.IsEnabled = DoneBtn.IsEnabled = MicBox.IsEnabled = false;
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
        finally { _busy = false; CheckBtn.IsEnabled = RefreshBtn.IsEnabled = DoneBtn.IsEnabled = MicBox.IsEnabled = true; }
    }
    private void OnDone(object sender, RoutedEventArgs e) => Close();
}
