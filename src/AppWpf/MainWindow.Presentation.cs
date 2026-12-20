using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using System.Windows.Controls;
using MessageBox=System.Windows.MessageBox;
using TextBox=System.Windows.Controls.TextBox;
using Button=System.Windows.Controls.Button;

namespace WaveSync.Wpf;

public partial class MainWindow
{
    private ICollectionView _mixerView = null!;
    private bool _viewRefreshPending;
    private string _sessionHealth = "";
    private readonly SpeakerAliases _aliases = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WaveSyncEnhanced","speaker-names.json"));
    private Dictionary<string,string> _speakerNames = new(StringComparer.OrdinalIgnoreCase);

    private void InitializeMixer()
    {
        DevicesList.ItemsSource = Devices;
        _mixerView = CollectionViewSource.GetDefaultView(Devices);
        _mixerView.Filter = value => value is DeviceItem d && d.VisibleInMixer(ShowInactiveBox.IsChecked == true);
        _mixerView.SortDescriptions.Add(new SortDescription(nameof(DeviceItem.DisplayOrder), ListSortDirection.Ascending));
        _mixerView.SortDescriptions.Add(new SortDescription(nameof(DeviceItem.DisplayName), ListSortDirection.Ascending));
        try { _speakerNames = _aliases.Load(); }
        catch (Exception ex) { StatusText.Text = $"Custom speaker names unavailable: {ex.Message}"; }
        ShowMixer();
    }

    private void RefreshMixer()
    {
        if (_isExiting) return;
        _mixerView.Refresh();
        int inactive = Devices.Count(d => !d.IsDefault && !d.IsSelected);
        ShowInactiveBox.Content = $"Show inactive ({inactive})";
        EmptySpeakersText.Visibility = _mixerView.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void QueueMixerRefresh()
    {
        if (_viewRefreshPending || _loadingDevices || _isExiting) return;
        _viewRefreshPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => {
            _viewRefreshPending = false;
            RefreshMixer();
        }));
    }

    private void OnShowInactive(object sender, RoutedEventArgs e) => RefreshMixer();
    private void ShowMixer()
    {
        MixerScroll.Visibility = Visibility.Visible;
        SettingsPanel.Visibility = Visibility.Collapsed;
        MixerBtn.IsEnabled = false;
        SettingsBtn.IsEnabled = true;
    }
    private void OnShowMixer(object sender, RoutedEventArgs e) => ShowMixer();
    private void OnShowSettings(object sender, RoutedEventArgs e)
    {
        MixerScroll.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Visible;
        SettingsBtn.IsEnabled = false;
        MixerBtn.IsEnabled = true;
        SettingsPanel.ScrollToTop();
        RefreshHealthText();
    }

    private void OnRenameSpeaker(object sender, RoutedEventArgs e)
    {
        if (!CanSwitchProfile || sender is not FrameworkElement { DataContext: DeviceItem device } || !device.IsPhysical) return;
        _profileSwitchOpen = true;
        try
        {
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = device.Name, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) });
            var input = new TextBox { MaxLength = 80, Text = device.Alias ?? "", Margin = new Thickness(0,0,0,12), MinHeight = 28 };
            panel.Children.Add(input);
            panel.Children.Add(new TextBlock { Text = "Leave blank to restore the Windows name.", Margin = new Thickness(0,0,0,12) });
            var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
            var save = new Button { Content = "Save", IsDefault = true, Padding = new Thickness(15,6,15,6) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(8,0,0,0), Padding = new Thickness(15,6,15,6) };
            buttons.Children.Add(save); buttons.Children.Add(cancel); panel.Children.Add(buttons);
            var dialog = new Window { Owner = this, Title = "Speaker name", Width = 400, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                Background = Background, Foreground = Foreground, Content = panel, ShowInTaskbar = false };
            save.Click += (_,_) => dialog.DialogResult = true;
            dialog.Loaded += (_,_) => { input.Focus(); input.SelectAll(); };
            if (dialog.ShowDialog() != true) return;
            var alias = input.Text.Trim();
            _aliases.Save(device.Id,alias.Length == 0 ? null : alias);
            _speakerNames = _aliases.Load();
            foreach (var current in Devices) current.Alias = _speakerNames.GetValueOrDefault(current.Id);
            RefreshMixer();
            StatusText.Text = "Speaker name saved.";
        }
        catch (Exception ex) { MessageBox.Show(this,ex.Message,"Speaker name",MessageBoxButton.OK,MessageBoxImage.Warning); }
        finally { _profileSwitchOpen = false; }
    }

    internal (string Id, string Label, bool Direct, int Volume)[] GetTrayVolumes() =>
        Devices.Where(d => d.IsPhysical && d.CanAdjustVolume && (d.IsSelected || d.IsDefault))
               .Select(d => (d.Id, d.DisplayName, d.IsDefault, (int)Math.Round(d.VolumePercent))).ToArray();

    internal void AdjustTrayVolume(string id, bool wasDirect, int step)
    {
        if (!CanSwitchProfile || !LoadDevices()) return;
        var item = Devices.FirstOrDefault(d => d.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
        if (item == null || !item.IsPhysical || !item.CanAdjustVolume || item.IsDefault != wasDirect ||
            (!item.IsSelected && !item.IsDefault))
        {
            _trayManager.NotifyProfileLoaded("Speaker configuration changed. Open the volume menu again.");
            return;
        }
        try
        {
            double volume = Math.Clamp(item.VolumePercent + step, 0,100);
            if (item.IsDefault)
            {
                _syncingVolume = true;
                item.VolumePercent = WindowsEndpointVolume.Write(item.Id,volume);
            }
            else item.VolumePercent = volume;
            StatusText.Text = $"{item.DisplayName} · {item.VolumeDisplay}";
        }
        catch (Exception ex) { _trayManager.NotifyProfileLoaded($"Volume unavailable: {ex.Message}"); }
        finally { _syncingVolume = false; }
    }

    private void RefreshHealthText()
    {
        if (SettingsPanel.Visibility != Visibility.Visible) return;
        var lines = Devices.Where(d => d.IsSecondary && d.IsSelected)
            .Select(d => $"{d.DisplayName} — {(string.IsNullOrEmpty(d.QueueHealth) ? "Waiting for playback" : d.QueueHealth)}");
        HealthText.Text = TelemetryText.Text + "\n" + _sessionHealth + "\n\n" + string.Join("\n\n", lines);
    }

    private void OnCopyDiagnostics(object sender, RoutedEventArgs e)
    {
        try
        {
            // Only display names and metrics. No endpoint IDs, machine
            // identifiers, profile file contents, or local paths.
            RefreshHealthText();
            System.Windows.Clipboard.SetText($"WaveSync Enhanced {ReleaseUpdater.CurrentVersion}\n{RoutingText.Text}\n{HealthText.Text}");
            StatusText.Text = "Playback report copied.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not copy report: {ex.Message}"; }
    }
}
