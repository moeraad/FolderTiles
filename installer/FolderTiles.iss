; Folder Tiles installer. Build with: ISCC.exe FolderTiles.iss  (after publishing into .\payload, see build.ps1)
#define AppName "Folder Tiles"
#define AppVersion "1.0.0"
#define AppExe "FolderTiles.exe"

[Setup]
AppId={{6F3C2E0B-9B1D-4C54-8F0E-5A7B1D2C9E41}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Folder Tiles
; Per-user install: no administrator rights needed, and the app's settings are per-user anyway.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=Output
OutputBaseFilename=FolderTiles-Setup-{#AppVersion}
Compression=lzma2/ultra
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Tasks]
Name: "autostart"; Description: "Start Folder Tiles when I sign in to Windows"; Flags: unchecked
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "payload\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Folder tiles and app drawer for the desktop"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; \
    ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName} now"; Flags: nowait postinstall skipifsilent

[Code]
// The app has no window to close politely and keeps its file open, so stop it before files are replaced or removed.
procedure StopApp;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp;
  Result := '';
end;

function InitializeUninstall: Boolean;
begin
  StopApp;
  Result := True;
end;

// The folders behind the tiles are ordinary folders on the desktop, and the layout and settings are in
// Documents\Folder Tiles Settings. Neither is removed, so uninstalling never deletes anyone's files.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    if not UninstallSilent then
      MsgBox('Your tiles'' folders on the desktop and your settings (Documents\Folder Tiles Settings) were kept.' + #13#10 +
             'Delete them yourself if you want them gone.', mbInformation, MB_OK);
end;
