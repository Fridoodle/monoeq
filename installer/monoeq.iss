; Inno Setup 6 script. build.ps1 passes /DVersion=<csproj version>.
#ifndef Version
  #define Version "0.0.0"
#endif

[Setup]
AppId=monoeq
AppName=monoeq
AppVersion={#Version}
AppPublisher=Fridoodle
AppPublisherURL=https://github.com/Fridoodle/monoeq
; install.ps1 expects exactly this folder.
DefaultDirName={autopf}\monoeq
UsePreviousAppDir=no
DisableDirPage=yes
DirExistsWarning=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
; The name in Program.cs. An open window would keep its files locked.
AppMutex=monoeq.popup
CloseApplications=no
OutputDir=..\dist
OutputBaseFilename=monoeq-{#Version}-setup
SetupIconFile=..\src\Monoeq\monoeq.ico
UninstallDisplayIcon={app}\monoeq.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UsedUserAreasWarning=no

[Files]
; First, because an update extracts it before everything else.
Source: "..\dist\monoeq\install.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\monoeq\*"; Excludes: "install.ps1"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\monoeq"; Filename: "{app}\monoeq.exe"

[Registry]
; Written by monoeq.exe for its notifications.
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\Fridoodle.monoeq"; Flags: dontcreatekey uninsdeletekey

[Run]
Filename: "{app}\monoeq.exe"; Description: "Open monoeq to set up your microphone and headset"; Flags: postinstall nowait skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\setup-messages.txt"

[Code]
var
  Attached: String; // the devices of the installed version, as arguments for install.ps1

function Engine(Script, Arguments: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -File "' + Script + '" ' + Arguments, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function Device(Kind, Argument: String): String;
var
  Names: TArrayOfString;
begin
  Result := '';
  if RegGetSubkeyNames(HKLM64, 'SOFTWARE\monoeq\Backup\' + Kind, Names) and (GetArrayLength(Names) > 0) then
    Result := ' ' + Argument + ' ' + Names[0];
end;

// Windows audio keeps the engine file locked, so an update detaches the engine first and attaches the new one afterwards.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not RegKeyExists(HKLM64, 'SOFTWARE\monoeq') then exit;
  Attached := Device('Render', '-Headset') + Device('Capture', '-Mic');
  ExtractTemporaryFile('install.ps1');
  if not Engine(ExpandConstant('{tmp}\install.ps1'), '-Restore') then
    Result := 'The running audio engine could not be stopped. Restart Windows and try again.';
end;

// If this fails, the window says so and offers to set it up.
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and (Attached <> '') then
    Engine(ExpandConstant('{app}\install.ps1'), Attached);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Settings: String;
begin
  // Without its files Windows could not load the engine, so they stay until the devices are restored.
  if (CurUninstallStep = usUninstall) and RegKeyExists(HKLM64, 'SOFTWARE\monoeq') then
    if not Engine(ExpandConstant('{app}\install.ps1'), '-Restore') then
      RaiseException('Your sound devices could not be restored, so nothing was removed. Restart Windows and try again.');
  Settings := ExpandConstant('{commonappdata}\monoeq');
  if (CurUninstallStep = usPostUninstall) and DirExists(Settings) then
    if SuppressibleMsgBox('Also delete your sound settings?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(Settings, True, True, True);
end;
