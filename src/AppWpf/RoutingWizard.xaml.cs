using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Windows;

namespace WaveSync.Wpf;

public partial class RoutingWizard : Window
{
    private readonly Func<RoutingEndpoint[]?> _refresh;
    private RoutingEndpoint[] _endpoints = [];
    private string? _restoreId;
    private readonly RoutingRecoveryStore _recovery = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveSyncEnhanced", "routing-recovery.json"));
    private RoutingRecoveryRecord? _remembered;
    internal RoutingWizard(Func<RoutingEndpoint[]?> refresh)
    {
        InitializeComponent();
        _refresh = refresh;
        try { _remembered = _recovery.Load(); _restoreId = _remembered?.Id; }
        catch (Exception ex) { SwitchResult.Text = $"Saved restore preference unavailable: {ex.Message}. Choose a physical device manually."; }
        RefreshStatus();
        Activated += (_, _) => RefreshStatus();
    }

    private void RefreshStatus()
    {
        try
        {
            ErrorText.Text = "";
            var endpoints = _refresh();
            if (endpoints == null) throw new InvalidOperationException("Device refresh failed. Try again.");
            _endpoints = endpoints;
            var state = RoutingSetup.Inspect(endpoints);
            var current = endpoints.SingleOrDefault(d => d.IsDefault);
            var selectedId = (RestoreBox.SelectedItem as RoutingEndpoint)?.Id ?? _restoreId;
            var physical = endpoints.Where(d => !RoutingSetup.IsCableInput(d.Name)).ToArray();
            RestoreBox.ItemsSource = physical;
            RestoreBox.SelectedItem = physical.FirstOrDefault(d => string.Equals(d.Id, selectedId, StringComparison.OrdinalIgnoreCase));
            var remembered = RoutingRecoveryStore.Find(_remembered, endpoints);
            RecoveryText.Text = _remembered == null ? "No saved restore device. Choose a physical output when restoring."
                : remembered != null ? $"Remembered direct playback: {remembered.Name}"
                : $"Previous output ({_remembered.Name}) is disconnected or unavailable. Choose another active physical device.";
            EnableFullBtn.IsEnabled = state.Stage == RoutingStage.SelectCable && state.CableCount == 1;
            RestoreBtn.IsEnabled = state.Stage == RoutingStage.ManagedReady && physical.Length > 0;
            RestoreBox.IsEnabled = RestoreBtn.IsEnabled;
            if (current != null && !RoutingSetup.IsCableInput(current.Name)) _restoreId = current.Id;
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
            _endpoints = [];
            EnableFullBtn.IsEnabled = RestoreBtn.IsEnabled = RestoreBox.IsEnabled = false;
            StageText.Text = "Detection unavailable";
            DefaultText.Text = CountText.Text = "";
            InstallText.Text = SwitchText.Text = ReadyText.Text = RecoveryText.Text = "";
            ErrorText.Text = ex.Message;
        }
    }

    private void Open(string target, string? args = null)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = args ?? "" }); }
        catch (Exception ex) { ErrorText.Text = $"Could not open: {ex.Message}"; }
    }

    private void OnEnableFull(object sender,RoutedEventArgs e)
    {
        RefreshStatus();
        if(!EnableFullBtn.IsEnabled)return;
        var target=_endpoints.Single(d=>RoutingSetup.IsCableInput(d.Name));
        ChangeDefault(target,true);
    }
    private void OnRestore(object sender,RoutedEventArgs e)
    {
        RefreshStatus();
        if(!RestoreBtn.IsEnabled||RestoreBox.SelectedItem is not RoutingEndpoint target)
        {SwitchResult.Text="Choose your usual physical playback device.";return;}
        ChangeDefault(target,false);
    }
    private void ChangeDefault(RoutingEndpoint target,bool managed)
    {
        var current=_endpoints.SingleOrDefault(d=>d.IsDefault);
        if(current==null)return;
        string detail=managed
            ? "Confirm CABLE Output listening and other monitoring routes are disabled. Windows may be silent until you start WaveSync. Lower physical speaker levels before starting."
            : "WaveSync will remain stopped; Windows will play directly through the selected device.";
        if(System.Windows.MessageBox.Show($"Change all Windows playback defaults (including communications) from {current.Name} to {target.Name}?\n\n{detail}\n\nNo recording defaults or saved profiles will change.","Speaker routing",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        try
        {
            // Save the escape route BEFORE attempting any change; if persistence
            // fails, use the manual Windows route rather than lose recovery.
            if(managed)
            {
                _recovery.Remember(current);
                _remembered = _recovery.Load();
                _restoreId=current.Id;
            }
            WindowsPlaybackPolicy.Switch(current.Id,target.Id);
            if(!managed) _restoreId=target.Id;
            RefreshStatus();
            SwitchResult.Text=_endpoints.Any(d=>d.IsDefault&&d.Id==target.Id)
                ? (managed?"Full speaker control source selected. Return to speakers and start when ready.":"Direct playback restored.")
                : "Windows policy switch completed, but WaveSync could not confirm the refreshed default. Check Windows Sound.";
        }
        catch(Exception ex)
        {
            RefreshStatus();
            SwitchResult.Text=$"{ex.Message} Open Windows Sound for manual switching.";
        }
    }

    private void OnDownload(object sender, RoutedEventArgs e) => Open("https://vb-audio.com/Cable/");
    private void OnSound(object sender, RoutedEventArgs e) => Open("ms-settings:sound");
    private void OnRecording(object sender, RoutedEventArgs e) => Open("control.exe", "mmsys.cpl,,1");
    private void OnRefresh(object sender, RoutedEventArgs e) => RefreshStatus();
    private void OnDone(object sender, RoutedEventArgs e) => Close();
}
