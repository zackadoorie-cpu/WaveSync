# WaveSync — One Sound. Every Speaker. 🎵

[![Author](https://img.shields.io/badge/Author-Indal%20Singh-00E5FF?style=for-the-badge)](https://github.com/Indal-Singh)
[![License: MIT](https://img.shields.io/badge/License-MIT-7C4DFF?style=for-the-badge)](LICENSE)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-blue?style=for-the-badge)](https://microsoft.com/windows)
[![Release](https://img.shields.io/badge/Release-v1.1.0-success?style=for-the-badge)](https://github.com/Indal-Singh/WaveSync/releases)
[![Audio](https://img.shields.io/badge/Engine-WASAPI%20C%2B%2B%20%7C%20WPF%20.NET%209-brightgreen?style=for-the-badge)](#architecture)

> **The missing macOS "Multi-Output Device" feature, natively built for Windows.**  
> Play the same audio simultaneously through **multiple Bluetooth earbuds, headphones, and laptop/desktop speakers** in real time with zero sound drift.

---

## What is WaveSync?

WaveSync is an open-source Windows application that brings
macOS-style Multi-Output Audio to Windows.

It allows users to play the same system audio simultaneously
through multiple audio devices, including Bluetooth speakers,
Bluetooth earbuds, headphones, USB audio devices and laptop
speakers.

WaveSync uses Windows Core Audio and WASAPI Loopback capture
without requiring virtual audio cables or kernel drivers.

### Use cases

- Play Spotify through multiple Bluetooth speakers
- Play YouTube through multiple Bluetooth earbuds
- Synchronize different Bluetooth audio devices
- Create a multi-speaker setup on Windows
- Use multiple audio outputs simultaneously

---

## 🌟 Highlights & Features

- 🎧 **Simultaneous Multi-Speaker Streaming**: Play audio across multiple Bluetooth devices (e.g. Noise Buds + Realme Buds + Laptop Speakers) at the same time.
- 🚀 **Zero-Driver Architecture**: Powered by native Windows Core Audio WASAPI Loopback capture — **no virtual audio cables or kernel drivers required**.
- 🪟 **Modern Windows 11 Dark UI**:
  - Immersive dark title bar matching Windows 11 Fluent design.
  - Per-device interactive volume sliders (0% to 100%).
  - ⏱ **Per-Device Millisecond Sync Delay (0–500 ms)**: Live sliders to eliminate Bluetooth latency differences between different earbud brands with zero echo!
  - Custom rounded checkboxes and dynamic device type icons (🎧 Earbuds, 🔊 Speakers, 🎙 Voice).
- 📌 **System Tray Integration**:
  - Lives quietly in the Windows Taskbar Notification Area (next to clock & volume).
  - Minimizing or clicking **`[X]` Close** keeps streaming in the background without audio interruption.
  - Left-click tray icon to toggle the window; Right-click for quick controls (`Open`, `Start/Stop`, `About`, `Exit`).
- ⚡ **Real-Time Hot-Plugging & Auto-Reconnect**:
  - Unplug or disconnect earbuds? Other speakers continue playing without a glitch.
  - Reconnect your earbuds? WaveSync detects them instantly and resumes playback seamlessly.
- 🛡️ **Anti-Feedback Safeguard**:
  - Prevents feedback loops by automatically streaming directly to secondary outputs while letting Windows route natively to the default endpoint.
- 📦 **Standard Windows Installer & Uninstaller**:
  - Full Windows setup wizard (`WaveSync-Setup-v1.1.0.exe`) that installs to Program Files, creates Desktop/Start Menu shortcuts, and registers in Windows Settings Apps with a clean uninstaller.

---

## 📥 Download & Installation (For End Users)

You do **not** need to install runtimes, dependencies, or open a terminal.

### 💿 Official Windows Installer
1. Download **[`WaveSync-Setup-v1.1.0.exe`](dist/installer/WaveSync-Setup-v1.1.0.exe)** directly from this repository or from [Releases](https://github.com/Indal-Singh/WaveSync/releases).
2. Double-click and follow the setup wizard — it creates **Start Menu** and **Desktop** shortcuts.
3. Launch **WaveSync** directly like any native Windows application!
4. **To Uninstall**: Go to **Windows Settings > Apps > Installed apps** or click **Uninstall WaveSync** in your Start Menu. Everything is removed cleanly with zero leftover files.

---

### How to Use
1. Open **WaveSync**.
2. Check the speakers/earbuds you want to play through simultaneously.
3. Click **`▶ Start Multi-Output`**.
4. Play your favorite music (Spotify, YouTube, VLC, Games) — audio streams across all devices in real time!
5. Close `[X]` anytime — WaveSync minimizes quietly to the **System Tray** and keeps playing uninterrupted in the background.

---

## 🏛️ Architecture

```
                      Windows System Audio (Spotify, YouTube, Games)
                                            │
                                            ▼
                           Default Playback Endpoint (0ms direct)
                                            │
                                            ▼
                           WASAPI Loopback Capture (C++)
                                            │
                         ┌──────────────────┴──────────────────┐
                         ▼                                     ▼
             SPSC Ring Buffer (Device 1)           SPSC Ring Buffer (Device 2)
                         │                                     │
                         ▼                                     ▼
                WASAPI Render Thread                  WASAPI Render Thread
                         │                                     │
                         ▼                                     ▼
            Headphones (Noise Buds)               Headphones (Realme Buds)
```

### Tech Stack
- **Audio Engine**: High-performance C++20 WASAPI Engine (`WaveSyncEngine.dll`) with lock-free Single-Producer Single-Consumer (SPSC) ring buffers and 50ms pre-roll jitter protection.
- **Frontend / GUI**: .NET 9.0 Windows Presentation Foundation (WPF) with Windows 11 DWM dark title bar and custom Fluent control styling.
- **COM Callbacks**: Implements `IMMNotificationClient` for real-time hardware device arrival/removal notifications.

---

## 🛠️ Building From Source (For Developers)

### Prerequisites
- Windows 10/11 (64-bit)
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download)
- CMake 3.25+ and C++ Compiler (MSVC or MinGW-w64 / GCC)

### 1-Click Build
Clone the repository and build the entire engine and GUI:
```powershell
git clone https://github.com/Indal-Singh/WaveSync.git
cd WaveSync
.\scripts\build.ps1
```

### Launch the GUI
```powershell
.\run.ps1
```

---

## 📁 Repository Structure

```
WaveSync/
├── dist/
│   ├── installer/
│   │   └── WaveSync-Setup-v1.1.0.exe # Official Windows Setup Installer
│   ├── WaveSyncEngine.dll            # Compiled WASAPI C++ audio engine
│   └── app.ico                       # High-res application icon
├── src/
│   ├── AudioEngine/          # C++ WASAPI Real-Time Audio Engine
│   │   ├── include/          # C API Exports (wavesync_engine.h)
│   │   └── src/
│   │       ├── core/         # Engine orchestrator & anti-feedback routing
│   │       ├── buffer/       # SPSC Lock-free Ring Buffer
│   │       ├── capture/      # WASAPI Loopback Capture
│   │       ├── output/       # WASAPI Output Device Renderers
│   │       └── devices/      # IMMNotificationClient Hot-plugging
│   ├── AppWpf/               # Native Windows Desktop Application (WPF)
│   │   ├── MainWindow.xaml   # Fluent Dark UI & custom controls
│   │   ├── TrayIconManager.cs# System Tray & background runner
│   │   └── app.ico           # Application branding
│   └── App/                  # Core MVVM & Interop Services
│       ├── Interop/          # P/Invoke declarations & dynamic DLL extractor
│       └── Services/         # Audio engine service wrapper
├── scripts/
│   ├── build.ps1             # Automated build pipeline
│   └── build_installer.ps1   # Inno Setup Windows installer generator
├── LICENSE                   # Open Source MIT License
└── README.md                 # Documentation
```

---

## 👤 Author

**Indal Singh**  
- GitHub: [@Indal-Singh](https://github.com/Indal-Singh)  
- Project Repository: [https://github.com/Indal-Singh/WaveSync](https://github.com/Indal-Singh/WaveSync)  
- Latest Releases: [https://github.com/Indal-Singh/WaveSync/releases](https://github.com/Indal-Singh/WaveSync/releases)

---

## 📄 License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for details.  
Open-source and free for everyone.
