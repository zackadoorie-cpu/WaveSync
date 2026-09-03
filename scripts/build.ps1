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
}

# ── C# Application ──────────────────────────────────
if (-not $CppOnly) {
    Write-Host ""
    Write-Host "--- Building C# Application ---" -ForegroundColor Cyan

    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnet) {
        Write-Host "[ERROR] dotnet SDK not found." -ForegroundColor Red
        exit 1
    }
    Write-Host "[OK] .NET SDK: $(dotnet --version)" -ForegroundColor Green

    # Restore and build
    Write-Host "[DOTNET] Restoring packages..." -ForegroundColor Yellow
    dotnet restore $AppDir
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[ERROR] Package restore failed." -ForegroundColor Red
        exit 1
    }

    Write-Host "[DOTNET] Building..." -ForegroundColor Yellow
    dotnet build $AppDir --configuration Release -r win-x64 --no-restore
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[ERROR] C# build failed." -ForegroundColor Red
        exit 1
    }

    # Ensure native DLL is present in app output
    $appBin = Join-Path $AppDir "bin\Release\net9.0-windows10.0.19041.0"
    $appBinWin64 = Join-Path $appBin "win-x64"
    $engineDll = Join-Path $BuildDir "bin\WaveSyncEngine.dll"
    if (Test-Path $engineDll) {
        if (Test-Path $appBin) { Copy-Item $engineDll $appBin -Force }
        if (Test-Path $appBinWin64) { Copy-Item $engineDll $appBinWin64 -Force }
        Write-Host "[OK] Deployed WaveSyncEngine.dll to App bin" -ForegroundColor Green
    }

    Write-Host "[OK] C# application built successfully." -ForegroundColor Green
}

Write-Host ""
Write-Host "==========================================" -ForegroundColor Green
Write-Host "       Build Complete Successfully!       " -ForegroundColor Green
Write-Host "==========================================" -ForegroundColor Green
