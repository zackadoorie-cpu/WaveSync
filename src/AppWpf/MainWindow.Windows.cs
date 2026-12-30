using System;
using System.IO;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace WaveSync.Wpf;

public partial class MainWindow
{
    internal void ShowExistingWindow()
    {
        if (_isExiting) return;
        // Do not bring a disabled owner over its modal dialog.
        if (!IsEnabled)
        {
            foreach (Window window in OwnedWindows)
                if (window.IsVisible && window.IsEnabled) { window.Activate(); return; }
            return;
        }
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void MarkSessionEnding() => _isExiting = true;

    private void OnOpenAppFolder(object sender, RoutedEventArgs e) => OpenWindowsTarget(AppContext.BaseDirectory);
    private void OnOpenDataFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveSyncEnhanced");
            Directory.CreateDirectory(folder);
            OpenWindowsTarget(folder);
        }
        catch (Exception ex) { StatusText.Text = $"Could not open data folder: {ex.Message}"; }
    }
    private void OnWindowsSound(object sender, RoutedEventArgs e) => OpenWindowsTarget("ms-settings:sound");
    private void OnWindowsStartup(object sender, RoutedEventArgs e) => OpenWindowsTarget("ms-settings:startupapps");

    private void OpenWindowsTarget(string target)
    {
        if (_isExiting) return;
        try { WindowsShellIntegration.Open(target); }
        catch (Exception ex) { StatusText.Text = $"Could not open Windows location: {ex.Message}"; }
    }

    private void OnCreateStartShortcut(object sender, RoutedEventArgs e)
    {
        if (_isExiting) return;
        try
        {
            var executable = WindowsStartup.CurrentExe;
            if (MessageBox.Show(this, $"Create or update the WaveSync Enhanced Start menu shortcut to this version?\n\n{executable}",
                "Start menu shortcut", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            WindowsShellIntegration.CreateShortcut(WindowsShellIntegration.ShortcutPath, executable);
            StatusText.Text = "Start menu shortcut saved. Search Windows for WaveSync Enhanced.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not create shortcut: {ex.Message}"; }
    }

    private void OnRemoveStartShortcut(object sender, RoutedEventArgs e)
    {
        if (_isExiting) return;
        try
        {
            var path = WindowsShellIntegration.ShortcutPath;
            if (!File.Exists(path)) { StatusText.Text = "No WaveSync Enhanced Start menu shortcut."; return; }
            if (MessageBox.Show(this, "Remove the WaveSync Enhanced Start menu shortcut? The application and profiles will remain.",
                "Start menu shortcut", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            File.Delete(path);
            StatusText.Text = "Start menu shortcut removed.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not remove shortcut: {ex.Message}"; }
    }
}
