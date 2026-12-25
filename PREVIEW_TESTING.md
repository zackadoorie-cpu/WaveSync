# WaveSync Enhanced 1.2.0-preview.30 — hardware test

Based on WaveSync by Indal Singh; MIT license included. This is an unsigned development preview, not a stable release or installer.

1. Exit the original WaveSync from its tray menu. Do not run both engines simultaneously.
2. Extract the entire downloaded artifact ZIP to a separate folder. Run WaveSyncEnhanced.exe from there; keep the accompanying files.
3. Disable Realtek Stereo Mix listening if still enabled. Confirm the Windows default playback device. Its direct playback is always active. Its volume slider adjusts the Windows endpoint master volume; profiles do not restore that system setting, and delay is unavailable for direct playback.
4. Select secondary USB/Bluetooth/HDMI endpoints, set safe volumes and delays, start playback. Confirm sound and check for echo.
5. Save Dialogue profile with the actual working settings (e.g. Lenovo 60%, Logitech 30% if both are secondary); if one is default use Windows volume instead.
6. Stop, adjust selections, save Music, load Dialogue, confirm displayed settings, restart. Test missing devices, reconnect, app restart, default device changes and repeated stop/start.
7. Report unexpected output, crashes, or audible lag; do not increase volume just to test.
8. To roll back, exit preview and launch the original WaveSync. Preview profiles live under %LOCALAPPDATA%\WaveSyncEnhanced\profiles.json. No installer or automatic startup changes.

CI verifies compilation and deterministic persistence/native ring buffer tests, not physical audio quality.

## Preview 30 — Windows integration and final regression

- Keep Preview 29 for rollback. The audio engine, profile format, update logic and startup authorization are unchanged.
- In Settings & diagnostics, open the app/profile folders and Windows sound/startup settings. Create a Start menu shortcut only after extracting to a permanent folder. Search Start for WaveSync Enhanced; launching again should reopen the existing instance without starting another engine. Create/update the shortcut again after moving/updating the portable version. Remove shortcut deletes only that link, not the app.
- Close to tray, reopen by clicking the tray icon or Start shortcut, and test while maximized and with a modal dialog open. Verify Windows sign-out/restart is not blocked. Test the startup profile and tray behavior after sign-in. Exit the old build before first launching this one.
- On Windows 10 and 11 hardware: sleep/resume with USB and Bluetooth playback, switch the Windows default, disconnect/reconnect, and repeat start/stop. Check for clean playback or an explicit disconnected status; restart playback manually if Windows invalidates the output. Check 100%, 125%, and 150% display scaling. CI does not emulate these physical/OS interactions.
- Windows CI verifies actual temporary shell links and session-local instance signaling, including a second process. It never writes real Start menu or startup entries. Stress tests repeat mixer edits, profile rewrites, queue checks and native audio processing.

## Preview 29 — interface and playback health

- Mixer shows selected speakers first. Use Show inactive to enable a new speaker or configure an unused one. Rename sets a local display name; Windows IDs, routing and profile fingerprints stay unchanged.
- Check Settings & diagnostics for startup, routing, AutoSync, Undo AutoSync, queue stabilization and both update paths. Copy report while playing, after a pause and after Bluetooth reconnection.
- Verify the tray volume submenu changes the indicated speaker, including Windows master volume for the default endpoint. Test at modest volume. If the default changes while the menu is open, the change is refused.
- Buffer diagnostics count starvation episodes rather than every silent render callback while buffering. Paused sources can still produce one episode. This does not measure audible glitches. Play, pause, resume, change delays and reconnect a Bluetooth speaker to verify stability.
- Replacing a profile warns when previously stored devices are disconnected. Reconnect them first to preserve those settings. Speaker names and profiles remain on disk if rolling back.
- Preview 29 retains Preview 28 update behavior and ABI. Physical Windows endpoint tests are required before calling this a stable release.

## Preview 28 — mixer and stability checks

