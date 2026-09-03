# WaveSync — Architecture

## System Overview

```
┌─────────────────────────────────────────────────────┐
│                 WinUI 3 Application                 │
│                                                     │
│  Device List │ Volume │ Start/Stop │ Status          │
│                                                     │
└─────────────────────┬───────────────────────────────┘
                      │
                      │ C ABI / P/Invoke
                      ▼
┌─────────────────────────────────────────────────────┐
│                 C++ Audio Engine                    │
│                                                     │
│  Device Manager                                     │
│  Loopback Capture                                   │
│  Ring Buffer (Shared)                               │
│  Output Stream Manager                              │
│  Per-Device Volume                                  │
│                                                     │
└─────────────────────┬───────────────────────────────┘
                      │
                      ▼
┌─────────────────────────────────────────────────────┐
│            Windows Core Audio / WASAPI              │
└─────────────────────┬───────────────────────────────┘
                      │
           ┌──────────┼──────────┐
           ▼          ▼          ▼
       Speaker A  Speaker B  Headphones
```

## Design Principles

### 1. Separation of Control Plane and Audio Plane

**Control plane** (UI thread): Device selection, volume, start/stop, configuration.

**Audio plane** (real-time threads): Capture, buffering, rendering. Never blocked by UI.

### 2. Real-Time Audio Safety

The audio callback/render path must NOT perform:
- Memory allocations
- Disk I/O or logging
- Lock acquisitions that may block
- COM operations unsafe for the thread model
- UI operations

### 3. Clean C ABI Boundary

The C++ engine exposes a flat C API. No C++ types, STL containers, or exceptions cross the DLL boundary.

### 4. Independent Device Pipelines

Each output device has its own independent pipeline:
```
Shared Audio Buffer
       │
       ├── Device Pipeline A → Volume → WASAPI Output A
       │
       └── Device Pipeline B → Volume → WASAPI Output B
```

## Audio Pipeline (V1)

```
Windows Audio Engine
        │
        ▼
WASAPI Loopback Capture (default render endpoint)
        │
        ▼
Format Normalization (float32, 48kHz, stereo)
        │
        ▼
Shared Ring Buffer
        │
   ┌────┴────┐
   ▼         ▼
Output A   Output B
   │         │
   ▼         ▼
Volume A   Volume B
   │         │
   ▼         ▼
WASAPI     WASAPI
Render A   Render B
```

## Component Responsibilities

| Component | Responsibility |
|-----------|---------------|
| DeviceManager | Enumerate endpoints, detect arrival/removal |
| LoopbackCapture | Capture system audio via WASAPI loopback |
| RingBuffer | Lock-free shared buffer between capture and output |
| OutputDevice | WASAPI render client per device |
| Engine | Orchestrate all components, lifecycle management |
| API (C ABI) | Expose stable C functions to C# |

## Error Model

All native functions return `WaveSyncResult` error codes. The C# layer maps these to user-friendly messages.
