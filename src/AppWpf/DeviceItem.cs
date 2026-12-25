using System;
using System.ComponentModel;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace WaveSync.Wpf;

public class DeviceItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private double _volumePercent = 100;
    private double _delayMs;
    private int _highPassHz;
    private bool _protect;
    private int _bassDb, _midDb, _trebleDb;
    private bool _eqEnabled;
    private int _dynamicsMode;
    private bool _leveling;
    public bool Leveling { get => _leveling; set { if (_leveling == value) return; _leveling = value; NotifyEffect(nameof(Leveling)); } }
    public int DynamicsMode { get => _dynamicsMode; set { value = Math.Clamp(value, 0, 2); if (_dynamicsMode == value) return; _dynamicsMode = value; NotifyEffect(nameof(DynamicsMode)); } }
    public int BassDb { get => _bassDb; set => SetBand(ref _bassDb, value, nameof(BassDb)); }
    public int MidDb { get => _midDb; set => SetBand(ref _midDb, value, nameof(MidDb)); }
    public int TrebleDb { get => _trebleDb; set => SetBand(ref _trebleDb, value, nameof(TrebleDb)); }
    private void SetBand(ref int field, int value, string name) { value = Math.Clamp(value, -6, 6); if (field == value) return; field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    public bool EqEnabled { get => _eqEnabled; set { if (_eqEnabled == value) return; _eqEnabled = value; NotifyEffect(nameof(EqEnabled)); } }
    public int HighPassHz
    {
        get => _highPassHz;
        set { if (_highPassHz == value) return; _highPassHz = Math.Clamp(value, 0, 500); NotifyEffect(nameof(HighPassHz)); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HighPassDisplay))); }
    }
    public string HighPassDisplay => IsDefault ? "—" : HighPassHz == 0 ? "Off" : $"{HighPassHz} Hz";
    public bool Protect
    {
        get => _protect;
        set { if (_protect == value) return; _protect = value; NotifyEffect(nameof(Protect)); }
    }

    public required string Id { get; set; }
    public required string Name { get; set; }
    public bool IsDefault { get; set; }

    public bool IsVirtualCable { get; set; }
    private bool _directRequestedSelection;
    public bool DirectRequestedSelection
    {
        get => _directRequestedSelection;
        set
        {
            if (_directRequestedSelection == value) return;
            _directRequestedSelection = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RoleLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RequestedSelected)));
        }
    }
    public bool RequestedSelected => !IsVirtualCable && (IsDefault ? DirectRequestedSelection : IsSelected);
    public bool IsSecondary => !IsDefault && !IsVirtualCable;
    public bool CanAdjustVolume { get; set; } = true;
    public string VolumeHint => IsDefault ? "Windows master volume (all apps on this endpoint)." : "WaveSync output gain.";
    public bool IsPhysical => !IsVirtualCable;
    private bool _controlsExpanded;
    public bool ControlsExpanded
    {
        get => _controlsExpanded;
        set
        {
            if (_controlsExpanded == value) return;
            _controlsExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ControlsExpanded)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowMixerControls)));
        }
    }
    public bool ShowMixerControls => IsPhysical && (IsSelected || ControlsExpanded);
    private string? _alias;
    public string? Alias
    {
        get => _alias;
        set
        {
            if (_alias == value) return;
            _alias = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
        }
    }
    public string DisplayName => string.IsNullOrEmpty(Alias) ? Name : Alias;
    private string _playbackLabel = "";
    public string PlaybackLabel
    {
        get => _playbackLabel;
        set
        {
            if (_playbackLabel == value) return;
            _playbackLabel = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PlaybackLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeForeground)));
        }
    }
    internal bool VisibleInMixer(bool includeInactive) => IsDefault || IsSelected || includeInactive;
    public int DisplayOrder => IsDefault ? 0 : IsSelected ? 1 : 2;
    public string VolumeDisplay => CanAdjustVolume ? $"{VolumePercent:0}%" : "—";
    public string SoundSummary
    {
        get
        {
            var active = new System.Collections.Generic.List<string>();
            if (EqEnabled) active.Add("EQ");
            if (HighPassHz > 0) active.Add(HighPassDisplay);
            if (DynamicsMode > 0) active.Add(DynamicsMode == 1 ? "Gentle" : "Night");
            if (Leveling) active.Add("Loudness");
            if (Protect) active.Add("Clip guard");
            return active.Count == 0 ? "Sound controls" : "Sound controls  ·  " + string.Join("  ·  ", active);
        }
    }
    private void NotifyEffect(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SoundSummary)));
    }

    public string DelayDisplay => IsDefault ? "—" : $"{DelayMs:0} ms";

    public string RoleLabel => IsVirtualCable ? (IsDefault ? "Virtual source · no speaker output" : "Virtual source · select in Windows") : IsDefault ? (!DirectRequestedSelection ? "Windows direct · excluded by profile" : CanAdjustVolume ? "Windows volume · use Speaker routing for delay and effects" : "Windows volume unavailable") : "Secondary output";

    public string BadgeText => IsVirtualCable ? "Source" : IsDefault ? "Default" : (IsSelected ? (PlaybackLabel == "Streaming" ? "Active" : "Selected") : "Off");

    public Brush BadgeBackground => IsDefault
        ? new SolidColorBrush(Color.FromArgb(40, 0x3E, 0x92, 0xE6))
        : new SolidColorBrush(Color.FromArgb(40, 0x78, 0x35, 0xF3));

    public Brush BadgeForeground => IsDefault
        ? new SolidColorBrush(Color.FromRgb(0x8D, 0xCB, 0xFF))
        : new SolidColorBrush(PlaybackLabel == "Streaming" ? Color.FromRgb(0x9A, 0xEB, 0xBE) : Color.FromRgb(0xC6, 0xB3, 0xFF));

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowMixerControls)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayOrder)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeText)));
            }
        }
    }

    public double VolumePercent
    {
        get => _volumePercent;
        set
        {
            if (Math.Abs(_volumePercent - value) > 0.01)
            {
                _volumePercent = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumePercent)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumeDisplay)));
            }
        }
    }

    public double DelayMs
    {
        get => _delayMs;
        set
        {
            if (Math.Abs(_delayMs - value) > 0.1)
            {
                _delayMs = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DelayMs)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DelayDisplay)));
            }
        }
    }

    internal ProfileDevice Snapshot() => new(Id, Name, IsSelected, VolumePercent, DelayMs, HighPassHz, Protect, BassDb, MidDb, TrebleDb, EqEnabled, DynamicsMode, Leveling);

    internal void RestoreEnhancements(ProfileDevice? saved)
    {
        HighPassHz = saved?.HighPassHz ?? 0;
        Protect = saved?.Protect ?? false;
        BassDb = saved?.BassDb ?? 0;
        MidDb = saved?.MidDb ?? 0;
        TrebleDb = saved?.TrebleDb ?? 0;
        EqEnabled = saved?.EqEnabled ?? false;
        DynamicsMode = saved?.DynamicsMode ?? 0;
        Leveling = saved?.Leveling ?? false;
    }

    private string _queueHealth = "";
    public string QueueHealth
    {
        get=>_queueHealth;
        set { if(_queueHealth==value)return; _queueHealth=value; PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(QueueHealth))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
