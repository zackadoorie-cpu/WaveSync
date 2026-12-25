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
    private InstanceActivation? _activation;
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
                if(!startup && (update || !InstanceActivation.TrySignal(InstanceActivation.EventName)))MessageBox.Show("WaveSync is already running. Open it from the system tray.","WaveSync",MessageBoxButton.OK,MessageBoxImage.Information);
                Shutdown();return;
            }
            // Optional shell integration must never prevent audio startup.
            try
            {
                _activation = new InstanceActivation(InstanceActivation.EventName, () =>
                {
                    try
                    {
                        if (!Dispatcher.HasShutdownStarted)
                            Dispatcher.BeginInvoke(new Action(() => (MainWindow as WaveSync.Wpf.MainWindow)?.ShowExistingWindow()));
                    }
                    catch (InvalidOperationException) { /* Dispatcher is shutting down. */ }
                });
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            var window=new MainWindow();
            MainWindow=window;
            if(!minimized)window.Show();
            if(startup)window.RestoreStartupProfile();
            // The old instance has released playback and this window opened successfully.
            if (e.Args is ["--update-launch", var previousExe])
            {
                try { WindowsStartup.RetargetAfterUpdate(previousExe, WindowsStartup.CurrentExe); }
                catch (Exception migrationError)
                {
                    MessageBox.Show(window, $"Reapply Windows startup settings. {migrationError.Message}",
                        "Startup settings", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        catch(Exception ex)
        {
            MessageBox.Show($"WaveSync could not start: {ex.Message}","WaveSync",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) (MainWindow as WaveSync.Wpf.MainWindow)?.MarkSessionEnding();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activation?.Dispose();
        if(_ownsInstance)_instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