- Keep Preview 27 available for rollback. Both versions share saved profiles. Save experiments under a new name.
- Load a profile that excludes the Windows default. Choose **Include default for this session** to keep Windows playback and enable Start with your other speakers. Reload the profile to revert. This does not change Windows defaults or automatically save the profile.
- Resize to the minimum window size. Expand Sound controls, change volume, delay, EQ, loudness, dynamics and clip guard. Refresh and reload a saved profile. Verify the Windows default has only master volume and a virtual source has no gain control.
- At low volume, play through USB, monitor and Bluetooth. Change delay back to zero during quiet passages, toggle speakers and reconnect Bluetooth. Check for repeated audio, dropouts or a mismatch between selected and active outputs.
- Test the optional queue stabilization with a fresh start on a supporting endpoint. Check for baseline learning or an unavailable message. Stop and verify that the option resets.
- Check updates and offline ZIP staging retain Preview 27 behavior. A feature build can be newer than the latest published release.

## Preview 2 checks
- Adjust Lenovo as Windows default while idle and streaming; Windows volume should follow. Change Windows volume externally then Refresh devices to read it. Mute is not changed. Delay remains unavailable for direct playback; use another default if Lenovo needs managed delay.
- Check updates queries the official fork releases. Only a newer supported version with a ZIP and SHA-256 asset is offered. Explicit approval downloads and verifies it, extracts into a new local version folder, and optionally stops streaming and launches it. No silent overwrite; old version remains usable. Profiles remain shared locally. Checksum protects integrity, not publisher authenticity; builds are unsigned.

## Preview 3 checks
Start with all filters off and verify original playback. Set Logitech bass cut to 100 or 150 Hz, monitor to 150–200 Hz if desired, at a modest volume. Compare by returning to 0. Clip guard optional, not hardware protection. Save/reload profiles; reconnect and test playback. Default endpoint remains unfiltered. Report clicks, dropouts, missing outputs or unexpected changes.

## Preview 4
Expand Tone EQ on a secondary output. Enable and adjust bass, mid and treble (-6 to +6 dB). Disable EQ for exact EQ bypass; bass cut and clip guard are separate. Boosts reserve automatic headroom and may sound quieter. Save/load, reconnect, compare flat and bypass. Changes may cause a short transient; report clicks or dropouts. Default endpoint is not processed.

## Preview 5 — Smart Dynamics
On a secondary speaker, choose Off, Gentle or Night. Compare on dialogue and music with constant volume. Compression attenuates louder peaks; does not amplify quiet parts, normalize across tracks or remove room echo. If desired adjust listening volume cautiously. Clip Guard is independent and unchanged. Save/reload profiles and verify reconnects. Default endpoint still bypasses processing. Report pumping, clicks or dropouts. No physical hardware test in CI.

## Preview 6 — Smart loudness
Enable Smart loudness on a secondary speaker and compare several quiet and loud tracks at unchanged volume. Slow RMS leveling attenuates sustained loud audio toward -18 dBFS RMS with a maximum 12 dB reduction; never boosts or promises true LUFS normalization. Independent of dynamics/clip guard, default off, profiles retain setting. Test bypass, reconnect and switching tracks. No physical hardware test in CI.

## Preview 7 — optional managed source
Driverless mode remains. Stop WaveSync, separately obtain VB-CABLE from https://vb-audio.com/Cable/ (donationware; not bundled), install per vendor instructions, set CABLE Input (VB-Audio Virtual Cable) as Windows default output. Disable Listen to this device on CABLE Output and other monitoring. Refresh WaveSync; source row is not a speaker. Select Lenovo and other physical speakers, start with low volume, confirm managed routing, then try per-device DSP and delay. Apps pinned to another output may bypass WaveSync; set them to default. Switching/disconnecting the source stops managed playback; select source again and restart. To revert, stop and restore Lenovo as Windows output. Driver compatibility, Bluetooth transitions, sound quality and real loopback behavior require hardware verification. No signed virtual driver is bundled or auto-installed.

