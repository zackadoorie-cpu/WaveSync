# WaveSync — Quick Runner Script
# Usage: .\run.ps1 [-Cli]
# Launches the freshly built WPF app (not the stale dist\WaveSync.exe package).

param(
    [switch]$Cli
)

$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$EngineDll = Join-Path $Root "src\AudioEngine\build\bin\WaveSyncEngine.dll"
$WpfDir = Join-Path $Root "src\AppWpf\bin\Release\net9.0-windows"
$GuiExe = Join-Path $WpfDir "WaveSync.Wpf.exe"
$CliExe = Join-Path $Root "tests\NativeVerification\bin\Release\net9.0-windows10.0.19041.0\NativeVerification.exe"

if ($Cli) {
    Write-Host "Starting WaveSync CLI Controller..." -ForegroundColor Cyan
    & $CliExe
    exit $LASTEXITCODE
}

if (-not (Test-Path $GuiExe)) {
    Write-Host "[ERROR] Built GUI not found at:" -ForegroundColor Red
    Write-Host "  $GuiExe"
    Write-Host "Run .\scripts\build.ps1 first." -ForegroundColor Yellow
    exit 1
}

# Keep native engine next to the WPF output
if (Test-Path $EngineDll) {
    Copy-Item $EngineDll $WpfDir -Force
}

# Stop an already-running instance so the new UI is visible
Get-Process -Name "WaveSync","WaveSync.Wpf" -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Stopping running $($_.ProcessName) (PID $($_.Id))..." -ForegroundColor Yellow
    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
}

Write-Host "Launching WaveSync Desktop GUI (built WPF)..." -ForegroundColor Cyan
Write-Host "  $GuiExe"
Start-Process -FilePath $GuiExe -WorkingDirectory $WpfDir
