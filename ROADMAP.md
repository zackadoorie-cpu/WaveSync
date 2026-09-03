# WaveSync — Project Roadmap 🗺️

**Author**: Indal Singh  
**Tagline**: *One Sound. Every Speaker.*

---

## 🟢 V1 — Basic Multi-Output (COMPLETED ✅)
- [x] Monorepo project structure
- [x] WASAPI Core Audio device enumeration
- [x] WASAPI loopback capture (zero-driver architecture)
- [x] Lock-free SPSC (Single-Producer Single-Consumer) ring buffer per device
- [x] Multi-device output renderers (supports 2+ devices simultaneously)
- [x] Anti-feedback loop protection for default Windows playback endpoint
- [x] Clean start/stop engine lifecycle
- [x] C ABI export & C# P/Invoke interop layer
- [x] Standalone Desktop GUI (WPF .NET 9 with zero external runtime dependencies)

> **V1 Status**: Verified with 3 simultaneous physical audio endpoints (Realtek Speakers + Noise Aura Buds + Realme Buds T310) streaming over 1.1 million audio frames with zero stutter.

---

## 🟢 V2 — Device Management & Hot-Plugging (COMPLETED ✅)
- [x] Dynamic multi-device selection (checkbox cards in GUI)
- [x] Hardware hot-plug detection via COM `IMMNotificationClient`
- [x] Automatic device disconnect handling (stream pauses for disconnected device without engine crash)
- [x] Automatic reconnect handling (re-activates and resumes playback when earbuds reconnect)
- [x] Default endpoint change handling (dynamically updates loopback capture without feedback)
- [x] Per-device volume control sliders (0% to 100%)
- [x] Real-time hardware status notification banner

---

## 🟢 V3 — Manual Synchronization (COMPLETED ✅)
- [x] Per-device synchronization delay buffer (0–500ms)
- [x] Live millisecond delay adjustment slider in GUI without restarting engine
- [x] Lock-free buffer cushion calculation with live advance/pause for instant sync calibration
- [x] Persistent delay settings per device across reconnects

---

## 🟡 V4 — Automatic Synchronization (NEXT UP 🎯)
- [ ] Audio test signal generation (acoustic chirp/click)
- [ ] PC microphone capture and cross-correlation delay estimation
- [ ] 1-click automatic latency calibration

---

## ⚪ V5 — Clock Drift Compensation (PLANNED)
- [ ] Continuous buffer fill-level monitoring
- [ ] Micro-resampling / dynamic sample rate interpolation for long sessions
- [ ] Inaudible drift correction for prolonged multi-hour streaming

---

## 🟢 V6 — Advanced UX & Tray Mode (ESSENTIALS COMPLETED ✅)
- [x] Windows 11 Fluent dark-mode UI with immersive dark title bar
- [x] Native Windows System Tray integration (taskbar notification area)
- [x] Minimize to System Tray on close (`[X]`) for uninterrupted background playback
- [x] Left-click tray icon toggle; Right-click tray context menu (`Open`, `Start/Stop`, `About`, `Exit`)
- [x] Real-time audio diagnostics & telemetry footer (frames captured, sample rate, active outputs)
- [ ] Speaker profiles (save/load device pairings)
- [ ] Global keyboard hotkeys for quick mute/sync toggle

---

## 🟢 V7 — Production Hardening & Packaging (ESSENTIALS COMPLETED ✅)
- [x] Official Windows Setup Installer (`WaveSync-Setup-v1.0.0.exe`) via Inno Setup
- [x] Clean Uninstaller registered in Windows Settings > Apps & Start Menu
- [x] Standalone portable executable (`dist\WaveSync.exe`)
- [x] Bluetooth reconnect robustness & anti-feedback safeguard
- [ ] 8+ hour continuous stability stress testing
- [ ] Automated crash reporting
