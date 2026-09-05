# WaveSync Build Script
# Usage: .\scripts\build.ps1 [-CppOnly] [-CSharpOnly] [-Clean]

param(
    [switch]$CppOnly,
    [switch]$CSharpOnly,
    [switch]$Clean
)

$ErrorActionPreference = "Stop"

# Ensure tools are in PATH
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\dotnet"
$env:PATH = "C:\msys64\ucrt64\bin;C:\Program Files\CMake\bin;$env:LOCALAPPDATA\dotnet;$env:PATH"

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "       WaveSync Build System              " -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan
Write-Host ""

$EngineDir = Join-Path $PSScriptRoot "..\src\AudioEngine"
$BuildDir = Join-Path $EngineDir "build"
$AppDir = Join-Path $PSScriptRoot "..\src\App"
$WpfDir = Join-Path $PSScriptRoot "..\src\AppWpf"

# ── Clean ────────────────────────────────────────────
if ($Clean) {
    Write-Host "[CLEAN] Removing build artifacts..." -ForegroundColor Yellow
    if (Test-Path $BuildDir) { Remove-Item -Recurse -Force $BuildDir }
    Write-Host "[CLEAN] Done." -ForegroundColor Green
}

# ── C++ Audio Engine ────────────────────────────────
if (-not $CSharpOnly) {
    Write-Host ""
    Write-Host "--- Building C++ Audio Engine ---" -ForegroundColor Cyan

    $gpp = Get-Command g++ -ErrorAction SilentlyContinue
    if (-not $gpp) {
        Write-Host "[ERROR] g++ not found. Install MinGW-w64 via MSYS2." -ForegroundColor Red
        exit 1
    }
    Write-Host "[OK] C++ compiler: $($gpp.Source)" -ForegroundColor Green

    # CMake configure
    if (-not (Test-Path (Join-Path $BuildDir "CMakeCache.txt"))) {
        Write-Host "[CMAKE] Configuring..." -ForegroundColor Yellow
        cmake -S $EngineDir -B $BuildDir -G "MinGW Makefiles" -DCMAKE_BUILD_TYPE=Release
        if ($LASTEXITCODE -ne 0) {
            Write-Host "[ERROR] CMake configure failed." -ForegroundColor Red
            exit 1
        }
    }

    # CMake build
    Write-Host "[CMAKE] Building..." -ForegroundColor Yellow
    cmake --build $BuildDir --config Release -- -j4
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[ERROR] C++ build failed." -ForegroundColor Red
        exit 1
    }

    $dllPath = Join-Path $BuildDir "bin\WaveSyncEngine.dll"
    if (Test-Path $dllPath) {
        Write-Host "[OK] Built: $dllPath" -ForegroundColor Green
    } else {
        Write-Host "[WARN] WaveSyncEngine.dll not found in expected location." -ForegroundColor Yellow
    }

    $testExe = Join-Path $BuildDir "bin\WaveSyncRingBufferTests.exe"
    if (Test-Path $testExe) {
        Write-Host "[TEST] Running RingBuffer unit tests..." -ForegroundColor Yellow
        & $testExe
        if ($LASTEXITCODE -ne 0) {
            Write-Host "[ERROR] RingBuffer tests failed." -ForegroundColor Red
            exit 1
        }
    }
}

# ── C# Application (production WPF + optional WinUI) ──
if (-not $CppOnly) {
    Write-Host ""
    Write-Host "--- Building C# WPF Application (shipped) ---" -ForegroundColor Cyan

    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnet) {
        Write-Host "[ERROR] dotnet SDK not found." -ForegroundColor Red
        exit 1
    }
    Write-Host "[OK] .NET SDK: $(dotnet --version)" -ForegroundColor Green

    Write-Host "[DOTNET] Building WaveSync.Wpf..." -ForegroundColor Yellow
    dotnet build $WpfDir --configuration Release
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[ERROR] WPF build failed." -ForegroundColor Red
        exit 1
    }

    $engineDll = Join-Path $BuildDir "bin\WaveSyncEngine.dll"
    $wpfOut = Get-ChildItem -Path (Join-Path $WpfDir "bin\Release") -Recurse -Filter "WaveSync.dll" -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($wpfOut -and (Test-Path $engineDll)) {
        Copy-Item $engineDll $wpfOut.DirectoryName -Force
        Write-Host "[OK] Deployed WaveSyncEngine.dll to WPF output" -ForegroundColor Green
    }

    Write-Host "[OK] WPF application built successfully." -ForegroundColor Green

    # Legacy WinUI project (optional — keep building if present)
    if (Test-Path (Join-Path $AppDir "WaveSync.App.csproj")) {
        Write-Host ""
        Write-Host "--- Building legacy WinUI App (optional) ---" -ForegroundColor Cyan
        dotnet build $AppDir --configuration Release -r win-x64
        if ($LASTEXITCODE -ne 0) {
            Write-Host "[WARN] Legacy WinUI build failed (WPF is the shipped UI)." -ForegroundColor Yellow
        }
    }
}

Write-Host ""
Write-Host "==========================================" -ForegroundColor Green
Write-Host "       Build Complete Successfully!       " -ForegroundColor Green
Write-Host "==========================================" -ForegroundColor Green
