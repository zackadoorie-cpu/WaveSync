using Microsoft.UI.Xaml;
using WaveSync.Services;
using WaveSync.ViewModels;

namespace WaveSync;

/// <summary>
/// Main application window.
/// Minimal code-behind — all logic lives in MainViewModel.
/// </summary>
public sealed partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        // Create the audio engine service and main view model
        var audioService = new AudioEngineService();
        ViewModel = new MainViewModel(audioService);

        this.InitializeComponent();

        // Clean up on window close
        this.Closed += (_, _) =>
        {
            if (ViewModel.IsRunning)
            {
                ViewModel.StopCommand.Execute(null);
            }
            audioService.Dispose();
        };
    }
}
