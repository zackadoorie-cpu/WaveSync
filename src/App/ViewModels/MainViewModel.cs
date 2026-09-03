using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WaveSync.Services;

namespace WaveSync.ViewModels;

/// <summary>
/// Main ViewModel for the application.
/// Coordinates device list, start/stop, and status display.
/// 
/// Architecture rule: No P/Invoke calls here — all goes through IAudioEngineService.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly IAudioEngineService _audioService;

    public ObservableCollection<DeviceViewModel> Devices { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private bool _isRunning;

    [ObservableProperty]
    private string _statusMessage = "Ready — Select output devices and press Start";

    [ObservableProperty]
    private string _engineInfo = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    public MainViewModel(IAudioEngineService audioService)
    {
        _audioService = audioService;
        _audioService.DeviceEventOccurred += (id, type) =>
        {
            StatusMessage = $"Device change detected: {type}";
            LoadDevices();
        };
        LoadDevices();
    }

    /// <summary>
    /// Enumerate and load available audio devices.
    /// </summary>
    [RelayCommand]
    private void LoadDevices()
    {
        try
        {
            HasError = false;
            Devices.Clear();

            _audioService.RefreshDevices();
            var devices = _audioService.GetDevices();

            foreach (var dev in devices)
            {
                Devices.Add(new DeviceViewModel(
                    dev.Id,
                    dev.Name,
                    dev.IsDefault,
                    dev.IsActive
                ));
            }

            StatusMessage = $"Found {Devices.Count} audio device(s)";
        }
        catch (Exception ex)
        {
            ShowError($"Failed to load devices: {ex.Message}");
        }
    }

    /// <summary>
    /// Start multi-output playback.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        try
        {
            HasError = false;

            // Add selected devices as outputs
            var selectedDevices = Devices.Where(d => d.IsSelected == true).ToList();

            if (selectedDevices.Count < 1)
            {
                ShowError("Please select at least one output device.");
                return;
            }

            foreach (var dev in selectedDevices)
            {
                _audioService.AddOutput(dev.Id);
            }

            _audioService.Start();
            IsRunning = true;

            // Apply volumes
            foreach (var dev in selectedDevices)
            {
                _audioService.SetVolume(dev.Id, (float)(dev.Volume / 100.0));
                dev.StatusText = "Playing";
            }

            StatusMessage = $"Playing audio on {selectedDevices.Count} device(s)";
        }
        catch (Exception ex)
        {
            ShowError($"Failed to start: {ex.Message}");
        }
    }

    private bool CanStart() => !IsRunning;

    /// <summary>
    /// Stop multi-output playback.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        try
        {
            HasError = false;
            _audioService.Stop();
            IsRunning = false;

            foreach (var dev in Devices)
            {
                dev.StatusText = dev.IsActive ? "Ready" : "Disconnected";
            }

            StatusMessage = "Stopped";
        }
        catch (Exception ex)
        {
            ShowError($"Failed to stop: {ex.Message}");
        }
    }

    private bool CanStop() => IsRunning;

    /// <summary>
    /// Update volume for a device (called from UI slider).
    /// </summary>
    public void UpdateDeviceVolume(DeviceViewModel device)
    {
        if (!IsRunning) return;

        try
        {
            _audioService.SetVolume(device.Id, (float)(device.Volume / 100.0));
        }
        catch
        {
            // Volume change is non-critical — don't show error
        }
    }

    private void ShowError(string message)
    {
        HasError = true;
        ErrorMessage = message;
        StatusMessage = "Error";
    }
}
