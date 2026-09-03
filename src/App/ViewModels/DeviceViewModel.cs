using CommunityToolkit.Mvvm.ComponentModel;

namespace WaveSync.ViewModels;

/// <summary>
/// ViewModel for a single audio device in the device list.
/// </summary>
public partial class DeviceViewModel : ObservableObject
{
    /// <summary>Windows endpoint device ID.</summary>
    public string Id { get; }

    /// <summary>Friendly display name.</summary>
    public string Name { get; }

    /// <summary>True if this is the default audio device.</summary>
    public bool IsDefault { get; }

    [ObservableProperty]
    private bool? _isSelected = false;

    [ObservableProperty]
    private double _volume = 100.0;

    [ObservableProperty]
    private bool _isActive = true;

    [ObservableProperty]
    private string _statusText = "Ready";

    public DeviceViewModel(string id, string name, bool isDefault, bool isActive)
    {
        Id = id;
        Name = name;
        IsDefault = isDefault;
        IsActive = isActive;
        StatusText = isActive ? "Ready" : "Disconnected";
    }

    /// <summary>
    /// Display name with default indicator.
    /// </summary>
    public string DisplayName => IsDefault ? $"{Name} (Default)" : Name;
}
