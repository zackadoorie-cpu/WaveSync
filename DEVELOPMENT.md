# WaveSync — Development Guide

## Prerequisites

1. **Windows 10/11** (x64)
2. **.NET 9.0 SDK** — installed at `%LOCALAPPDATA%\dotnet`
3. **CMake 4.x+** — installed via winget
4. **C++ Compiler** — MSVC (via VS Build Tools) or MinGW-w64 (via MSYS2)

## Environment Setup

### PATH Configuration

Add these to your PowerShell profile or system PATH:

```powershell
# .NET SDK (user-level install)
$env:PATH = "$env:LOCALAPPDATA\dotnet;$env:PATH"

# MSYS2 MinGW-w64 (if using MinGW)
$env:PATH = "C:\msys64\ucrt64\bin;$env:PATH"

# CMake (if not auto-added)
$env:PATH = "C:\Program Files\CMake\bin;$env:PATH"
```

## Building

### Full Build

```powershell
.\scripts\build.ps1
```

### C++ Audio Engine Only

```powershell
cd src\AudioEngine
cmake -B build -G "MinGW Makefiles"   # or "Visual Studio 17 2022"
cmake --build build --config Release
```

The DLL output will be at `src\AudioEngine\build\WaveSyncEngine.dll`.

### C# Application Only

```powershell
cd src\App
dotnet build
```

## Project Layout

```
src/
├── AudioEngine/           # C++ WASAPI engine
│   ├── include/           # Public C API
│   │   └── wavesync_engine.h
│   ├── src/
│   │   ├── core/          # Engine orchestrator
│   │   ├── devices/       # WASAPI device enumeration
│   │   ├── capture/       # Loopback capture
│   │   ├── output/        # Per-device WASAPI renderers
│   │   ├── buffer/        # Lock-free ring buffer
│   │   └── api.cpp        # C ABI exports
│   └── CMakeLists.txt
│
└── App/                   # C# WinUI 3
    ├── ViewModels/        # MVVM view models
    ├── Models/            # Data models
    ├── Services/          # Business logic
    ├── Interop/           # P/Invoke bindings
    └── WaveSync.App.csproj
```

## Coding Conventions

### C++
- WASAPI/COM calls only inside `src/AudioEngine/src/`
- Never expose C++ types across DLL boundary
- Always check HRESULT, never silently ignore
- No allocations in the real-time audio path
- Prefer `snake_case` for C API, `PascalCase` for internal C++ classes

### C#
- MVVM pattern — no business logic in code-behind
- ViewModels never call P/Invoke directly — use `IAudioEngineService`
- All native errors mapped to user-friendly messages

## Testing

```powershell
# C++ tests (when available)
cd src\AudioEngine\build
ctest

# C# tests
cd tests\AppTests
dotnet test
```