## Preview 8 — guided routing setup
Open Speaker routing setup. If streaming, confirm stop. Wizard reports the active Windows default and standard VB-CABLE detection; opens vendor, Windows Sound, and recording devices with separate explicit buttons. It refreshes when activated or requested. No automatic installation, system default change, or playback start. Test absent/disabled cable, cable installed but not default, managed default, return to Lenovo, cancel and reopen, profile persistence, and low-volume playback. Source detection by friendly name cannot identify renamed endpoints or guarantee monitoring is disabled.

## Preview 9
Click AutoSync mic check, stop playback if prompted, select a physical microphone and speak normally during the two-second check. Test silence, unplugged mic, microphone permission denied, and known working mic. Verify the microphone indicator goes off afterward. No delay changes or test tones yet; no audio data is saved. Real hardware validation still needed.

## Preview 10
Open AutoSync diagnostics, stop multi-output when prompted, select a physical output, lower device volume, pause other audio and confirm Play short test sound. Verify only the selected speaker chirps. Test USB, HDMI, Bluetooth, device removal, repeated tests, and reopening playback afterward. No microphone capture or latency recommendation during speaker test; no profile changes. Digital amplitude is not an acoustic SPL guarantee.

## Preview 11 — explicit default switch
The routing wizard offers an experimental Enable full speaker control button when exactly one standard VB-CABLE input is detected. Confirm all three playback role changes (including communications); split or changed defaults are refused. No microphone defaults, driver installation, volume changes, profile writes or playback start. Restore direct playback by explicitly selecting a physical endpoint. Prior device is suggested within the wizard session. Failed partial switches attempt verified rollback unless an unrelated change is observed; manual Windows Sound fallback remains. This uses undocumented IPolicyConfig, which may fail on some Windows builds; CI does not verify live Windows policy or Bluetooth. Lower physical volume before starting; existing master volume and WaveSync gain may compound. Test switching, reopening wizard, disconnected target, mixed roles, restore and original controls; do not enable monitoring.

## Preview 12 — routing recovery
Before a confirmed managed switch, persist the current physical default by endpoint ID in a separate local recovery file. A restart or reopened wizard suggests that endpoint only when still active. Disconnected/changed devices require explicit selection. No automatic restoration or default changes at startup. If saving fails, automatic switching is refused and manual Windows Sound remains available. While a routing or microphone modal is open, tray start/exit cannot interrupt it, and routing setup is blocked during an update. Refresh endpoints before starting ordinary playback. Test restart while managed, device unplug/replug, unavailable saved output, restore, tray actions during wizard, and update interaction. Existing profiles remain separate.

## Preview 13
Stop regular playback, choose a physical mic and physical speaker in AutoSync diagnostics, lower volume, disable monitoring, pause other audio and confirm Measure acoustic arrival. Expect one quiet chirp and a diagnostic result or explicit rejection. Repeat at the same listening position; compare USB and Bluetooth, silence, mute, clipping, unsupported formats and disconnection. Verify microphone releases after completion/failure. No profiles or delays changed. Software start-relative timing is not full pipeline latency; CI tests synthetic inputs only.

## Preview 14
Open AutoSync diagnostics, select mic and speaker, confirm Run 3 measurements. Check progress, stable results or rejection; cancel between trials and confirm microphone releases. Test remeasurement, mic change, silence, disconnected endpoints and unstable Bluetooth. Session comparison is diagnostic only and clears on mic selection change. No settings or profile changes. Synthetic aggregation tests do not verify physical latency.

## Preview 15
Select participating physical outputs in the main window, open AutoSync diagnostics and run three measurements for every participant using the same stationary mic. Calculate delay suggestions. Verify incomplete measurements, source changes, missing endpoints, direct speaker limitations and 500 ms bounds are rejected. Managed mode can preview all selected physical speakers; direct mode includes the default. No delays or profiles are modified. Actual full playback timing remains unverified.

