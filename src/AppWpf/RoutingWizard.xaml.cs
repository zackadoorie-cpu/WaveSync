using System;
using System.Diagnostics;
using System.Windows;

namespace WaveSync.Wpf;

public partial class RoutingWizard : Window
{
    private readonly Func<RoutingSnapshot?> _refresh;
    internal RoutingWizard(Func<RoutingSnapshot?> refresh)
    {
        InitializeComponent();
        _refresh = refresh;
        RefreshStatus();
        Activated += (_, _) => RefreshStatus();
    }

    private void RefreshStatus()
    {
        try
        {
            ErrorText.Text = "";
            var state = _refresh();
            if (state == null) throw new InvalidOperationException("Device refresh failed. Try again.");
            StageText.Text = state.Status;
            DefaultText.Text = $"Windows output: {state.DefaultName}";
            CountText.Text = $"Active cable endpoints: {state.CableCount} · Other endpoints: {state.SpeakerCount} · Selected outputs: {state.SelectedCount}";
            DownloadButton.Content = state.CableCount == 0 ? "Open official VB-CABLE site" : "VB-CABLE information";
            InstallText.Text = state.CableCount == 0
                ? "No active standard VB-CABLE endpoint was found. Install the optional driver from the vendor, restart Windows if requested, then refresh. An installed but disabled or renamed endpoint may not be detected."
                : "An active standard VB-CABLE playback endpoint was detected. No reinstall needed.";
            SwitchText.Text = state.Stage == RoutingStage.ManagedReady
                ? "CABLE Input is already the Windows multimedia default. In recording devices, make sure CABLE Output → Properties → Listen → Listen to this device is unchecked. Disable other monitoring routes too."
                : "In Windows Sound → Output, choose CABLE Input (VB-Audio Virtual Cable), not your physical speaker. Then return here. Disable CABLE Output listening and any other monitoring routes.";
            ReadyText.Text = state.Stage == RoutingStage.ManagedReady
                ? "Source is ready. Return to WaveSync, select Lenovo and any other speakers, lower their playback levels before starting, and confirm monitoring is disabled. Delay, EQ and other enhancements will be available on physical outputs."
                : "Finish steps 1 and 2 first. In direct mode, the default speaker remains outside DSP.";
        }
        catch (Exception ex)
        {
            StageText.Text = "Detection unavailable";
            DefaultText.Text = CountText.Text = "";
            InstallText.Text = SwitchText.Text = ReadyText.Text = "";
            ErrorText.Text = ex.Message;
        }
    }

    private void Open(string target, string? args = null)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = args ?? "" }); }
        catch (Exception ex) { ErrorText.Text = $"Could not open: {ex.Message}"; }
    }

    private void OnDownload(object sender, RoutedEventArgs e) => Open("https://vb-audio.com/Cable/");
    private void OnSound(object sender, RoutedEventArgs e) => Open("ms-settings:sound");
    private void OnRecording(object sender, RoutedEventArgs e) => Open("control.exe", "mmsys.cpl,,1");
    private void OnRefresh(object sender, RoutedEventArgs e) => RefreshStatus();
    private void OnDone(object sender, RoutedEventArgs e) => Close();
}
