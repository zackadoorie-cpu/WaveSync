; Separate per-user installer for the Enhanced fork. Original WaveSync is untouched.
; Compile with ISCC /DPayloadDir=<absolute extracted portable package> /DOutputFolder=<absolute output>
#ifndef PayloadDir
  #error PayloadDir must point to the complete, verified x64 portable package.
#endif
#ifndef OutputFolder
  #error OutputFolder must be specified.
#endif
#ifndef AppVersionText
  #define AppVersionText "1.2.0-preview.30"
#endif
#ifndef FileVersion
  #define FileVersion "1.2.0.30"
#endif

#define ProductName "WaveSync Enhanced"
#define ExeName "WaveSyncEnhanced.exe"
#define RepoURL "https://github.com/zackadoorie-cpu/WaveSync"

[Setup]
AppId={{626C54D6-46CE-4A39-BBEA-AC07DAC82330}
AppName={#ProductName}
AppVersion={#AppVersionText}
AppPublisher=WaveSync Enhanced
AppPublisherURL={#RepoURL}
AppSupportURL={#RepoURL}
AppUpdatesURL={#RepoURL}/releases
DefaultDirName={localappdata}\Programs\{#ProductName}
DefaultGroupName={#ProductName}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
AppMutex=Local\WaveSyncEnhanced-Playback
SetupMutex=Local\WaveSyncEnhanced-Setup
CloseApplications=no
RestartApplications=no
LicenseFile={#PayloadDir}\LICENSE
SetupIconFile={#PayloadDir}\app.ico
OutputDir={#OutputFolder}
OutputBaseFilename=WaveSyncEnhanced-{#AppVersionText}-win-x64-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#ExeName}
UninstallDisplayName={#ProductName}
VersionInfoVersion={#FileVersion}
VersionInfoProductVersion={#FileVersion}
VersionInfoProductName={#ProductName}
VersionInfoDescription=WaveSync Enhanced Windows Setup
VersionInfoCompany=WaveSync Enhanced
VersionInfoCopyright=Original WaveSync by Indal Singh (MIT license)

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts"; Flags: unchecked

[Files]
; Complete self-contained .NET/WPF runtime and native audio engine; never a download stub.
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#ProductName}\{#ProductName}"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\app.ico"
Name: "{userdesktop}\{#ProductName}"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\app.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; Description: "Launch WaveSync Enhanced"; Flags: nowait postinstall skipifsilent unchecked

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'WaveSyncEnhanced';

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RegisteredCommand, InstalledCommand: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Only remove startup registration owned by THIS installation. Leave
      portable/updated versions, profiles and startup-profile consent alone. }
    InstalledCommand := '"' + ExpandConstant('{app}\{#ExeName}') + '" --startup';
    if RegQueryStringValue(HKCU, RunKey, RunValue, RegisteredCommand) then
      if (CompareText(RegisteredCommand, InstalledCommand) = 0) or
         (CompareText(RegisteredCommand, InstalledCommand + ' --minimized') = 0) then
        if not RegDeleteValue(HKCU, RunKey, RunValue) then
          Log('Could not remove the installed version startup entry; use Windows Startup Apps.');
  end;
end;
