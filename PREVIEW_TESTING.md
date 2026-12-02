# WaveSync Enhanced 1.2.0-preview.1 — hardware test

Based on WaveSync by Indal Singh; MIT license included. This is an unsigned development preview, not a stable release or installer.

1. Exit the original WaveSync from its tray menu. Do not run both engines simultaneously.
2. Extract the entire downloaded artifact ZIP to a separate folder. Run WaveSyncEnhanced.exe from there; keep the accompanying files.
3. Disable Realtek Stereo Mix listening if still enabled. Confirm the Windows default playback device. Its direct playback is always active and controlled by Windows; profiles control secondary outputs only.
4. Select secondary USB/Bluetooth/HDMI endpoints, set safe volumes and delays, start playback. Confirm sound and check for echo.
5. Save Dialogue profile with the actual working settings (e.g. Lenovo 60%, Logitech 30% if both are secondary); if one is default use Windows volume instead.
6. Stop, adjust selections, save Music, load Dialogue, confirm displayed settings, restart. Test missing devices, reconnect, app restart, default device changes and repeated stop/start.
7. Report unexpected output, crashes, or audible lag; do not increase volume just to test.
8. To roll back, exit preview and launch the original WaveSync. Preview profiles live under %LOCALAPPDATA%\WaveSyncEnhanced\profiles.json. No installer or automatic startup changes.

CI verifies compilation and deterministic persistence/native ring buffer tests, not physical audio quality.
