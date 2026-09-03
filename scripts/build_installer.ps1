# WaveSync — Automated Installer Builder
# Usage: .\scripts\build_installer.ps1

$ErrorActionPreference = "Stop"

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "  Building WaveSync Windows Installer   " -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

# 1. Publish GUI executable
Write-Host "[1/3] Publishing GUI executable..." -ForegroundColor Yellow
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\dotnet"
$env:PATH = "$env:LOCALAPPDATA\dotnet;$env:PATH"
$distDir = Join-Path $PSScriptRoot "..\dist"
$project = Join-Path $PSScriptRoot "..\src\AppWpf\WaveSync.Wpf.csproj"

dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $distDir
if (Test-Path (Join-Path $distDir "WaveSync.Wpf.exe")) {
    Remove-Item (Join-Path $distDir "WaveSync.exe") -Force -ErrorAction SilentlyContinue
    Rename-Item (Join-Path $distDir "WaveSync.Wpf.exe") "WaveSync.exe" -Force
}

# 2. Copy dependencies & assets
Write-Host "[2/3] Preparing distribution assets..." -ForegroundColor Yellow
$engineDll = Join-Path $PSScriptRoot "..\src\AudioEngine\build\bin\WaveSyncEngine.dll"
$appIco = Join-Path $PSScriptRoot "..\src\AppWpf\app.ico"
if (Test-Path $engineDll) { Copy-Item $engineDll $distDir -Force }
if (Test-Path $appIco) { Copy-Item $appIco $distDir -Force }
Remove-Item (Join-Path $distDir "*.pdb") -Force -ErrorAction SilentlyContinue

# 3. Compile with Inno Setup
Write-Host "[3/3] Compiling Inno Setup package..." -ForegroundColor Yellow
$iscc = "C:\Users\SISE\AppData\Local\Programs\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) {
    $found = Get-ChildItem -Path "$env:LOCALAPPDATA", "$env:ProgramFiles", "${env:ProgramFiles(x86)}" -Filter "iscc.exe" -Recurse -Depth 4 -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    if ($found) { $iscc = $found }
}

$issScript = Join-Path $PSScriptRoot "..\installer\WaveSync.iss"
& $iscc $issScript

$installerExe = Join-Path $distDir "installer\WaveSync-Setup-v1.0.0.exe"
if (Test-Path $installerExe) {
    Write-Host ""
    Write-Host "[SUCCESS] Installer built successfully at: $installerExe" -ForegroundColor Green
} else {
    Write-Host ""
    Write-Host "[ERROR] Installer build failed." -ForegroundColor Red
}
