using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Forms;
using Application = System.Windows.Application;

namespace WaveSync.Wpf;

public class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly MainWindow _mainWindow;
    private readonly ToolStripMenuItem _toggleSyncItem;
    private readonly ToolStripMenuItem _profilesItem;
    private readonly ToolStripMenuItem _volumeItem;
    private readonly ContextMenuStrip _contextMenu;
    private bool _firstMinimizeShown = false;

    public TrayIconManager(MainWindow mainWindow)
    {
        _mainWindow = mainWindow;

        _notifyIcon = new NotifyIcon
        {
            Text = "WaveSync Enhanced — Preview",
            Visible = true
        };

        // Load application icon
        try
        {
            string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");
            if (File.Exists(icoPath))
            {
                _notifyIcon.Icon = new Icon(icoPath);
            }
            else
            {
                string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "WaveSyncEnhanced.exe");
                if (File.Exists(exePath))
                {
                    _notifyIcon.Icon = Icon.ExtractAssociatedIcon(exePath) ?? SystemIcons.Application;
                }
                else
                {
                    _notifyIcon.Icon = SystemIcons.Application;
                }
            }
        }
        catch
        {
            _notifyIcon.Icon = SystemIcons.Application;
        }

        // Context Menu
        var contextMenu = _contextMenu = new ContextMenuStrip();

        var openItem = new ToolStripMenuItem("Open WaveSync")
        {
            Font = new System.Drawing.Font(contextMenu.Font, System.Drawing.FontStyle.Bold)
        };
        openItem.Click += (s, e) => ShowWindow();

        _toggleSyncItem = new ToolStripMenuItem("Start multi-output");
        _toggleSyncItem.Click += (s, e) => _mainWindow.ToggleSync();

        _profilesItem = new ToolStripMenuItem("Saved profiles");
        _profilesItem.DropDownOpening += (_,_) => RefreshProfileMenu();
        _volumeItem = new ToolStripMenuItem("Speaker volume");
        _volumeItem.DropDownOpening += (_,_) => RefreshVolumeMenu();
        contextMenu.Opening += (_,_) =>
        {
            _profilesItem.Enabled = _mainWindow.CanSwitchProfile;
            _volumeItem.Enabled = _mainWindow.CanSwitchProfile;
            if (_profilesItem.Enabled) RefreshProfileMenu();
        };

        var aboutItem = new ToolStripMenuItem("About");
        aboutItem.Click += (s, e) =>
        {
            System.Windows.Forms.MessageBox.Show(
                "WaveSync Enhanced — Preview\n\n" +
                "Indal Singh\n" +
                "Real-time multi-speaker sync for Windows.\n\n" +
                "Version " + (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "preview"),
                "About WaveSync",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
        };

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (s, e) =>
        {
            _mainWindow.ExitApplication();
        };

        contextMenu.Items.Add(openItem);
        contextMenu.Items.Add(_toggleSyncItem);
        contextMenu.Items.Add(_profilesItem);
        contextMenu.Items.Add(_volumeItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(aboutItem);
        contextMenu.Items.Add(exitItem);

        _notifyIcon.ContextMenuStrip = contextMenu;

        // Left-click / double-click toggles the window
        _notifyIcon.MouseClick += (s, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleWindow();
            }
        };
    }

    private void RefreshVolumeMenu()
    {
        while (_volumeItem.DropDownItems.Count > 0)
        {
            var item = _volumeItem.DropDownItems[0];
            _volumeItem.DropDownItems.RemoveAt(0);
            item.Dispose();
        }
        foreach (var speaker in _mainWindow.GetTrayVolumes())
        {
            var item = new ToolStripMenuItem($"{TrayProfiles.MenuLabel(speaker.Label)} · {speaker.Volume}%");
            foreach (int delta in new[] {-10,-5,5,10})
            {
                var adjust = new ToolStripMenuItem($"{delta:+0;-0}%");
                adjust.Click += (_,_) => _mainWindow.AdjustTrayVolume(speaker.Id,speaker.Direct,delta);
                item.DropDownItems.Add(adjust);
            }
            _volumeItem.DropDownItems.Add(item);
        }
        if (_volumeItem.DropDownItems.Count == 0) _volumeItem.DropDownItems.Add(new ToolStripMenuItem("No selected speakers") { Enabled = false });
    }

    private void RefreshProfileMenu()
    {
        while (_profilesItem.DropDownItems.Count > 0)
        {
            var item = _profilesItem.DropDownItems[0];
            _profilesItem.DropDownItems.RemoveAt(0);
            item.Dispose();
        }
        try
        {
            var names = _mainWindow.GetTrayProfileNames();
            if (names.Length == 0) _profilesItem.DropDownItems.Add(new ToolStripMenuItem("No saved profiles") { Enabled=false });
            foreach (var name in names)
            {
                var item = new ToolStripMenuItem(TrayProfiles.MenuLabel(name));
                item.Click += (_,_) => _mainWindow.LoadTrayProfile(name);
                _profilesItem.DropDownItems.Add(item);
            }
        }
        catch
        {
            _profilesItem.DropDownItems.Add(new ToolStripMenuItem("Profiles unavailable — open WaveSync") { Enabled=false });
        }
    }

    internal void NotifyProfileLoaded(string notice)
    {
        _notifyIcon.ShowBalloonTip(3000,"WaveSync · profile",notice,ToolTipIcon.Info);
    }

    public void UpdateSyncState(bool isRunning)
    {
        if (_toggleSyncItem != null)
        {
            _toggleSyncItem.Text = isRunning ? "Stop multi-output" : "Start multi-output";
        }
        _notifyIcon.Text = isRunning
            ? "WaveSync Enhanced — Streaming"
            : "WaveSync Enhanced — Preview";
    }

    public void NotifyMinimizedToTray()
    {
        if (!_firstMinimizeShown)
        {
            _firstMinimizeShown = true;
            _notifyIcon.ShowBalloonTip(
                2000,
                "WaveSync",
                "Running in the background. Click the tray icon to open.",
                ToolTipIcon.Info
            );
        }
    }

    public void ShowWindow()
    {
        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public void ToggleWindow()
    {
        if (_mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized)
        {
            _mainWindow.Hide();
        }
        else
        {
            ShowWindow();
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
    }
}
