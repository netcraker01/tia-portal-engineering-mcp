; Paquete de instalación. Se compila con build.ps1.
; La autorización del Firewall es opcional y requiere confirmación interactiva.
; Cambia la configuración global de los perfiles Dominio, Privado y Público, lo que
; puede interrumpir otros servicios o la administración remota. Las reglas existentes
; y las políticas de dominio siguen vigentes; no se garantiza el aislamiento.
; La desinstalación elimina solo las reglas propias, no los cambios globales.
; El lanzador se copia por usuario, por lo que la regla de entrada se limita al puerto,
; no al ejecutable. Cualquier proceso que escuche en ese puerto podría recibir tráfico.
; La configuración de red opcional reserva la URL LAN para la cuenta del instalador
; elevado y configura el Firewall. El lanzador usa esa reserva.

#ifndef PayloadDir
      #error Compile con build.ps1 e indique /DPayloadDir.
#endif

[Setup]
AppId={{E686BD4D-E99B-450E-B01B-093F809D8AF8}
AppName=TIA Portal MCP
AppVersion={#AppVersion}
DefaultDirName={autopf}\TIA Portal MCP
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputBaseFilename=TiaMcp-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#PayloadDir}\launcher\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PayloadDir}\runtime\*"; DestDir: "{app}\runtime"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "firewall.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "InstallOpcUaDependency.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\TIA Portal MCP"; Filename: "{app}\TiaMcpTray.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\TIA Portal MCP"; Filename: "{app}\TiaMcpTray.exe"; WorkingDir: "{app}"

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\firewall.ps1"" -Remove"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTiaMcpRules"

[Code]
var
  FirewallPage: TInputOptionWizardPage;
  FirewallFailed: Boolean;
  DependencyFailed: Boolean;

function FrameworkInstalled: Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM32,
    'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release)
    and (Release >= 528040);
end;

function InitializeSetup: Boolean;
var
  ErrorCode: Integer;
begin
  Result := FrameworkInstalled;
  if not Result then begin
    if not WizardSilent then begin
      if MsgBox('Se requiere .NET Framework 4.8 o posterior. ¿Abrir la página oficial de descarga de Microsoft? La instalación se cerrará; instale el runtime y vuelva a iniciar el instalador.',
        mbConfirmation, MB_YESNO) = IDYES then
        ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet-framework/net48',
          '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    end else
      Log('Se requiere .NET Framework 4.8 o posterior; se detuvo la instalación.');
  end;
end;

procedure InitializeWizard;
begin
  CreateOutputMsgPage(wpWelcome, 'Acceso LAN y seguridad', 'Revise antes de continuar',
    'El lanzador escucha en TCP 8765 para recibir solicitudes MCP autenticadas. El asistente puede reservar su URL HTTP para la cuenta que ejecuta la instalación y añadir una regla de Firewall limitada a LocalSubnet en los perfiles Dominio y Privado. No configura clientes MCP; después de iniciar el lanzador, use el menú de la bandeja para copiar el endpoint y la clave X-API-Key para el cliente remoto.' + #13#10 + #13#10 +
    'HTTP no cifra la clave de API ni el tráfico. Use solo una LAN o VPN de confianza y no reenvíe este puerto a Internet. La clave se guarda con permisos restrictivos para el usuario. Instale e inicie el programa con la misma cuenta de Windows que utiliza TIA Portal.');
  FirewallPage := CreateInputOptionPage(wpSelectDir, 'Cambios opcionales del Firewall',
    'Lea atentamente antes de habilitar el acceso de red',
    'Esto cambia TODO el equipo: habilita los perfiles de Firewall Dominio, Privado y Público y establece Bloquear como acción global predeterminada de entrada. Otras aplicaciones o el acceso remoto podrían dejar de funcionar. Las reglas existentes y las políticas administradas siguen vigentes. Se añade una regla para TCP 8765 desde LocalSubnet, solo en los perfiles Dominio y Privado, con el tránsito por el borde bloqueado. La regla no se limita a un ejecutable: CUALQUIER proceso que use ese puerto podría recibir tráfico. No se añade ninguna regla de autorización para el perfil Público. Al desinstalar se elimina la regla y la reserva URL del instalador si no se modificó, pero no se restauran los cambios globales del Firewall. Sin esta opción, no se configura el acceso LAN.',
    False, False);
  FirewallPage.Add('Autorizo estos cambios globales del Firewall, la regla TCP limitada y la reserva URL para esta cuenta de Windows');
  FirewallPage.Values[0] := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = FirewallPage.ID) and not FirewallPage.Values[0] then
    Result := MsgBox('No se configurará el acceso LAN. El lanzador no tendrá la reserva URL necesaria y esta instalación no proporcionará la conexión MCP remota solicitada. ¿Continuar con una instalación LAN no funcional?',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  if (CurPageID = FirewallPage.ID) and FirewallPage.Values[0] and
    not WizardSilent then
    Result := MsgBox('¿Confirma que desea cambiar los TRES perfiles del Firewall y establecer Bloquear como acción global predeterminada de entrada? Esto puede interrumpir otros servicios o el acceso remoto. La desinstalación no revierte esos cambios.' + #13#10 + #13#10 +
      'La reserva URL se asignará SOLO a la cuenta elevada del instalador: ' + GetUserNameString + '. DEBE ser la misma cuenta de Windows que ejecuta TIA y el lanzador. Si la elevación usó otra cuenta, seleccione No y reinicie el instalador como usuario de TIA.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Params: String;
begin
  if CurStep = ssPostInstall then begin
    Params := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\InstallOpcUaDependency.ps1') + '" -InstallDir "' +
      ExpandConstant('{app}') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      DependencyFailed := True
    else
      DependencyFailed := ResultCode <> 0;
    if DependencyFailed then
      MsgBox('No se pudo descargar e instalar la dependencia OPC UA desde NuGet. La instalación no está completa. Compruebe la conexión a Internet y vuelva a ejecutar el instalador.',
        mbError, MB_OK);
  end;
  if (CurStep = ssPostInstall) and not WizardSilent and FirewallPage.Values[0] then begin
    Params := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\firewall.ps1') + '" -InstallDir "' +
      ExpandConstant('{app}') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      FirewallFailed := True
    else
      FirewallFailed := ResultCode <> 0;
    if FirewallFailed then
      MsgBox('FALLÓ la configuración de red. Se intentó limpiar los componentes creados, aunque la limpieza también pudo fallar. Es posible que ya se hayan aplicado cambios globales a los perfiles. Revise la reserva URL y la política del Firewall antes de usar el servidor. Los archivos de instalación permanecen instalados.',
        mbError, MB_OK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if FirewallFailed or DependencyFailed then Result := 1 else Result := 0;
end;
