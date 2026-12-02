# AutoSync — calibration foundation (issue #4)

This change adds a standalone offline acoustic timing estimator, not microphone capture, audio playback, or automatic application of delays. No user-facing version bump until end-to-end integration exists.

## Algorithm
- 100 ms tapered chirp, 600–2600 Hz, analyzed at 8 kHz mono.
- Search bounded to 2 seconds using normalized, mean-removed correlation; polarity invariant.
- Reject silence, noise, clipped or non-finite input, and competing distinct arrival peaks.
- Require 3–7 confident measurements with no more than 12 ms spread; median arrival.
- Align to latest arrival, never negative delay, reject plans over the engine's 500 ms cap.
- In ordinary direct mode, the direct device cannot be delayed; reject if it would need more than 2 ms compensation.

## Next integration gate
Explicit opt-in microphone selection and permission; no capture or test sound at startup. Stop normal streaming, snapshot selected devices, profiles, volume and delay. Test one speaker at a time at a low fixed playback level; no automatic volume increase. Disable DSP and existing extra delays only for calibration; use playback and capture timestamps on a common monotonic time base (including device position and discontinuity checks), resample to 8 kHz. Reject unreliable timestamps, interruptions, unsupported formats, or an endpoint change. Keep audio samples in memory only and discard on completion/cancel. Never monitor the mic to a speaker. Offer measured delay preview and explicit apply while stopped; restore previous settings if cancelled or failed. Re-test actual USB, Bluetooth and HDMI, including reconnect and clock drift. Relative arrivals include acoustic travel time at the microphone position, not just device latency; no guarantee of zero echo at other positions.

## Test coverage
Known lags and polarity, noise, silence, clipping, ambiguity, weak reflection, repeatability, invalid bounds, direct-output limits and 500 ms delay cap. No hardware measurement claims from synthetic tests.

## Preview 9 — microphone readiness
Enumerate active recording endpoints without opening a stream. Explicitly select a physical microphone and start a two-second WASAPI shared capture (three-second collection deadline). Float32/PCM16 accepted; compute RMS, peak, clipped/invalid samples and packet timestamp/discontinuity counters only. No sample file, network, playback, or delay changes. Timestamp monotonicity is a preliminary diagnostic, not proof of common-clock accuracy. Separate acoustic probe rendering and timebase validation remain required. Virtual endpoints may have arbitrary names; select the physical mic manually.

## Preview 10 — isolated speaker test
Temporary WASAPI shared render stream to an explicitly selected physical endpoint, one chirp at a fixed maximum digital amplitude of 0.02 (about -34 dBFS peak), with silence before and after. No microphone capture, DSP, profile or endpoint volume changes. Stop regular WaveSync first; do not use virtual/monitoring endpoints. A successful stream is not proof of audible output or timing. Test playback and timestamped microphone recording together in a subsequent integration step; compare actual engine path latency rather than assuming standalone rendering matches it.

## Preview 13 — experimental acoustic arrival diagnostic
One explicit measurement opens a selected mic and isolated render endpoint on the same worker; uses a fixed low-level chirp and records first-channel microphone samples in memory. Packet positions and QPC timestamps are checked for continuity; clipping/invalid samples and unsupported formats fail closed. Align an 8 kHz analysis window relative to the midpoint of a bracket around render Start plus nominal lead silence, reject brackets over 10 ms, use bounded correlation. This marker is **software start-relative**, not a hardware presentation timestamp; unknown output startup, capture processing, room echoes and engine buffers remain sources of error. No delay recommendation or application; repeat independently before interpreting. No mic monitoring, recording persistence or network. Full engine-path measurement and repeated-trial validation remain required.

## Preview 14 — repeatability check
Three explicit independent native acoustic trials per selected speaker, 500 ms pause between trials. Require accepted detections, minimum correlation 0.60, margin 0.10, start bracket at most 10 ms, and spread at most 12 ms. Median and worst-case confidence shown. Cancel between native calls; current call bounded by native deadlines but cannot be interrupted by this UI. A failed or cancelled retest removes the old result for that speaker. In-memory session comparison clears on microphone selection change or explicit clear; no audio or diagnostic files saved. Stable estimates still measure temporary test streams, not full-engine latency. Keep room, mic placement, device mode and volume unchanged; repeat after changes. No automatic delay plan or application.

## Preview 15 — delay suggestion preview
Snapshot selected physical participants and Windows multimedia default on entering diagnostics. Require stable repeated measurements for every participant, then verify current default and selected endpoint IDs before computing a read-only preview. Delay each earlier arrival to the latest; reject offsets over 500 ms, invalid inputs and direct speakers needing more than 2 ms delay. Show absolute extra-delay estimates, not increments. This uses isolated test-stream arrival estimates, not full-engine calibration, and intentionally has no Apply button. Hardware, room, DSP and clock changes can invalidate comparisons even if device IDs match. Remeasure after changes. Synthetic planning tests only.

## Preview 16 — managed-path baseline measurement
Opt-in repeated measurement through the active standard VB-CABLE default, using the same LoopbackCapture and OutputDevice/RingBuffer as normal playback, with one explicitly selected output, DSP bypass, zero additional delay and fixed sample clamp at +/-0.02. Other system audio must be paused and monitoring disabled. The temporary path never changes Windows defaults, live engine state, endpoint volumes or profiles. Checks source identity, endpoint state, active output and captured frames, rejects buffer overruns and existing unreliable capture conditions. The measurement is still software-start-relative and isolated to one renderer; it is not proof of normal simultaneous output timing. Managed and isolated results cannot mix in one session summary; switching mode clears results. No apply action. Hardware testing needed before automatic correction.

## Preview 17 — reversible listening trial
Only an explicitly requested, valid managed-path preview enables review and try. Capture current delays and show exact before/after absolute settings. Recheck source, selected IDs and prior delay values after confirmation while playback is stopped. Update UI/in-memory settings only; no automatic playback or profile save. One session-only undo receipt is retained in main window, replaced only on another confirmed trial; undo refuses if source, selected IDs or any applied delay differs. Stop playback to undo. Not calibrated simultaneous timing; user must listen and verify. No durable history or automatic correction.

## Preview 21 — queue health observation
Read-only per-output software ring-buffer occupancy and counters, sampled at existing 500 ms UI telemetry interval. Approximate queue change over 30 seconds compares the averages of first/last five samples, resets on renderer generation, rate, capacity, configured delay, buffer fault or sampling gaps. Not a clock rate estimate; no resampling, correction, microphone or acoustic measurement. Direct playback unavailable. Synthetic trend tests and physical long-session observation before introducing a bounded controller.
