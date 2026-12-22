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
Source: "InstallLoopbackUrlAcl.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "InstallOpcUaDependency.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "PrepareUserApiKeyStore.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\TIA Portal MCP"; Filename: "{app}\TiaMcpTray.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\TIA Portal MCP"; Filename: "{app}\TiaMcpTray.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\TiaMcpTray.exe"; Parameters: "--start-if-single"; WorkingDir: "{app}"; Description: "Iniciar TIA Portal MCP"; Flags: postinstall nowait skipifsilent; Check: ShouldStartTray

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\firewall.ps1"" -Remove"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTiaMcpRules"
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\InstallLoopbackUrlAcl.ps1"" -Remove"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTiaMcpLoopbackReservation"

[Code]
var
  UrlAclFailed: Boolean;
  DependencyFailed: Boolean;
  PersonalKeyFailed: Boolean;
  KeyModePage: TInputOptionWizardPage;
  PersonalKeyPage: TInputQueryWizardPage;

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
  CreateOutputMsgPage(wpWelcome, 'TIA Portal MCP seguro', 'Revise antes de continuar',
    'TIA Portal MCP escucha únicamente en 127.0.0.1:8765; no abre el puerto en la red ni modifica el Firewall. Para un agente remoto, use el túnel SSH ya configurado. Puede generar una clave automáticamente o introducir una clave personal de 64 caracteres hexadecimales minúsculos. Ejecute el lanzador con la misma cuenta de Windows que utiliza TIA Portal; la clave se guarda en el perfil con permisos restringidos a esa cuenta.');
  KeyModePage := CreateInputOptionPage(wpSelectDir, 'Clave de conexión',
    'Elija cómo proteger el acceso al servidor MCP',
    'La opción automática conserva la clave existente o genera una si aún no existe. La clave personal sustituye la clave del perfil actual.',
    False, False);
  KeyModePage.Add('Generar y administrar la clave automáticamente (recomendado)');
  KeyModePage.Add('Usar una clave personal');
  KeyModePage.SelectedValueIndex := 0;
  PersonalKeyPage := CreateInputQueryPage(KeyModePage.ID, 'Clave personal',
    'Introduzca la clave que usarán sus clientes MCP',
    'Use exactamente 64 caracteres hexadecimales en minúsculas (0-9, a-f). El campo está oculto y la clave no se pasa en la línea de comandos.');
  PersonalKeyPage.Add('Clave personal:', True);
end;

function IsValidPersonalKey(const Value: String): Boolean;
var
  I: Integer;
begin
  Result := Length(Value) = 64;
  if not Result then Exit;
  for I := 1 to Length(Value) do
    if not ((Value[I] >= '0') and (Value[I] <= '9')) and
       not ((Value[I] >= 'a') and (Value[I] <= 'f')) then begin
      Result := False;
      Exit;
    end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = PersonalKeyPage.ID) and not IsValidPersonalKey(PersonalKeyPage.Values[0]) then begin
    MsgBox('La clave debe contener exactamente 64 caracteres hexadecimales en minúsculas (0-9, a-f).',
      mbError, MB_OK);
    Result := False;
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = PersonalKeyPage.ID) and (KeyModePage.SelectedValueIndex <> 1);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Params: String;
  KeyPath: String;
begin
  if CurStep = ssPostInstall then begin
    if KeyModePage.SelectedValueIndex = 1 then begin
      Params := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
        ExpandConstant('{app}\PrepareUserApiKeyStore.ps1') + '"';
      if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
        Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
        PersonalKeyFailed := True
      else if ResultCode <> 0 then
        PersonalKeyFailed := True;
      if not PersonalKeyFailed then begin
        KeyPath := ExpandConstant('{localappdata}\TiaMcpTray\api-key.txt');
        if not SaveStringToFile(KeyPath, PersonalKeyPage.Values[0], False) then
          PersonalKeyFailed := True;
      end;
      PersonalKeyPage.Values[0] := '';
      if PersonalKeyFailed then
        MsgBox('No se pudo guardar la clave personal con permisos privados. La instalación no está completa.',
          mbError, MB_OK);
    end;
    Params := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\InstallLoopbackUrlAcl.ps1') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      UrlAclFailed := True
    else
      UrlAclFailed := ResultCode <> 0;
    if UrlAclFailed then
      MsgBox('No se pudo reservar el endpoint local de TIA Portal MCP. La instalación no está completa.',
        mbError, MB_OK);
    Params := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\InstallOpcUaDependency.ps1') + '" -InstallDir "' +
      ExpandConstant('{app}') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      DependencyFailed := True
    else if ResultCode <> 0 then
      DependencyFailed := True;
    if DependencyFailed then
      MsgBox('No se pudo descargar e instalar la dependencia OPC UA desde NuGet. La instalación no está completa. Compruebe la conexión a Internet y vuelva a ejecutar el instalador.',
        mbError, MB_OK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if UrlAclFailed or DependencyFailed or PersonalKeyFailed then Result := 1 else Result := 0;
end;

function ShouldStartTray: Boolean;
begin
  Result := not (UrlAclFailed or DependencyFailed or PersonalKeyFailed);
end;
