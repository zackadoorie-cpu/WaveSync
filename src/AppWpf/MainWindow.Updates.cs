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
    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate || _isExiting || _routingSetupOpen || _microphoneCheckOpen || _profileSwitchOpen) return;
        _checkingUpdate = true;
        UpdateBtn.IsEnabled = LocalUpdateBtn.IsEnabled = false;
        try
        {
            StatusText.Text = "Checking GitHub releases…";
            var release = await ReleaseUpdater.CheckAsync();
            if (_isExiting) return;
            if (release == null)
            {
                StatusText.Text = $"No newer published package (current {ReleaseUpdater.CurrentVersion}).";
                return;
            }
            if (MessageBox.Show($"WaveSync Enhanced {release.Version} is available. Download and verify it in a separate folder? Your current version and profiles will be kept.", "Update available", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                StatusText.Text = "Update declined.";
                return;
            }
            StatusText.Text = $"Downloading {release.Version}…";
            var exe = await ReleaseUpdater.DownloadAsync(release);
            if (_isExiting) return;
            StatusText.Text = $"Verified update: {release.Version}";
            CompleteUpdate(exe);
        }
        catch (Exception ex)
        {
            if (!_isExiting)
            {
                var explanation=ReleaseUpdater.Explain(ex);
                StatusText.Text=explanation;
                if(MessageBox.Show(this,$"{explanation}\n\nDetails: {ex.Message}\n\nCurrent version: {ReleaseUpdater.CurrentVersion}\n\nUse Install ZIP to update without GitHub. Open the official releases page anyway? Your existing installation and profiles have not been overwritten.","Update unavailable",MessageBoxButton.YesNo,MessageBoxImage.Warning)==MessageBoxResult.Yes)
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ReleaseUpdater.ReleasesPage){UseShellExecute=true}); }
                    catch(Exception browserError){MessageBox.Show(this,$"Could not open the browser: {browserError.Message}\n{ReleaseUpdater.ReleasesPage}","GitHub releases",MessageBoxButton.OK,MessageBoxImage.Information);}
                }
            }
        }
        finally { _checkingUpdate = false; if (!_isExiting) UpdateBtn.IsEnabled = LocalUpdateBtn.IsEnabled = true; }
    }

    private void CompleteUpdate(string exe)
    {
            if (MessageBox.Show("Update downloaded and checksum verified. Stop multi-output and launch the new version now? Choose No to open its folder instead.", "Update ready", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                if (_service.IsRunning) { _service.Stop(); SetIdleUi("Stopped for update."); }
                var launch=new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
                launch.ArgumentList.Add("--update-launch");
                try { WindowsStartup.RetargetAfterUpdate(exe); }
                catch(Exception ex)
                {
                    MessageBox.Show($"The update is verified, but its startup entry could not be migrated: {ex.Message}. Open Startup settings in the new version and apply again.","Startup settings",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
                using var process=System.Diagnostics.Process.Start(launch) ?? throw new InvalidOperationException("Could not launch update.");
                ExitApplication();
            }
            else
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(exe)!) { UseShellExecute = true });
            }

    }

    private async void OnInstallLocalUpdate(object sender,RoutedEventArgs e)
    {
        if(_checkingUpdate||_isExiting||_routingSetupOpen||_microphoneCheckOpen||_profileSwitchOpen)return;
        _checkingUpdate=true;UpdateBtn.IsEnabled=LocalUpdateBtn.IsEnabled=false;
        try
        {
            var pick=new Microsoft.Win32.OpenFileDialog
            {
                Title="Select official WaveSync update ZIP",Filter="WaveSync update ZIP (*.zip)|*.zip",CheckFileExists=true
            };
            if(pick.ShowDialog(this)!=true)return;
            var zip=pick.FileName;
            var version=ReleaseUpdater.LocalVersion(zip,ReleaseUpdater.CurrentVersion);
            var checksumPath=zip+".sha256";
            if(!File.Exists(checksumPath))
            {
                var hashPick=new Microsoft.Win32.OpenFileDialog
                {
                    Title="Select separately obtained trusted SHA-256 checksum",Filter="SHA-256 checksum (*.sha256)|*.sha256",CheckFileExists=true
                };
                if(hashPick.ShowDialog(this)!=true)return;
                checksumPath=hashPick.FileName;
            }
            if(new FileInfo(checksumPath).Length>1024)throw new InvalidDataException("Checksum file too large.");
            var hash=File.ReadAllText(checksumPath);
            if(MessageBox.Show(this,$"Install WaveSync {version} from this ZIP and verify it against the selected checksum? Only use a trusted build and checksum. No GitHub connection is required. Your existing installation and profiles are kept.","Offline update",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            StatusText.Text="Verifying local update…";
            var exe=await ReleaseUpdater.InstallLocalAsync(zip,hash);
            if(_isExiting)return;
            StatusText.Text=$"Verified offline update: {version}";
            CompleteUpdate(exe);
        }
        catch(Exception ex){if(!_isExiting){StatusText.Text="Local update failed.";MessageBox.Show(this,ex.Message,"Local update",MessageBoxButton.OK,MessageBoxImage.Warning);}}
        finally{_checkingUpdate=false;if(!_isExiting)UpdateBtn.IsEnabled=LocalUpdateBtn.IsEnabled=true;}
    }

}
