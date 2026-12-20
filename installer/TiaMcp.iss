; Internal, offline packaging. Build with build.ps1; no credentials or public release required.
; Firewall consent is deliberately opt-in and interactive only. It changes global
; Domain, Private AND Public profile settings, potentially disrupting other services
; or remote administration. Existing allow/block rules and domain policy remain in
; effect; this installer cannot guarantee isolation from those rules or policies.
; Uninstall removes only our rules, not the global profile changes.
; The launcher uses a per-user copy, so the inbound rule is port-scoped rather
; than executable-scoped. Any process listening on that port can match the rule.
; The optional network setup reserves the LAN URL for the account running this
; elevated installer and configures the firewall. The launcher binds that URL.

#ifndef PayloadDir
  #error Build with build.ps1 and provide /DPayloadDir.
#endif

[Setup]
AppId={{E686BD4D-E99B-450E-B01B-093F809D8AF8}
AppName=TIA Portal MCP
AppVersion=2.6.3
DefaultDirName={autopf}\TIA Portal MCP
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputBaseFilename=TiaMcp-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#PayloadDir}\launcher\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PayloadDir}\runtime\*"; DestDir: "{app}\runtime"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "firewall.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\TIA Portal MCP"; Filename: "{app}\TiaMcpTray.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\TIA Portal MCP"; Filename: "{app}\TiaMcpTray.exe"; WorkingDir: "{app}"

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\firewall.ps1"" -Remove"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTiaMcpRules"

[Code]
var
  FirewallPage: TInputOptionWizardPage;
  FirewallFailed: Boolean;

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
      if MsgBox('.NET Framework 4.8 or later is required. Open the official Microsoft download page? Setup will exit; install the runtime and start Setup again.',
        mbConfirmation, MB_YESNO) = IDYES then
        ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet-framework/net48',
          '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    end else
      Log('.NET Framework 4.8 or later is required; setup stopped.');
  end;
end;

procedure InitializeWizard;
begin
  CreateOutputMsgPage(wpWelcome, 'LAN access and security', 'Review before continuing',
    'The launcher listens on TCP 8765 for authenticated MCP requests. The wizard can reserve its HTTP URL for the account running Setup and add a LocalSubnet firewall rule on Domain/Private profiles. It does not configure MCP clients; after starting the launcher, use its tray menu to copy the endpoint and X-API-Key for your remote client.' + #13#10 + #13#10 +
    'HTTP does not encrypt the API key or traffic. Use only a trusted LAN or VPN, and do not forward this port to the Internet. The key is stored under a restrictive per-user ACL. Install and launch under the same Windows account that runs TIA Portal.');
  FirewallPage := CreateInputOptionPage(wpSelectDir, 'Optional firewall changes',
    'Read carefully before enabling network access',
    'This changes the WHOLE computer: enables Domain, Private and Public firewall profiles and sets their default inbound action to Block. Other applications or remote access may stop working. Existing rules and managed policy still apply. One rule permits TCP 8765 from LocalSubnet on Domain and Private only, with edge traversal blocked. It is not limited to one executable: ANY process on that port may receive traffic. No Public allow rule is added. Uninstall removes the rule and an unchanged installer-owned URL reservation, but does not restore the global firewall settings. Without this option, LAN access is not configured.',
    False, False);
  FirewallPage.Add('I authorize these global firewall changes, the limited TCP rule and a URL reservation for this Windows account');
  FirewallPage.Values[0] := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = FirewallPage.ID) and not FirewallPage.Values[0] then
    Result := MsgBox('LAN access will not be configured. The launcher will not have the required URL reservation and this setup will not provide the requested remote MCP connection. Continue with an unusable LAN installation?',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  if (CurPageID = FirewallPage.ID) and FirewallPage.Values[0] and
    not WizardSilent then
    Result := MsgBox('Confirm changing ALL THREE firewall profiles and their global inbound default to Block? This may interrupt other services or remote access. The changes are not reverted on uninstall.' + #13#10 + #13#10 +
      'A URL reservation will be granted ONLY to the elevated installer account: ' + GetUserNameString + '. This MUST be the same Windows account that runs TIA and the launcher. If elevation used another account, select No and restart setup as the TIA user.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Params: String;
begin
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
      MsgBox('Network configuration FAILED. Cleanup of newly created components was attempted but may also have failed. Global profile changes may already have occurred. Inspect the URL reservation and firewall policy before using the server. Installation files remain installed.',
        mbError, MB_OK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if FirewallFailed then Result := 1 else Result := 0;
end;