## Preview 16
With VB-CABLE as Windows default and monitoring disabled, stop ordinary multi-output, pause all other audio, open diagnostics, choose physical mic and speaker, enable managed path and run three measurements. Compare isolated and managed baselines (changing mode clears results). Test disconnection/default change, silence, clipping, microphone release and normal playback restoration. No endpoint volume, profile, or delay changes. Direct mode does not offer managed path. Synthetic tests validate amplitude guard, not full hardware timing.

## Preview 17
With managed routing, measure all selected speakers using repeated managed path, calculate preview, choose Review and try managed delays. Verify decline changes nothing. Confirm and check main slider values, start manually, listen, stop and choose Undo AutoSync. Test source/selection change and later manual delay edit; undo should refuse rather than overwrite. Test another confirmed trial replaces the previous undo record. Saved profiles unchanged unless explicitly saved. Undo is session-only. Hardware timing remains experimental.

## Preview 18 — exact speaker profiles
Save the currently visible physical endpoints and every WaveSync gain/delay/filter/EQ/dynamics/leveling setting. Virtual sources and disconnected session-only endpoints are excluded from new snapshots; existing saved profiles remain readable. Loading while running asks to stop, never auto-starts. Unknown/new devices remain off after profile load. Direct Windows playback remains physically on even when excluded by the saved profile; the app retains the intended selection, warns, and offers routing setup instead of changing system defaults automatically. Switching to managed routing restores the intended selection without reloading. Direct system master volume is not restored by profiles; managed gain and delay are preserved when a device becomes direct temporarily. Test Logitech-only, Lenovo-only, both, all enhancements off, profile switch, refresh/reconnect, missing devices and managed/direct transitions. No system routing changes without explicit consent.

## Preview 19 — tray profiles
Right-click WaveSync tray icon, Saved profiles. Names are refreshed from the validated store, sorted and displayed literally. Selecting a profile uses the same exact restoration code as the main window; while streaming, explicit confirmation stops and loads, then attempts normal start only if routing and selected devices are available. Existing managed-source confirmation remains. Idle profile loads never auto-start. Missing devices or routing conflict leave playback stopped; no automatic default change. Test hidden window, declined switch, disconnected speakers, direct conflict, corrupt/deleted profiles, and tray actions while diagnostics open. No profile writes. Tray exit no longer hides icon when exit is refused.

## Preview 20 — EQ persistence hotfix
Tone EQ enable and all three bands use two-way immediate model bindings. High-pass and clip guard also use model change notifications for live updates, rather than focus-dependent value handlers. Device reconstruction initializes saved settings before attaching listeners, then snapshots that same model for profiles. Windows CI adds an STA WPF regression test instantiating the shipped control bindings, changing values without focus, saving/reloading and verifying re-enable retains bands. No profile schema change. If older saves already contain zero bands, re-enter the preferred values once and Save/Replace the profile. Test moving each slider by track click, drag and keyboard, save/load, refresh, tray switch and active playback. Physical sound remains hardware-dependent.

## Preview 21 — output queue diagnostics
During ordinary playback, each selected managed renderer shows approximate software queued milliseconds, underruns, overruns and a smoothed 30-second queue trend. Samples are read under engine lifecycle lock using existing atomic counters; no audio sample processing or correction is added. A renderer replacement, delay edit, buffer fault or sampling gap restarts observation. Direct Windows playback cannot report a WaveSync queue. Test long playback with wired and Bluetooth, changing delay, stopping, reconnecting and switching profiles. A trend is not hardware clock drift or acoustic latency; silence, capture scheduling and buffer behavior affect it. No profile changes or automatic timing adjustment.

