# Automated install/repair/uninstall smoke on a disposable Windows runner.
# Compare ALL binaries and resources with the exact verified payload.
param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][string]$Payload,
    [Parameter(Mandatory=$true)][string]$Version
)
$ErrorActionPreference = 'Stop'
$installed = Join-Path $env:LOCALAPPDATA 'Programs\WaveSync Enhanced'
$data = Join-Path $env:LOCALAPPDATA 'WaveSyncEnhanced'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{626C54D6-46CE-4A39-BBEA-AC07DAC82330}_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'WaveSync Enhanced\WaveSync Enhanced.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'WaveSync Enhanced.lnk'
$sentinel = Join-Path $data 'installer-smoke-profile.json'
$expected = '"unchanged profile sentinel"'
$portableRun = '"C:\Portable WaveSync\WaveSyncEnhanced.exe" --startup --minimized'
$installedRun = '"' + (Join-Path $installed 'WaveSyncEnhanced.exe') + '" --startup --minimized'
$runValue = 'WaveSyncEnhanced'
function Invoke-Installer([string]$path, [string]$arguments, [int]$timeout = 180000) {
    $p = Start-Process -FilePath $path -ArgumentList $arguments -PassThru
    if (!$p.WaitForExit($timeout)) {
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        throw "Process timed out: $path"
    }
    $p.Refresh()
    return $p.ExitCode
}
function Check([bool]$condition, [string]$message) {
    if (!$condition) { throw $message }
}
function Check-Payload {
    $files = @(Get-ChildItem -LiteralPath $Payload -Recurse -File)
    Check ($files.Count -gt 400) 'Incomplete payload'
    foreach ($source in $files) {
        $relative = [IO.Path]::GetRelativePath($Payload, $source.FullName)
        $target = Join-Path $installed $relative
        Check (Test-Path -LiteralPath $target -PathType Leaf) "Missing installed file: $relative"
        Check ((Get-FileHash -LiteralPath $source.FullName).Hash -eq (Get-FileHash -LiteralPath $target).Hash) "Payload mismatch: $relative"
    }
    Write-Host "Verified $($files.Count) installed files byte-for-byte."
}
function Check-Registration {
    $reg = Get-ItemProperty -LiteralPath $uninstallKey
    Check ($reg.DisplayName -eq 'WaveSync Enhanced') 'Incorrect display name'
    Check ($reg.DisplayVersion -eq $Version) 'Incorrect display version'
    Check ($reg.InstallLocation.TrimEnd('\') -eq $installed) 'Incorrect installation location'
    Check (Test-Path -LiteralPath $link) 'Start menu link missing'
    Check (Test-Path -LiteralPath $desktop) 'Desktop link missing'
    $shell = New-Object -ComObject WScript.Shell
    foreach ($path in @($link,$desktop)) {
        $shortcut = $shell.CreateShortcut($path)
        Check ($shortcut.TargetPath -eq (Join-Path $installed 'WaveSyncEnhanced.exe')) 'Link points to wrong application'
        Check ($shortcut.WorkingDirectory -eq $installed) 'Link working directory incorrect'
    }
    Check ((Get-Content -LiteralPath $sentinel -Raw) -eq $expected) 'User data changed'
}
# Refuse to run against an existing real installation.
if ((Test-Path $installed) -or (Test-Path $data) -or (Test-Path $uninstallKey)) { throw 'Smoke test requires a clean runner' }
New-Item -ItemType Directory -Path $data -Force | Out-Null
[IO.File]::WriteAllText($sentinel, $expected)
New-Item -Path $runKey -Force | Out-Null
$existing = Get-ItemProperty -Path $runKey -Name $runValue -ErrorAction SilentlyContinue
Check ($null -eq $existing) 'Unexpected existing startup entry'
New-ItemProperty -Path $runKey -Name $runValue -Value $portableRun -PropertyType String -Force | Out-Null
$args = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /TASKS=desktopicon'
try {
    Check ((Invoke-Installer $Installer $args) -eq 0) 'Fresh install failed'
    Check-Payload
    Check-Registration
    Check ((Get-ItemPropertyValue -Path $runKey -Name $runValue) -eq $portableRun) 'Install changed portable startup setting'
    # Repair and reinstall exact bytes, no duplicate shortcuts or data changes.
    Check ((Invoke-Installer $Installer $args) -eq 0) 'Repair/reinstall failed'
    Check-Payload
    Check-Registration
    $uninstaller = Join-Path $installed 'unins000.exe'
    Check (Test-Path -LiteralPath $uninstaller) 'Uninstaller missing'
    $unargs = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
    Check ((Invoke-Installer $uninstaller $unargs) -eq 0) 'Uninstall failed'
    Start-Sleep -Seconds 2
    Check (!(Test-Path (Join-Path $installed 'WaveSyncEnhanced.exe'))) 'Executable left behind'
    Check (!(Test-Path $uninstallKey)) 'Uninstall registration left behind'
    Check (!(Test-Path $link) -and !(Test-Path $desktop)) 'Shortcuts left behind'
    Check ((Get-Content -LiteralPath $sentinel -Raw) -eq $expected) 'Uninstaller removed user data'
    Check ((Get-ItemPropertyValue -Path $runKey -Name $runValue) -eq $portableRun) 'Uninstaller deleted portable startup entry'
    # Reinstall, then exercise cleanup of startup entry pointing at this installation.
    Check ((Invoke-Installer $Installer $args) -eq 0) 'Reinstall failed'
    Check-Registration
    Set-ItemProperty -Path $runKey -Name $runValue -Value $installedRun
    Check ((Invoke-Installer $uninstaller $unargs) -eq 0) 'Second uninstall failed'
    Check ($null -eq (Get-ItemProperty -Path $runKey -Name $runValue -ErrorAction SilentlyContinue)) 'Stale installed-version startup entry'
    Check ((Get-Content -LiteralPath $sentinel -Raw) -eq $expected) 'Profile data lost'
    Write-Host 'Passed fresh install, repair, reinstall, both uninstall cases, shortcuts, startup isolation, and profile preservation.'
} finally {
    Remove-ItemProperty -Path $runKey -Name $runValue -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $sentinel -ErrorAction SilentlyContinue
}
