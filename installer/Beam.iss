; Beam per-user installer (Inno Setup 6.3 or later; verified with 6.7.1 and 7.1.1).
;
; Build with tools\Build-Installer.ps1, or directly:
;   ISCC.exe /DAppVersion=1.2.3 /DAppNumericVersion=1.2.3 /DArch=x64 ^
;            /DSourceDir=C:\code\Beam\artifacts\publish\win-x64 ^
;            /DOutputDir=C:\code\Beam\artifacts\installer installer\Beam.iss
;
; Required defines: AppVersion (SemVer), SourceDir (Publish-Beam.ps1 staging folder).
; Optional defines: AppNumericVersion (x.y.z; required when AppVersion has a prerelease part),
;                   Arch (x64 | arm64, default x64), OutputDir, SignScript (enables signing).
;
; Running-instance handling: Beam's single-instance mutex is session-local and its name contains a
; hash of the data folder and user name, so AppMutex cannot name it reliably. Before upgrading or
; uninstalling, [Code] asks the copy running from {app} to exit ("Beam.exe --exit"), then terminates
; it if it is still running; Restart Manager (CloseApplications=force) is the upgrade fallback.

#ifndef AppVersion
  #error Define AppVersion, for example /DAppVersion=1.2.3
#endif
#ifndef SourceDir
  #error Define SourceDir, the Publish-Beam.ps1 staging folder that contains Beam.exe
#endif
#ifndef AppNumericVersion
  #define AppNumericVersion AppVersion
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

#if Arch == "x64"
  #define ArchIdentifier "x64compatible"
#elif Arch == "arm64"
  #define ArchIdentifier "arm64"
#else
  #error Arch must be x64 or arm64
#endif

#define AppName "Beam"
#define AppPublisher "Wouter Planet"
#define AppExeName "Beam.exe"
#define AppUserModelId "WouterPlanet.Beam"
#define AppUrl "https://github.com/wouterplanet/Beam"

[Setup]
; Never change AppId: it links upgrades and uninstall, and the winget ProductCode ({AppId}_is1).
AppId={{1C38431B-5648-4A71-A9F4-DA9C58A0F166}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
AppCopyright=Copyright (C) Wouter Planet
VersionInfoVersion={#AppNumericVersion}
VersionInfoProductVersion={#AppNumericVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
VersionInfoProductName={#AppName}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed={#ArchIdentifier}
ArchitecturesInstallIn64BitMode={#ArchIdentifier}
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=Beam-{#AppVersion}-{#Arch}-setup
SetupIconFile=..\src\Beam.UI\Assets\beam.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=force
CloseApplicationsFilter=*.exe
RestartApplications=no
SetupLogging=yes
#ifdef SignScript
SignTool=beamsign pwsh.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $q{#SignScript}$q $f
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
english.StartupGroup=Startup:
english.StartAtSignIn=Start Beam when I sign in
english.DesktopCaptureShortcut=Create a desktop shortcut that starts a capture

[Tasks]
Name: "startup"; Description: "{cm:StartAtSignIn}"; GroupDescription: "{cm:StartupGroup}"
Name: "desktopicon"; Description: "{cm:DesktopCaptureShortcut}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; The marker switches Beam to installed mode (settings in %AppData%\Beam); portable ZIPs omit it.
Source: "installed.marker"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "Capture, annotate and share screenshots"; AppUserModelID: "{#AppUserModelId}"
; Same file name as the app-managed desktop shortcut (CAP-04), so the in-app setting recognises it.
Name: "{autodesktop}\Beam Capture"; Filename: "{app}\{#AppExeName}"; Parameters: "--capture region"; WorkingDir: "{app}"; Comment: "Capture a screenshot with Beam"; AppUserModelID: "{#AppUserModelId}"; Tasks: desktopicon

[Registry]
; Same value and command as RunKeyStartupRegistration, so the in-app startup toggle stays in sync.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Beam"; ValueData: """{app}\{#AppExeName}"" --background"; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Removes application-owned settings, history, logs, credentials, Run value, notification identity
; and the app-created desktop shortcut. Explicit user exports and remote cloud objects are preserved.
Filename: "{app}\{#AppExeName}"; Parameters: "--uninstall-cleanup"; RunOnceId: "BeamUninstallCleanup"; Flags: runhidden waituntilterminated

[UninstallDelete]
; .NET single-file host extraction cache for the bundled native libraries (application-owned).
Type: filesandordirs; Name: "{%TEMP}\.net\Beam"

[Code]
// Counts Beam processes started from this installation only (never portable copies elsewhere) and
// optionally terminates them.
function FindInstalledBeam(Terminate: Boolean): Integer;
var
  Locator, Service, Processes, Process: Variant;
  ExePath, ProcessPath: String;
  ProcessId, I: Integer;
begin
  Result := 0;
  ExePath := ExpandConstant('{app}\{#AppExeName}');
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\CIMV2');
    Processes := Service.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name = ''{#AppExeName}''');
    for I := 0 to Processes.Count - 1 do
    begin
      Process := Processes.ItemIndex(I);
      if not VarIsNull(Process.ExecutablePath) then
      begin
        ProcessPath := Process.ExecutablePath;
        if CompareText(ProcessPath, ExePath) = 0 then
        begin
          Result := Result + 1;
          if Terminate then
          begin
            ProcessId := Process.ProcessId;
            Log(Format('Terminating Beam process %d', [ProcessId]));
            Process.Terminate(0);
          end;
        end;
      end;
    end;
  except
    Log('Could not enumerate running Beam processes: ' + GetExceptionMessage);
  end;
end;

// Asks the running installed Beam to exit through its single-instance channel ("--exit"), waits
// briefly so it can save settings, then terminates any instance that is still running.
// "Beam.exe --exit" returns immediately when no instance is running.
procedure CloseInstalledBeam();
var
  ExePath: String;
  ResultCode, Attempt: Integer;
begin
  ExePath := ExpandConstant('{app}\{#AppExeName}');
  if not FileExists(ExePath) then
    Exit;
  if FindInstalledBeam(False) = 0 then
    Exit;
  if Exec(ExePath, '--exit', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Log(Format('Requested running Beam to exit (exit code %d)', [ResultCode]))
  else
    Log('Could not request Beam to exit: ' + SysErrorMessage(ResultCode));
  for Attempt := 1 to 10 do
  begin
    if FindInstalledBeam(False) = 0 then
      Exit;
    Sleep(500);
  end;
  if FindInstalledBeam(True) > 0 then
    Sleep(1000);
end;

// Upgrades: close the running copy before files are replaced (Restart Manager remains the fallback).
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  CloseInstalledBeam();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // usUninstall precedes [UninstallRun], so the cleanup command starts as the only Beam instance.
  if CurUninstallStep = usUninstall then
    CloseInstalledBeam();
end;
