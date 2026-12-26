; Gera dist\MT-Launcher-Setup.exe a partir de dist\app: ISCC /DVersion=1.0.0 setup.iss
#ifndef Version
  #define Version "0.0.0"
#endif

[Setup]
AppId={{6C1B5C0E-6F0B-4B0A-9B52-7D3A4E1F9A21}
AppName=MT Launcher
AppVersion={#Version}
AppPublisher=matheusps98
AppPublisherURL=https://github.com/matheusps98/mt-launcher
VersionInfoVersion={#Version}
; Em Arquivos de Programas só um administrador troca os arquivos
DefaultDirName={autopf}\MT Launcher
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Atualizar com o launcher aberto pede para fechá-lo
AppMutex=MT Launcher
SetupIconFile=icon.ico
UsedUserAreasWarning=no
UninstallDisplayIcon={app}\MTLauncher.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=dist
OutputBaseFilename=MT-Launcher-Setup

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktop"; Description: "{cm:CreateDesktopIcon}"
Name: "driver"; Description: "Instalar o driver do controle virtual (ViGEmBus), para usar o controle pelo celular"; Check: NoDriver

[Files]
Source: "dist\app\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
; O instalador oficial do driver. Desinstalar o launcher não o tira: outros programas podem usá-lo
Source: "dist\driver\ViGEmBus_1.22.0_x64_x86_arm64.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Tasks: driver; Check: NoDriver

[Icons]
Name: "{autoprograms}\MT Launcher"; Filename: "{app}\MTLauncher.exe"
Name: "{autodesktop}\MT Launcher"; Filename: "{app}\MTLauncher.exe"; Tasks: desktop

[Registry]
; O launcher grava este valor quando a pessoa liga "Abrir pelo controle"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "MT Launcher"; ValueType: none; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{tmp}\ViGEmBus_1.22.0_x64_x86_arm64.exe"; Parameters: "/exenoui /qn /norestart"; StatusMsg: "Instalando o driver do controle virtual..."; Tasks: driver; Check: NoDriver
; O modo ultra e o FPS precisam de administrador: com a tarefa, o Windows não pergunta a cada jogo
Filename: "{app}\MTLauncher.exe"; Parameters: "--install-task"; Flags: runhidden
; Sem privilégio de administrador, para os jogos não herdarem
Filename: "{app}\MTLauncher.exe"; Description: "{cm:LaunchProgram,MT Launcher}"; Flags: nowait postinstall skipifsilent runasoriginaluser
; Atualização pedida pelo próprio launcher: ele abre de novo sozinho
Filename: "{app}\MTLauncher.exe"; Flags: nowait skipifnotsilent runasoriginaluser; Check: Reopen

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im MTLauncher.exe"; Flags: runhidden; RunOnceId: "controle"
Filename: "schtasks.exe"; Parameters: "/delete /tn ""MT Launcher"" /f"; Flags: runhidden; RunOnceId: "tarefa"

[Code]
function Reopen: Boolean;
begin
  Result := ExpandConstant('{param:reabrir|0}') = '1';
end;

function NoDriver: Boolean;
begin
  Result := not RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\ViGEmBus');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  { AppMutex já garantiu o launcher fechado, ou foi ele que pediu a atualização e está esperando. Resta também o processo do controle, que prende o arquivo }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im MTLauncher.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;
