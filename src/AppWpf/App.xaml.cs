using System;
using System.Linq;
using System.Threading;
using System.Windows;
using MessageBox=System.Windows.MessageBox;

namespace WaveSync.Wpf;

public partial class App : System.Windows.Application
{
    private Mutex? _instance;
    private bool _ownsInstance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var startup=e.Args.Contains("--startup",StringComparer.Ordinal);
        var minimized=startup&&e.Args.Contains("--minimized",StringComparer.Ordinal);
        var update=e.Args.Contains("--update-launch",StringComparer.Ordinal);
        try
        {
            _instance=new Mutex(false,@"Local\WaveSyncEnhanced-Playback");
            try { _ownsInstance=_instance.WaitOne(update?TimeSpan.FromSeconds(15):TimeSpan.Zero); }
            catch(AbandonedMutexException){_ownsInstance=true;}
            if(!_ownsInstance)
            {
                if(!startup)MessageBox.Show("WaveSync is already running. Open it from the system tray.","WaveSync",MessageBoxButton.OK,MessageBoxImage.Information);
                Shutdown();return;
            }
            var window=new MainWindow();
            MainWindow=window;
            if(!minimized)window.Show();
            if(startup)window.RestoreStartupProfile();
        }
        catch(Exception ex)
        {
            MessageBox.Show($"WaveSync could not start: {ex.Message}","WaveSync",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        if(_ownsInstance)_instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
