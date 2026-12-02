# WaveSync Enhanced — fork roadmap

Upstream: [WaveSync by Indal Singh](https://github.com/Indal-Singh/WaveSync), MIT license retained. Baseline v1.1.1. No release claims until validated.

## 1.2 — profiles and convenience
- [x] Named profiles: selected endpoints, secondary volume and delay, durable local settings
- [x] Safe idle-only loading, missing-device retention, explicit default endpoint limitation
- [ ] Windows build and profile tests, real hardware smoke test
- [ ] Tray switching, aliases, optional startup and explicit last-profile restore
- [ ] Installer identity and rollback isolation from upstream

## 1.3 — DSP
Per-secondary-output EQ, high-pass filters, limiter and bypass; do not promise processing on the directly played default endpoint.
## 1.4 — AutoSync
Opt-in microphone calibration, confidence checks, delay alignment and clock drift; account for direct endpoint limitations and Bluetooth reconnects.
See [AutoSync design and integration gates](AUTOSYNC.md).
## 1.5 — local AI
Optional speech denoising and de-reverberation; music bypass; benchmark CPU, latency and quality.
## 1.6 — room intelligence
Measured correction, night mode and adaptive loudness, no uncontrolled volume boosts.
## 1.7 — reliability
Long-session stress tests, packaging and rollback.

## Acceptance rules
No mandatory account, cloud or subscription. Native engine unchanged in 1.2 foundation. No auto-play upon profile load. Device IDs stay local; no microphone recording unless explicitly requested. Windows default endpoint plays directly; volume and delay controls do not modify that endpoint. Test USB, Bluetooth, HDMI, reconnect, default changes, restart, corruption, and stop/start before release.
