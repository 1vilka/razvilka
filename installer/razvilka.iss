; Собирает build.ps1: ISCC /DVersion=1.0.0 installer\razvilka.iss
[Setup]
AppId={{E3FE7CEA-6390-4AEC-9022-C755FB33F3E1}
AppName=Razvilka
AppVersion={#Version}
AppPublisher=Razvilka
DefaultDirName={autopf}\Razvilka
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
OutputDir=..\dist
OutputBaseFilename=razvilka-setup-{#Version}
SetupIconFile=..\app\razvilka.ico
UninstallDisplayIcon={app}\Razvilka.exe
UninstallDisplayName=Razvilka
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
Source: "..\dist\files\*"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{app}\*.old"

[Icons]
Name: "{commonprograms}\Razvilka"; Filename: "{app}\Razvilka.exe"
Name: "{commondesktop}\Razvilka"; Filename: "{app}\Razvilka.exe"

[Registry]
; После входа в Windows программа ждёт в трее; сам VPN поднимает служба ещё раньше
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Razvilka"; ValueData: """{app}\Razvilka.exe"" --hidden"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Razvilka.exe"; Description: "Открыть Razvilka"; Flags: postinstall nowait runasoriginaluser skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\Razvilka"

[Code]
function Run(Name, Params: String): Integer;
begin
  if not Exec(ExpandConstant('{sys}\') + Name, Params, '', SW_HIDE, ewWaitUntilTerminated, Result) then
    Result := -1;
end;

procedure StopEverything;
begin
  // Окно по просьбе закрыться прячется в трей, поэтому завершаем процесс. VPN при этом гасит служба
  Run('taskkill.exe', '/F /IM Razvilka.exe');
  Run('net.exe', 'stop Razvilka');
  // «razvilka-service mcp», запущенный ИИ-агентом, держит файл. Сама служба — в сеансе 0, её так не трогаем
  Run('taskkill.exe', '/F /FI "SESSION ne 0" /IM razvilka-service.exe');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopEverything;
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep <> ssPostInstall then Exit;
  // Уже установлена — create вернёт 1073, остальное просто обновит настройки
  Code := Run('sc.exe', 'create Razvilka binPath= "\"' + ExpandConstant('{app}') + '\razvilka-service.exe\"" start= auto DisplayName= "Razvilka VPN"');
  if (Code <> 0) and (Code <> 1073) then
    RaiseException('Не удалось установить службу Razvilka, код ' + IntToStr(Code));
  Run('sc.exe', 'description Razvilka "Держит VPN включённым"');
  Run('sc.exe', 'failure Razvilka reset= 86400 actions= restart/2000/restart/5000/restart/30000');
  Run('sc.exe', 'failureflag Razvilka 1');
  if Run('sc.exe', 'start Razvilka') <> 0 then
    RaiseException('Служба Razvilka не запустилась. Перезагрузите компьютер и попробуйте ещё раз');
end;

procedure DeinitializeSetup;
begin
  // Установка сорвалась — возвращаем прежнюю службу: человек не должен остаться без VPN
  if FileExists(ExpandConstant('{autopf}\Razvilka\razvilka-service.exe')) then
    Run('sc.exe', 'start Razvilka');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    StopEverything;
    Run('sc.exe', 'delete Razvilka');
    Run('netsh.exe', 'advfirewall firewall delete rule name="Razvilka share"');
  end;
end;
