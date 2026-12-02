# SmartEQ foundation (issue #3)

This branch adds a standalone, allocation-free-in-processing speaker filter and deterministic tests. It does not modify live routing, expose settings, or claim to improve audio yet.

- Optional second-order high-pass filter for small secondary speakers.
- Optional hard safety clamp to digital full scale (not a calibrated hardware protection system).
- Exact bypass, independent channel history, reset, block continuity, and sample rate tests.
- Next: connect to per-output render thread with safe parameter changes and gain staging; add per-device settings and controls, profile persistence, A/B bypass and hardware testing.
- Windows direct playback is excluded until managed routing (#9). Test 100–150 Hz on Logitech and 150–250 Hz on monitors only as starting points, not measured device specifications.

## Preview 3 integration
Optional per-secondary output bass cut and clip guard are now wired to the render thread. Atomic settings, fixed channel state, default-off behavior, profile persistence, and reconnect restoration. Changing cutoff resets filter history; may produce a transient. Direct playback excluded. No AI or room measurement in this patch.

## Preview 4 — three-band tone EQ
Independent broad peaking filters centered at 120 Hz, 1 kHz and up to 6 kHz (limited at low sample rates). +/-6 dB, conservative automatic boost headroom, atomic configuration, exact bypass and flat state, per-device profile persistence. No AI. Test and tune at moderate volume; default endpoint bypass remains.
