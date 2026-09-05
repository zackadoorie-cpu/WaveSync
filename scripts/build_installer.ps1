# WaveSync — Automated Installer Builder
# Usage: .\scripts\build_installer.ps1
# Reads version from the repo-root VERSION file (single source of truth).

$ErrorActionPreference = "Stop"

$Root = Resolve-Path (Join-Path $PSScriptRoot "..")
$VersionFile = Join-Path $Root "VERSION"
if (-not (Test-Path $VersionFile)) {
    Write-Host "[ERROR] VERSION file not found at $VersionFile" -ForegroundColor Red
    exit 1
}
$Version = (Get-Content $VersionFile -Raw).Trim()
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    Write-Host "[ERROR] VERSION must look like x.y.z (got '$Version')" -ForegroundColor Red
    exit 1
}

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "  Building WaveSync Windows Installer   " -ForegroundColor Cyan
Write-Host "  Version: $Version" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

$env:DOTNET_ROOT = "$env:LOCALAPPDATA\dotnet"
$env:PATH = "C:\msys64\ucrt64\bin;C:\Program Files\CMake\bin;$env:LOCALAPPDATA\dotnet;$env:PATH"

# 0. Ensure native engine is built
Write-Host "[0/3] Building native engine..." -ForegroundColor Yellow
$EngineDir = Join-Path $Root "src\AudioEngine"
$BuildDir = Join-Path $EngineDir "build"
if (-not (Test-Path (Join-Path $BuildDir "CMakeCache.txt"))) {
    cmake -S $EngineDir -B $BuildDir -G "MinGW Makefiles" -DCMAKE_BUILD_TYPE=Release
}
cmake --build $BuildDir --config Release
if ($LASTEXITCODE -ne 0) {
    Write-Host "[ERROR] Native engine build failed." -ForegroundColor Red
    exit 1
}

# 1. Publish GUI executable
Write-Host "[1/3] Publishing GUI executable..." -ForegroundColor Yellow
$distDir = Join-Path $Root "dist"
$project = Join-Path $Root "src\AppWpf\WaveSync.Wpf.csproj"

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:Version=$Version `
    -p:AssemblyVersion=$Version.0 `
    -p:FileVersion=$Version.0 `
    -o $distDir
if ($LASTEXITCODE -ne 0) {
    Write-Host "[ERROR] dotnet publish failed." -ForegroundColor Red
    exit 1
}

if (Test-Path (Join-Path $distDir "WaveSync.Wpf.exe")) {
    Remove-Item (Join-Path $distDir "WaveSync.exe") -Force -ErrorAction SilentlyContinue
    Rename-Item (Join-Path $distDir "WaveSync.Wpf.exe") "WaveSync.exe" -Force
}

# 2. Copy dependencies & assets
Write-Host "[2/3] Preparing distribution assets..." -ForegroundColor Yellow
$engineDll = Join-Path $BuildDir "bin\WaveSyncEngine.dll"
$appIco = Join-Path $Root "src\AppWpf\app.ico"
if (Test-Path $engineDll) { Copy-Item $engineDll $distDir -Force }
if (Test-Path $appIco) { Copy-Item $appIco $distDir -Force }
Remove-Item (Join-Path $distDir "*.pdb") -Force -ErrorAction SilentlyContinue

# 3. Compile with Inno Setup
Write-Host "[3/3] Compiling Inno Setup package..." -ForegroundColor Yellow
$iscc = "C:\Users\SISE\AppData\Local\Programs\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) {
    $found = Get-ChildItem -Path "$env:LOCALAPPDATA", "$env:ProgramFiles", "${env:ProgramFiles(x86)}" `
        -Filter "iscc.exe" -Recurse -Depth 4 -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
    if ($found) { $iscc = $found }
}
if (-not (Test-Path $iscc)) {
    Write-Host "[ERROR] Inno Setup compiler (ISCC.exe) not found." -ForegroundColor Red
    exit 1
}

$issScript = Join-Path $Root "installer\WaveSync.iss"
# Remove previous installer for this version so success check is accurate
$installerExe = Join-Path $distDir "installer\WaveSync-Setup-v$Version.exe"
Remove-Item $installerExe -Force -ErrorAction SilentlyContinue

& $iscc "/DMyAppVersion=$Version" $issScript
if ($LASTEXITCODE -ne 0) {
    Write-Host "[ERROR] Inno Setup compile failed." -ForegroundColor Red
    exit 1
}

if (Test-Path $installerExe) {
    $sizeMb = [math]::Round((Get-Item $installerExe).Length / 1MB, 1)
    Write-Host ""
    Write-Host "[SUCCESS] Installer built: $installerExe ($sizeMb MB)" -ForegroundColor Green
} else {
    Write-Host ""
    Write-Host "[ERROR] Installer output not found: $installerExe" -ForegroundColor Red
    exit 1
}