## Preview 22 — Windows startup
Startup settings lets the current user explicitly register/remove one HKCU Run entry and choose normal window or tray-only launch. Disabled by default; no automatic playback, mic use, profile load or routing changes. Windows Startup Apps approval is separate and not overridden. The app uses a per-session mutex to avoid duplicate instances among versions with this feature. Updates launched through this version use a bounded handoff wait and retarget only the existing recognized startup entry for the running executable, preserving minimized preference. If migration fails, reapply Startup settings in the new version. Test enabling/disabling, paths with spaces, sign out/in, visible/tray-only launch, tray exit, duplicate launch, side-by-side updates, and Windows Startup Apps disable. CI tests command formatting and builds, not actual sign-in or registry changes.

## Preview 23 — startup profiles
Optional named saved profile loads only on a registered Windows startup invocation, not manual launches or update handoff. Auto-play is separate explicit authorization, direct mode only, with same default, exact profile fingerprint and all selected active endpoints. No automatic route or system volume change; managed routing always loads idle and requires manual confirmation. No retry loop if devices are not ready. Changed/deleted profile or missing speaker blocks unattended playback; tray notification explains. Changing settings clears old autoplay authorization before updating registration and persisting new preference; partial save failure is reported. Test sign-in with visible/tray-only, load only, direct autoplay, missing Bluetooth, changed profile/default, managed mode and disabling startup. CI verifies preference and policy, not actual Windows sign-in/audio.

## Preview 24 — experimental queue stabilization
Optional session-only checkbox, off by default and reset at stop. Requests shared WASAPI RATEADJUST at stream creation; if rejected, retries original initialization. The non-real-time UI telemetry loop learns a nominal 10-second queue baseline then issues bounded +/-250 ppm proportional corrections with 25 ppm steps and 5 ms deadband every approximately five seconds. Faults, delay changes, gaps or generation changes reset observation. Unsupported endpoints stay nominal; failure to restore an applied correction stops playback. No profile or startup autoplay integration, no microphone, no Windows defaults or master volume changes. Direct Windows endpoint untouched. Test wired/Bluetooth sustained playback, stop/restart, delay change, hotplug and unsupported format fallback; compare with checkbox off. Queue stabilization is not acoustic sync or proof of hardware clock accuracy. CI tests synthetic controller behavior, not physical output.

## Preview 25 — updater recovery hotfix
Release metadata and checksum fetches have bounded 12-second attempts, up to three attempts for transient errors only, short backoff, and bounded response sizes. Package transfer has a five-minute deadline covering headers and body. Forbidden/rate-limited responses and invalid checksums are not retried. Errors present a readable summary and explicit browser fallback to the official releases page; current version and executable path tooltip help detect old shortcuts. Existing SHA-256, side-by-side install and profile safeguards remain. Test offline, transient disconnect, forbidden/rate limit, old shortcut, manual download, update and startup retarget. No attempt to bypass proxy/firewall or change OS settings. CI mocks network responses; actual network reachability remains dependent on PC/network.

## Preview 26 — offline update recovery
Install ZIP accepts a newer official package with a separately trusted SHA-256 checksum, stages and verifies without any network, and uses the existing update launch and startup handoff. Normal update discovery attempts the standard OS route first then IPv4-only transport on transient failures. System proxy and HTTPS certificate validation are retained; no OS settings changed. An inaccessible GitHub host can still prevent online updates; offline installation works independently. Test checksum mismatch, downgrade rejection, offline installation, retained profiles and startup migration. Synthetic tests cover fallback and local package staging.

## Preview 27 — restore original online updater transport
Restores the standard HttpClient, original ten-minute timeout, original release metadata request, and original complete online download implementation from Preview 24. Removes experimental IPv4 callback and short retry deadlines from Preview 25/26. Keeps version visibility, error reporting and verified offline ZIP installation. The original Preview 19/23/24 updater source had identical Git blob IDs. No OS network settings, proxies, DNS, TLS policy, profiles or audio engine changes. Restoring the transport does not repair an external connectivity failure; validate on the affected PC.
