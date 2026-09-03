# WaveSync — Quick Runner Script
# Usage: .\run.ps1 [-Cli]

param(
    [switch]$Cli
)

$DistDir = Join-Path $PSScriptRoot "dist"
$GuiExe = Join-Path $DistDir "WaveSync.exe"
$CliExe = Join-Path $PSScriptRoot "tests\NativeVerification\bin\Release\net9.0-windows10.0.19041.0\NativeVerification.exe"

# Ensure native DLL is present in dist
$EngineDll = Join-Path $PSScriptRoot "src\AudioEngine\build\bin\WaveSyncEngine.dll"
if (Test-Path $EngineDll) {
    if (Test-Path $DistDir) { Copy-Item $EngineDll $DistDir -Force }
}

if ($Cli) {
    Write-Host "Starting WaveSync CLI Controller..." -ForegroundColor Cyan
    & $CliExe
} else {
    Write-Host "Launching WaveSync Desktop GUI..." -ForegroundColor Cyan
    Start-Process -FilePath $GuiExe
}
