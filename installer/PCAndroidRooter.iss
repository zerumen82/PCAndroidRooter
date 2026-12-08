#ifndef AppVersion
  #error AppVersion must be supplied by scripts/build-installer.ps1
#endif

#define AppName "PC Android Rooter"
#define PublishDir "..\out_exe\publish_v" + AppVersion

[Setup]
AppId=PCAndroidRooter
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Diego Tomico
AppMutex=PCAndroidRooter.App.UpgradeGuard
DefaultDirName={localappdata}\Programs\PCAndroidRooter
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\out_exe\installer
OutputBaseFilename=PCAndroidRooter_Setup_v{#AppVersion}
SetupIconFile=..\PCAndroidRooter\Resources\android_capsule_icon.ico
UninstallDisplayIcon={app}\PCAndroidRooter.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear acceso directo en el Escritorio"; GroupDescription: "Accesos directos:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\PCAndroidRooter.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\platform-tools\*"; DestDir: "{app}\platform-tools"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\PCAndroidRooter.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\PCAndroidRooter.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PCAndroidRooter.exe"; Description: "Abrir {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\platform-tools\adb.exe"; Parameters: "kill-server"; Flags: runhidden; RunOnceId: "StopBundledAdb"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  AdbPath: String;
  ResultCode: Integer;
begin
  Result := '';
  AdbPath := ExpandConstant('{app}\platform-tools\adb.exe');
  if FileExists(AdbPath) then
  begin
    if Exec(AdbPath, 'kill-server', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      Log('ADB anterior detenido antes de actualizar: ' + IntToStr(ResultCode))
    else
      Log('No se pudo detener ADB anterior: ' + SysErrorMessage(ResultCode));
  end;
end;
