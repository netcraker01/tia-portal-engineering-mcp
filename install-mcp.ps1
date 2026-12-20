# SUMMARY: Instalador de un solo archivo: detecta TIA local (≥V18) → elige compilación/lanzador → escribe en los clientes instalados → comprobación; idempotente, con copia previa
# WHEN: Cuando hay que instalar este MCP en un equipo nuevo o en el de un compañero (primero -DryRun para ver el plan)
# ENV: python
<#
.SYNOPSIS
    Instala con un solo paso TIA Portal Openness MCP en el equipo y lo registra en los clientes de IA (WorkBuddy / Claude / Cursor / VS Code).

.DESCRIPTION
    Este script está pensado para compañeros que «reciben el archivo comprimido pero no quieren configurar paso a paso»: se ejecuta una vez,
    deja el motor en su sitio, escribe el registro del MCP en la configuración de los clientes
    y al final realiza una comprobación. Es idempotente y puede ejecutarse varias veces; antes de modificar la configuración crea una copia *.bak.

    Also installs authenticated HTTP on TCP 8765 from a private per-user runtime copy.
    Local clients continue to use stdio. The remote endpoint is pinned to one TIA
    version and starts at interactive logon, without connecting to TIA during setup.
    Existing firewall profiles must be enabled with default inbound Block; this
    installer never enables a profile. HTTP is plaintext: use a trusted LAN/tunnel.
    An owned deployment is reused unchanged; upgrades require explicit removal.

    Frente a configure-mcp.bat / configure-mcp-v20.bat, incluidos en el repositorio, hace tres cosas más:
       1. Detecta automáticamente V18 / V19 / V20 / V21;
      2. Admite WorkBuddy (~/.workbuddy/mcp.json): el comando config incluido en el exe aún no lista este host;
      3. Si el equipo no tiene el paquete descomprimido, puede descargarlo directamente de GitHub.

.PARAMETER Client
    Cliente que se registrará: workbuddy / claude / claude-code / cursor / vscode / all (por defecto all = todos los instalados + WorkBuddy).

.PARAMETER Lite
    Expone solo unas 40 herramientas básicas. Úselo con modelos más débiles o con clientes que limitan el número de herramientas (por ejemplo, el límite de 128 de VS Code).

.PARAMETER DryRun
    Solo detecta e imprime el plan, sin escribir ningún archivo.

.PARAMETER Source
    Directorio del paquete ya descomprimido (el directorio del propio script se prueba automáticamente). Si no se indica, se descarga de GitHub.

.PARAMETER ConfigPath
    Indica directamente la ruta del archivo de configuración (para hosts personalizados o pruebas). Sustituye la deducción de -Client.

.PARAMETER TiaMajorVersion
    Indica la versión de TIA (por defecto, la más alta del equipo).

    En el «modo lanzador» predeterminado, escribe env.TIA_MCP_VERSION para fijar esta versión;
    si no se indica, se deja que el lanzador la detecte según «el TIA abierto en ese momento».

.PARAMETER Direct
    No usa el lanzador: la configuración apunta directamente al exe compilado para una versión.
    Conviene cuando solo se usa una versión fija; evita los aproximadamente 1,3 segundos de detección de versión del lanzador en cada arranque.
    Nota: así la configuración queda bloqueada a esa compilación; para cambiar de versión hay que volver a ejecutar el instalador,
    y ese exe no arrancará en un equipo que solo tenga instaladas otras versiones de TIA (las versiones de ensamblado no coinciden).

.PARAMETER Remove
    Elimina la entrada tia-portal de la configuración de destino (el resto del contenido no cambia).
    Also removes only matching owned HTTP components. Stop the HTTP task manually
    before removal; the installer never interrupts an existing running task.

.PARAMETER SkipDoctor
    Retained for compatibility. Installation now uses process/HTTP health/auth checks
    rather than doctor, avoiding machine repairs or any MCP/TIA operation.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -Client workbuddy
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -TiaMajorVersion 18
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -Direct -TiaMajorVersion 20
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -Lite
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -DryRun

.NOTES
    Requires an elevated Windows PowerShell session for HTTP.sys, the logon task and firewall rule.
    Local clients remain on stdio. The remote bearer token is stored only in a private installed runtime.
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'workbuddy', 'claude', 'claude-code', 'cursor', 'vscode')]
    [string]$Client = 'all',
    [switch]$Lite,
    [switch]$DryRun,
    [switch]$Remove,
    [switch]$SkipDoctor,
    [switch]$Direct,
    [switch]$FollowOpenTia,
    [switch]$NonInteractive,
    [string]$Source,
    [string]$ConfigPath,
    [int]$TiaMajorVersion = 0
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Hace que Invoke-WebRequest sea más silencioso dentro de la canalización
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$RepoZip = 'https://github.com/1748477582/tia-portal-openness-mcp/archive/refs/heads/master.zip'
$ServerKey = 'tia-portal'

function Say  { param($m) Write-Host $m }
function Step { param($m) Write-Host "`n==> $m" -ForegroundColor Cyan }
function Ok   { param($m) Write-Host "  [ok]   $m" -ForegroundColor Green }
function Warn { param($m) Write-Host "  [warn] $m" -ForegroundColor Yellow }
function Die  { param($m) Write-Host "`n[x] $m" -ForegroundColor Red; exit 1 }

# This check precedes downloads, client backups, directory creation and secret generation.
function Assert-InstallerAdministrator {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        throw 'Installation requires Windows.'
    }
    if ($PSVersionTable.PSVersion.Major -ne 5) { throw 'Use Windows PowerShell 5.1 (powershell.exe), not PowerShell Core.' }
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run Windows PowerShell as administrator, using the SAME Windows account that runs TIA. No changes were made.'
    }
}
if ($DryRun) {
    Say '[DryRun] No writes, downloads, token generation or task startup. Real installation/removal requires administrator elevation under the TIA user account.'
} else {
    Assert-InstallerAdministrator
}

# Remote provisioning is deliberately separate from local stdio registration.
# Existing deployments are reused only when every owned component matches. Upgrades
# require explicit removal; never overwrite a task, reservation or runtime of unknown origin.
function Invoke-HttpNetsh {
    param([string[]]$Arguments)
    $text = & "$env:SystemRoot\System32\netsh.exe" http @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "HTTP.sys operation failed (exit $LASTEXITCODE). No global HTTP settings were changed." }
    return $text
}

function Assert-NoReparsePath {
    param([string]$Path)
    $item = [IO.Path]::GetFullPath($Path)
    while ($item) {
        if ((Test-Path -LiteralPath $item) -and
            ((Get-Item -LiteralPath $item -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing reparse point in installation path: $item"
        }
        $item = Split-Path -Parent $item
    }
}

function Get-HttpInstallSpec {
    param([int]$Version)
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $base = Join-Path $env:LOCALAPPDATA 'TiaPortalMcp-Http'
    $runtime = Join-Path $base 'runtime'
    @{
        Base = $base; Runtime = $runtime; Exe = (Join-Path $runtime 'TiaMcpServer.exe')
        Marker = (Join-Path $base 'installer-owner.json')
        Settings = (Join-Path $runtime 'appsettings.json')
        Sid = $sid; Version = $Version; Prefix = 'http://+:8765/'
        Sddl = "D:(A;;GX;;;$sid)"
        Task = "TiaPortalMcp-Http-$sid"; Rule = "TiaPortalMcp-Http-$sid"
        Description = "TiaPortalMcp installer HTTP endpoint v1; owner=$sid"
        Arguments = "--tia-major-version $Version --transport http --http-prefix http://+:8765/"
    }
}

function Assert-PrivateHttpTree {
    param($Spec)
    Assert-NoReparsePath $Spec.Base
    foreach ($path in @($Spec.Base) + @(Get-ChildItem -LiteralPath $Spec.Base -Recurse -Force | ForEach-Object { $_.FullName })) {
        $acl = Get-Acl -LiteralPath $path
        $owner = $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value
        if ($owner -notin @($Spec.Sid, 'S-1-5-32-544')) { throw "Unexpected runtime owner: $path" }
        foreach ($ace in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
            if ($ace.AccessControlType -eq 'Allow' -and
                $ace.IdentityReference.Value -notin @($Spec.Sid, 'S-1-5-18', 'S-1-5-32-544')) {
                throw "Runtime ACL permits another account: $path"
            }
        }
        if ($path -eq $Spec.Base -and -not $acl.AreAccessRulesProtected) { throw 'Private runtime root must not inherit permissions.' }
    }
}

function Assert-HttpTask {
    param($Spec, $Task)
    $actions = @($Task.Actions)
    $triggers = @($Task.Triggers)
    if ($Task.Description -ne $Spec.Description -or $actions.Count -ne 1 -or
        $actions[0].Execute -ne $Spec.Exe -or $actions[0].Arguments -ne $Spec.Arguments -or
        $actions[0].WorkingDirectory -ne $Spec.Runtime -or
        $Task.Principal.UserId -ne $Spec.Sid -or $Task.Principal.LogonType -ne 'Interactive' -or
        $Task.Principal.RunLevel -ne 'Limited' -or $triggers.Count -ne 1 -or
        $triggers[0].CimClass.CimClassName -ne 'MSFT_TaskLogonTrigger' -or $triggers[0].UserId -ne $Spec.Sid -or
        $Task.Settings.MultipleInstances -ne 'IgnoreNew' -or $Task.Settings.ExecutionTimeLimit -ne 'PT0S') {
        throw 'Conflicting scheduled task. Refusing to modify or stop it.'
    }
}

function Assert-HttpRule {
    param($Spec, $Rule)
    $port = $Rule | Get-NetFirewallPortFilter
    $address = $Rule | Get-NetFirewallAddressFilter
    if ($Rule.Description -ne $Spec.Description -or $Rule.Direction -ne 'Inbound' -or
        $Rule.Action -ne 'Allow' -or $Rule.Enabled -ne 'True' -or
        "$($Rule.Profile)" -ne 'Domain, Private' -or $Rule.EdgeTraversalPolicy -ne 'Block' -or
        "$($port.Protocol)" -notin @('TCP', '6') -or "$($port.LocalPort)" -ne '8765' -or
        "$($address.RemoteAddress)" -ne 'LocalSubnet') {
        throw 'Conflicting firewall rule. Refusing to modify it.'
    }
}

function Get-HttpPortReservations {
    $text = Invoke-HttpNetsh @('show', 'urlacl')
    # URL tokens are not localized, unlike netsh's surrounding field labels.
    return @([regex]::Matches($text, '(?i)https?://[^\s]+:8765/[^\s]*') | ForEach-Object { $_.Value })
}

function Assert-HttpReservation {
    param($Spec)
    $urls = @(Get-HttpPortReservations)
    $text = Invoke-HttpNetsh @('show', 'urlacl', "url=$($Spec.Prefix)")
    $descriptors = @([regex]::Matches($text, 'D:\([^\r\n]+') | ForEach-Object { $_.Value.Trim() })
    if ($urls.Count -ne 1 -or $urls[0] -ne $Spec.Prefix -or
        $descriptors.Count -ne 1 -or $descriptors[0] -ne $Spec.Sddl) {
        throw 'Conflicting HTTP.sys reservation on port 8765. Refusing to modify it.'
    }
}

function Get-HttpStatus {
    param([string]$Path, [string]$Token)
    # No proxy, redirects, cookies or default credentials; never send the token off-host.
    $request = [Net.HttpWebRequest]::Create("http://127.0.0.1:8765$Path")
    $request.Proxy = $null
    $request.AllowAutoRedirect = $false
    $request.Timeout = 2000
    if ($Token) { $request.Headers['Authorization'] = "Bearer $Token" }
    try { $response = $request.GetResponse() }
    catch [Net.WebException] {
        if (-not $_.Exception.Response) { throw 'Local HTTP endpoint is not responding.' }
        $response = $_.Exception.Response
    }
    try {
        $reader = New-Object IO.StreamReader($response.GetResponseStream())
        try { return @{ Status = [int]$response.StatusCode; Body = $reader.ReadToEnd() } }
        finally { $reader.Dispose() }
    } finally { $response.Dispose() }
}

function Assert-HttpHealth {
    param($Spec, [string]$Token)
    $listeners = @(Get-NetTCPConnection -State Listen | Where-Object { $_.LocalPort -eq 8765 })
    if ($listeners.Count -eq 0 -or @($listeners | Where-Object { $_.OwningProcess -ne 4 }).Count -gt 0) {
        throw 'Port 8765 has an unexpected non-HTTP.sys listener.'
    }
    $serviceState = Invoke-HttpNetsh @('show', 'servicestate', 'view=session', 'verbose=yes')
    $registered = @([regex]::Matches($serviceState, '(?i)https?://[^\s]+:8765/[^\s]*') |
        ForEach-Object { $_.Value } | Sort-Object -Unique)
    if ($registered.Count -ne 1 -or $registered[0] -ne $Spec.Prefix) {
        throw 'Port 8765 has conflicting HTTP.sys registrations.'
    }
    $processes = @(Get-CimInstance Win32_Process -Filter "Name='TiaMcpServer.exe'" |
        Where-Object { $_.ExecutablePath -eq $Spec.Exe -and $_.CommandLine.EndsWith($Spec.Arguments) })
    if ($processes.Count -ne 1) { throw 'Expected exactly one installed HTTP server process.' }
    $health = Get-HttpStatus '/mcp/health' ''
    $body = $health.Body | ConvertFrom-Json
    if ($health.Status -ne 200 -or $body.server -ne 'TIA Portal MCP' -or
        $body.transport -ne 'http' -or [string]::IsNullOrWhiteSpace($body.build)) { throw 'Unexpected HTTP health identity.' }
    # GET /mcp is method-rejected only AFTER authentication, without invoking any MCP/TIA operation.
    if ((Get-HttpStatus '/mcp' '').Status -ne 401 -or
        (Get-HttpStatus '/mcp' 'installer-invalid-token').Status -ne 401 -or
        (Get-HttpStatus '/mcp' $Token).Status -ne 405) { throw 'HTTP bearer authentication verification failed.' }
}

function Install-HttpEndpoint {
    param($Engine, [string]$PortalLocation, [bool]$DoRemove, [bool]$PlanOnly)
    if ($PlanOnly) {
        Say '[DryRun] HTTP: private copy in %LOCALAPPDATA%\TiaPortalMcp-Http\runtime; cryptographically random bearer key in private appsettings.json only.'
        Say '[DryRun] Reserve http://+:8765/ for this user; limited interactive-logon task; inbound TCP 8765 Domain/Private + LocalSubnet only, never Public.'
        Say '[DryRun] Requires elevation and enabled firewall profiles (installer NEVER enables them); refuse port/task/ownership conflicts; verify process, health and authentication. No TIA attach.'
        if ($DoRemove) { Say '[DryRun] Remove only matching owned HTTP components; a running task must be stopped manually first.' }
        return
    }
    $spec = Get-HttpInstallSpec $Engine.Version
    if ($root -and ([IO.Path]::GetFullPath($spec.Base) + '\').StartsWith(
        ([IO.Path]::GetFullPath($root).TrimEnd('\') + '\'), [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Private HTTP runtime must be outside the package/checkout.'
    }
    Assert-NoReparsePath $spec.Base
    # Serializes this installer's operations across elevated processes and users.
    $mutex = New-Object Threading.Mutex($false, 'Global\TiaPortalMcp-Http-Installer')
    if (-not $mutex.WaitOne(0)) { $mutex.Dispose(); throw 'Another HTTP installation is in progress.' }
    try {
        foreach ($command in @('Get-ScheduledTask', 'Register-ScheduledTask', 'Get-NetFirewallRule', 'Get-NetFirewallProfile',
                               'New-NetFirewallRule', 'Get-NetTCPConnection', 'Get-CimInstance')) {
            Get-Command $command -ErrorAction Stop | Out-Null
        }
        $task = Get-ScheduledTask -TaskPath '\' | Where-Object { $_.TaskName -eq $spec.Task }
        $rule = Get-NetFirewallRule -PolicyStore PersistentStore | Where-Object { $_.Name -eq $spec.Rule }
        $exists = Test-Path -LiteralPath $spec.Base
        if ($exists) {
            Assert-PrivateHttpTree $spec
            if (-not (Test-Path -LiteralPath $spec.Marker)) { throw 'Runtime directory is not owned by this installer.' }
            $owner = Get-Content -LiteralPath $spec.Marker -Raw | ConvertFrom-Json
            if ($owner.schema -ne 1 -or $owner.sid -ne $spec.Sid -or $owner.version -ne $spec.Version) {
                throw 'Installed HTTP version/owner differs. Remove using its original TIA version before reinstalling.'
            }
            if (@($owner.files).Count -lt 2 -or
                @($owner.files | Where-Object { $_.name -eq 'TiaMcpServer.exe' }).Count -ne 1 -or
                @($owner.files | Where-Object { $_.name -eq 'appsettings.json' }).Count -ne 1) {
                throw 'Incomplete runtime ownership manifest.'
            }
            foreach ($file in $owner.files) {
                if ($file.name -ne [IO.Path]::GetFileName($file.name) -or
                    (Get-FileHash -LiteralPath (Join-Path $spec.Runtime $file.name) -Algorithm SHA256).Hash -ne $file.hash) {
                    throw 'Owned runtime has changed; refusing automatic replacement/removal.'
                }
            }
            if (-not $task -or -not $rule) { throw 'Incomplete existing installation; refusing automatic repair of unknown components.' }
            Assert-HttpTask $spec $task
            Assert-HttpRule $spec $rule
            Assert-HttpReservation $spec
            if ($DoRemove) {
                if ($task.State -eq 'Running') { throw 'Stop the owned HTTP task manually before removal; installer never interrupts an existing TIA session.' }
                Unregister-ScheduledTask -TaskPath '\' -TaskName $spec.Task -Confirm:$false
                Remove-NetFirewallRule -PolicyStore PersistentStore -Name $spec.Rule
                $null = Invoke-HttpNetsh @('delete', 'urlacl', "url=$($spec.Prefix)")
                Remove-Item -LiteralPath $spec.Base -Recurse -Force
                Ok 'Removed owned HTTP installation.'
                return
            }
            $payload = @(Get-ChildItem -LiteralPath (Split-Path -Parent $Engine.Path) -File | Where-Object {
                $_.Extension -in @('.dll', '.exe') -or $_.Name -eq 'TiaMcpServer.exe.config'
            })
            if ($payload.Count -ne @($owner.files | Where-Object { $_.name -ne 'appsettings.json' }).Count) {
                throw 'Package payload differs. Explicit removal is required before upgrading.'
            }
            foreach ($file in $payload) {
                if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne
                    (Get-FileHash -LiteralPath (Join-Path $spec.Runtime $file.Name) -Algorithm SHA256).Hash) {
                    throw 'Package differs from installed HTTP runtime. Explicit removal is required before upgrading.'
                }
            }
        } else {
            if ($task -or $rule -or @(Get-HttpPortReservations).Count -gt 0) { throw 'Conflicting task, firewall rule or URL reservation; no changes made.' }
            if ($DoRemove) { Ok 'No owned HTTP installation.'; return }
            if (@(Get-NetTCPConnection -State Listen | Where-Object { $_.LocalPort -eq 8765 }).Count -gt 0) {
                throw 'TCP port 8765 is already in use; no changes made.'
            }
        }
        # A disabled profile would make the intended scope ineffective. Fail closed,
        # rather than changing the user's firewall policy or exposing Public networks.
        $profiles = @(Get-NetFirewallProfile -PolicyStore ActiveStore)
        if ($profiles.Count -ne 3 -or @($profiles | Where-Object {
            $_.Enabled -ne $true -or $_.DefaultInboundAction -ne 'Block'
        }).Count -gt 0) {
            throw 'Firewall profiles must already be enabled with default inbound Block. Cannot safely expose HTTP; no firewall profile will be enabled or changed.'
        }
        $createdRoot = $false; $createdUrl = $false; $createdRule = $false; $createdTask = $false; $started = $false
        try {
            if (-not $exists) {
                $acl = New-Object Security.AccessControl.DirectorySecurity
                $acl.SetAccessRuleProtection($true, $false)
                $acl.SetOwner((New-Object Security.Principal.SecurityIdentifier($spec.Sid)))
                foreach ($id in @($spec.Sid, 'S-1-5-18', 'S-1-5-32-544')) {
                    $sid = New-Object Security.Principal.SecurityIdentifier($id)
                    $ace = New-Object Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
                    $acl.AddAccessRule($ace)
                }
                # Atomic private directory creation: never write a secret then tighten ACLs.
                [IO.Directory]::CreateDirectory($spec.Base, $acl) | Out-Null
                $createdRoot = $true
                Assert-PrivateHttpTree $spec
                New-Item -ItemType Directory -Path $spec.Runtime | Out-Null
                $sourceDir = Split-Path -Parent $Engine.Path
                foreach ($file in Get-ChildItem -LiteralPath $sourceDir -File) {
                    if ($file.Extension -in @('.dll', '.exe') -or $file.Name -eq 'TiaMcpServer.exe.config') {
                        Copy-Item -LiteralPath $file.FullName -Destination $spec.Runtime
                    }
                }
                $dependencyInstaller = Join-Path $PSScriptRoot 'installer\InstallOpcUaDependency.ps1'
                if (-not (Test-Path -LiteralPath $dependencyInstaller -PathType Leaf)) {
                    throw 'No se encontró el instalador de la dependencia OPC UA.'
                }
                & (Join-Path $PSHOME 'powershell.exe') -NoProfile -NonInteractive `
                    -ExecutionPolicy Bypass -File $dependencyInstaller `
                    -InstallDir $spec.Base -RuntimeDirectory $spec.Runtime
                if ($LASTEXITCODE -ne 0) {
                    throw 'No se pudo instalar la dependencia OPC UA oficial desde NuGet.'
                }
                $bytes = New-Object byte[] 32
                $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
                try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
                $token = [Convert]::ToBase64String($bytes)
                # Do not copy package credentials or environment-specific defaults.
                $settings = @{
                    tia = @{ majorVersion = $Engine.Version; portalLocation = $PortalLocation }
                    mcp = @{ transport = 'http'; httpPrefix = $spec.Prefix; httpApiKey = $token }
                }
                Write-JsonNoBom -Path $spec.Settings -Object $settings
                Assert-PrivateHttpTree $spec
                $files = @(Get-ChildItem -LiteralPath $spec.Runtime -File | ForEach-Object {
                    @{ name = $_.Name; hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
                })
                Write-JsonNoBom -Path $spec.Marker -Object @{ schema = 1; sid = $spec.Sid; version = $spec.Version; files = $files }
                $null = Invoke-HttpNetsh @('add', 'urlacl', "url=$($spec.Prefix)", "sddl=$($spec.Sddl)")
                $createdUrl = $true
                New-NetFirewallRule -PolicyStore PersistentStore -Name $spec.Rule -DisplayName $spec.Rule -Description $spec.Description `
                    -Direction Inbound -Action Allow -Enabled True -Protocol TCP -LocalPort 8765 `
                    -Profile Domain,Private -RemoteAddress LocalSubnet -EdgeTraversalPolicy Block | Out-Null
                $createdRule = $true
                # Check effective policy too: a GPO may ignore locally installed rules.
                $effectiveRule = Get-NetFirewallRule -PolicyStore ActiveStore -Name $spec.Rule
                Assert-HttpRule $spec $effectiveRule
                $action = New-ScheduledTaskAction -Execute $spec.Exe -Argument $spec.Arguments -WorkingDirectory $spec.Runtime
                $trigger = New-ScheduledTaskTrigger -AtLogOn -User $spec.Sid
                $principal = New-ScheduledTaskPrincipal -UserId $spec.Sid -LogonType Interactive -RunLevel Limited
                $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew `
                    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
                Register-ScheduledTask -TaskPath '\' -TaskName $spec.Task -Action $action -Trigger $trigger `
                    -Principal $principal -Settings $settings -Description $spec.Description | Out-Null
                $createdTask = $true
            } else {
                $token = (Get-Content -LiteralPath $spec.Settings -Raw | ConvertFrom-Json).mcp.httpApiKey
                if ([string]::IsNullOrWhiteSpace($token)) { throw 'Installed token is missing.' }
            }
            Assert-HttpTask $spec (Get-ScheduledTask -TaskPath '\' -TaskName $spec.Task)
            Assert-HttpRule $spec (Get-NetFirewallRule -PolicyStore ActiveStore -Name $spec.Rule)
            Assert-HttpReservation $spec
            if (-not $exists -or $task.State -ne 'Running') {
                if ($exists -and @(Get-NetTCPConnection -State Listen | Where-Object { $_.LocalPort -eq 8765 }).Count -gt 0) {
                    throw 'Port 8765 is occupied while the owned task is stopped.'
                }
                $started = $true
                Start-ScheduledTask -TaskPath '\' -TaskName $spec.Task
            }
            $healthy = $false
            for ($attempt = 0; $attempt -lt 30; $attempt++) {
                try { Assert-HttpHealth $spec $token; $healthy = $true; break }
                catch { Start-Sleep -Seconds 1 }
            }
            if (-not $healthy) { throw 'HTTP process/health/authentication checks failed. Check the installed runtime startup log; no MCP tools were called.' }
            Ok 'HTTP process, health, unauthenticated rejection and bearer authentication verified.'
            Say "  Remote MCP URL: http://$env:COMPUTERNAME`:8765/mcp"
            Say "  Authorization: Bearer $token"
            Warn 'Treat this token as a password. HTTP is not encrypted: use only a trusted LAN or an encrypted tunnel; never forward port 8765 to the internet.'
            Warn 'The endpoint runs only while this Windows user is logged on. Local clients still use stdio; HTTP is pinned to the selected TIA version.'
        } catch {
            $failure = $_
            # Only components created/started in this transaction are rolled back.
            # Never stop any TIA process or a pre-existing running HTTP task.
            try {
                if ($started) {
                    $ownedTask = Get-ScheduledTask -TaskPath '\' -TaskName $spec.Task
                    Assert-HttpTask $spec $ownedTask
                    Stop-ScheduledTask -TaskPath '\' -TaskName $spec.Task
                }
                if ($createdTask) {
                    Assert-HttpTask $spec (Get-ScheduledTask -TaskPath '\' -TaskName $spec.Task)
                    Unregister-ScheduledTask -TaskPath '\' -TaskName $spec.Task -Confirm:$false
                }
                if ($createdRule) {
                    Assert-HttpRule $spec (Get-NetFirewallRule -PolicyStore PersistentStore -Name $spec.Rule)
                    Remove-NetFirewallRule -PolicyStore PersistentStore -Name $spec.Rule
                }
                if ($createdUrl) {
                    Assert-HttpReservation $spec
                    $null = Invoke-HttpNetsh @('delete', 'urlacl', "url=$($spec.Prefix)")
                }
                if ($createdRoot) {
                    Assert-PrivateHttpTree $spec
                    Remove-Item -LiteralPath $spec.Base -Recurse -Force
                }
            } catch { Warn 'Rollback could not safely complete. Owned components were retained for administrator inspection; no foreign components were removed.' }
            throw $failure
        }
    } finally { $mutex.ReleaseMutex(); $mutex.Dispose() }
}

# ── 1. Detección de los TIA Portal instalados ─────────────────────────────────
function Find-TiaPortal {
    $found = @{}
    # a) La variable de entorno tiene prioridad (la forma más explícita de indicarlo en el equipo de un compañero)
    $envLoc = [Environment]::GetEnvironmentVariable('TiaPortalLocation')
    if ($envLoc -and (Test-Path (Join-Path $envLoc 'PublicAPI'))) {
        $ver = Get-ChildItem (Join-Path $envLoc 'PublicAPI') -Directory -ErrorAction SilentlyContinue |
               ForEach-Object { $_.Name } | Where-Object { $_ -match '^V(\d+)$' } |
               ForEach-Object { [int]$Matches[1] } | Sort-Object -Descending | Select-Object -First 1
        if ($ver) { $found[$ver] = $envLoc }
    }
    # b) Directorios raíz de instalación habituales (incluido el disco D: V20 suele instalarse ahí)
    foreach ($root in @("$env:ProgramFiles\Siemens\Automation", "${env:ProgramFiles(x86)}\Siemens\Automation", 'D:\Program Files\Siemens\Automation')) {
        if (-not $root -or -not (Test-Path $root)) { continue }
        Get-ChildItem $root -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^Portal V(\d+)$' } | ForEach-Object {
                $v = [int]($_.Name -replace '^Portal V', '')
                if (-not $found.ContainsKey($v)) { $found[$v] = $_.FullName }
            }
    }
    $found
}

# ── 2. Localizar el exe del motor (elige la compilación que corresponde a la versión de TIA) ──────
function Find-Engine {
    param([string]$Root, [int]$TiaVer)
    if (-not $Root) { return $null }
    # Hay que reconocer las dos formas:
    #   · Árbol de desarrollo local: tools\...\bin-vXX\Release\net48\TiaMcpServer.exe
    #   · Distribución por repositorio/ZIP: runtime\vXX\TiaMcpServer.exe (bin-* no entra en el repositorio, solo runtime)
    # Si solo se reconociera la primera, la «instalación en una línea desde GitHub» no encontraría el motor (comprobado en la práctica).
    $candidates = @(
        @{ v = 18; rel = 'tools/tiaportal-mcp/src/TiaMcpServer/bin-v18/Release/net48/TiaMcpServer.exe' },
        @{ v = 19; rel = 'tools/tiaportal-mcp/src/TiaMcpServer/bin-v19/Release/net48/TiaMcpServer.exe' },
        @{ v = 20; rel = 'tools/tiaportal-mcp/src/TiaMcpServer/bin-v20/Release/net48/TiaMcpServer.exe' },
        @{ v = 21; rel = 'tools/tiaportal-mcp/src/TiaMcpServer/bin/Release/net48/TiaMcpServer.exe' },
        @{ v = 18; rel = 'runtime/v18/TiaMcpServer.exe' },
        @{ v = 19; rel = 'runtime/v19/TiaMcpServer.exe' },
        @{ v = 20; rel = 'runtime/v20/TiaMcpServer.exe' },
        @{ v = 21; rel = 'runtime/v21/TiaMcpServer.exe' }
    )
    foreach ($c in $candidates) {
        if ($TiaVer -gt 0 -and $c.v -ne $TiaVer) { continue }
        $p = Join-Path $Root $c.rel
        if (Test-Path $p) { return [pscustomobject]@{ Path = $p; Version = $c.v } }
    }
    # No devolver nunca una compilación de otra versión: la selección explícita debe fallar cerrada.
    return $null
}

# ── 3. Descargar de GitHub cuando haga falta ───────────────────────────────────
function Get-BundleFromGitHub {
    $dest = Join-Path $env:USERPROFILE ('tia-mcp-' + (Get-Date -Format 'yyyyMMdd'))
    if (Test-Path (Join-Path $dest 'tools\tiaportal-mcp')) { return $dest }
    $zip = Join-Path $env:TEMP 'tia-mcp-master.zip'
    Step "Descargando el paquete desde GitHub"
    Say "     $RepoZip"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $RepoZip -OutFile $zip -UseBasicParsing
    $tmp = Join-Path $env:TEMP ('tia-mcp-unzip-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    Expand-Archive -Path $zip -DestinationPath $tmp -Force
    $inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Move-Item $inner.FullName $dest
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $zip -Force -ErrorAction SilentlyContinue
    Ok "Descomprimido en $dest"
    return $dest
}

# ── 4. Localización de la configuración del cliente ────────────────────────────
function Get-TargetConfig {
    param([string]$Which)
    $home_ = $env:USERPROFILE
    $appdata = $env:APPDATA
    switch ($Which) {
        'workbuddy'    { @{ style = 'mcpServers'; path = (Join-Path $home_ '.workbuddy\mcp.json') } }
        'claude'       { @{ style = 'mcpServers'; path = (Join-Path $appdata 'Claude\claude_desktop_config.json') } }
        'claude-code'  { @{ style = 'mcpServers'; path = (Join-Path $home_ '.claude.json') } }
        'cursor'       { @{ style = 'mcpServers'; path = (Join-Path $home_ '.cursor\mcp.json') } }
        'vscode'       { @{ style = 'servers';    path = (Join-Path $appdata 'Code\User\mcp.json') } }
        default        { $null }
    }
}

# Solo se toca la configuración de una aplicación si «realmente está instalada»: no se crea de la nada un archivo de configuración para una aplicación que no existe
function Test-ClientInstalled {
    param([string]$Which)
    switch ($Which) {
        'workbuddy'   { return (Test-Path (Join-Path $env:USERPROFILE '.workbuddy')) -or
                              (Test-Path (Join-Path $env:APPDATA 'WorkBuddy')) }
        'claude'      { return (Test-Path (Join-Path $env:APPDATA 'Claude')) }
        'cursor'      { return (Test-Path (Join-Path $env:USERPROFILE '.cursor')) }
        'vscode'      { return (Test-Path (Join-Path $env:APPDATA 'Code\User')) }
        default       { return $true }   # claude-code: ~/.claude.json
    }
}

# ── 5. Escribir / eliminar la entrada de configuración (conserva el resto del contenido, con copia previa) ──
function Write-JsonNoBom {
    param([string]$Path, [object]$Object)
    $json = ConvertTo-Json $Object -Depth 20
    [System.IO.File]::WriteAllText($Path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

function Set-McpEntry {
    param([string]$Path, [string]$Style, [string]$Exe, [int]$Ver, [bool]$IsLite, [bool]$DoRemove,
          [bool]$UseLauncher, [string]$LauncherBat, [int]$PinVer, [string]$TiaLocation)

    $dir = Split-Path -Parent $Path
    if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }

    $root = New-Object PSObject
    if (Test-Path $Path) {
        $raw = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
        if ($raw.Trim()) {
            try { $root = $raw | ConvertFrom-Json } catch { Die "La configuración existente no es un JSON válido; corríjala primero: $Path" }
        }
        Copy-Item -LiteralPath $Path -Destination ($Path + '.bak') -Force
    }

    if ($Style -eq 'servers') { $rootKey = 'servers' } else { $rootKey = 'mcpServers' }

    # Atención: PSObject.Properties[$k] devuelve el **envoltorio de la propiedad**, no el objeto de valor.
    # Antes se escribía directamente sobre el envoltorio y la configuración quedaba vacía, mientras que el código de salida seguía siendo 0
    # y las demás entradas permanecían intactas: es el tipo de error más difícil de detectar. Por eso aquí se obtiene .Value de forma explícita.
    $prop = $root.PSObject.Properties[$rootKey]
    if ($null -ne $prop -and $null -ne $prop.Value) {
        $servers = $prop.Value
    } else {
        $servers = New-Object PSObject
        $root | Add-Member -NotePropertyName $rootKey -NotePropertyValue $servers -Force
    }

    if ($DoRemove) {
        if ($null -ne $servers.PSObject.Properties[$ServerKey]) {
            $servers.PSObject.Properties.Remove($ServerKey)
            Write-JsonNoBom -Path $Path -Object $root
            return "eliminado $ServerKey de $Path"
        }
        return "ausente   $ServerKey en $Path"
    }

    $entry = New-Object PSObject
    if ($Style -eq 'servers') { $entry | Add-Member -NotePropertyName 'type' -NotePropertyValue 'stdio' }

    if ($UseLauncher) {
        # Modo lanzador: una sola configuración sirve para cambiar de versión. tia_mcp_launcher.bat lee env.TIA_MCP_VERSION para elegir la compilación
        # y, si no está definida, la detecta automáticamente. Difiere de la escritura directa del installer incluido en el exe, pero es la forma adecuada para equipos con varias versiones.
        $entry | Add-Member -NotePropertyName 'command' -NotePropertyValue 'cmd'
        $entry | Add-Member -NotePropertyName 'args' -NotePropertyValue @('/c', $LauncherBat)
    } else {
        $entry | Add-Member -NotePropertyName 'command' -NotePropertyValue $Exe
        $entry | Add-Member -NotePropertyName 'args' -NotePropertyValue @('--tia-major-version', "$Ver")
    }

    $envObj = New-Object PSObject
    if ($UseLauncher) {
        # Solo se escribe env cuando se «fija la versión de forma explícita»; si no se fija, no se escribe ninguno de los dos valores y el lanzador detecta por sí mismo la versión y la ruta de instalación;
        # de lo contrario se volvería a fijar en la configuración el resultado de la detección, lo contrario del propósito de la detección automática.
        if ($PinVer -gt 0) {
            $envObj | Add-Member -NotePropertyName 'TIA_MCP_VERSION' -NotePropertyValue "$PinVer"
            if ($TiaLocation) { $envObj | Add-Member -NotePropertyName 'TIA_MCP_PORTAL_LOCATION' -NotePropertyValue $TiaLocation }
        }
    }
    if ($IsLite) { $envObj | Add-Member -NotePropertyName 'TIA_MCP_PROFILE' -NotePropertyValue 'lite' }
    if ($envObj.PSObject.Properties.Count -gt 0) { $entry | Add-Member -NotePropertyName 'env' -NotePropertyValue $envObj }

    $had = $null -ne $servers.PSObject.Properties[$ServerKey]
    # PS 5.1 no admite asignaciones como `$obj.PSObject.Properties['k'] = $v` (da el error «no se puede indexar
    # PSMemberInfoIntegratingCollection»). Add-Member -Force es la forma fiable: si existe, la sobrescribe.
    # Además: la escritura debe ser sin BOM, igual que el installer incluido en el exe (File.WriteAllText).
    $servers | Add-Member -NotePropertyName $ServerKey -NotePropertyValue $entry -Force
    Write-JsonNoBom -Path $Path -Object $root
    return ("$(if ($had) { 'actualizado' } else { 'escrito    ' }) $ServerKey -> $Path")
}

# ── Flujo principal ─────────────────────────────────────────────────────────────
Step 'Detectando instalaciones de TIA Portal'
$tia = Find-TiaPortal
if ($tia.Count -eq 0) {
    Die @"
No se encontró TIA Portal. Instale primero V18/V19/V20/V21 (con la opción Openness) o defina la variable de entorno que apunte al directorio de instalación:
  setx TiaPortalLocation "C:\Program Files\Siemens\Automation\Portal V18"
"@
}
$supported = @($tia.Keys | Where-Object { $_ -ge 18 } | Sort-Object)
$tooOld   = @($tia.Keys | Where-Object { $_ -lt 18 }  | Sort-Object)
foreach ($k in ($tia.Keys | Sort-Object)) {
    if ($k -lt 18) { Warn "V$k  $($tia[$k])  (inferior a V18, no compatible con este MCP; solo informativo)" }
    else { Ok "V$k  $($tia[$k])" }
}
if ($supported.Count -eq 0) {
    Die "Solo se encontró V$($tooOld -join '/V'); este MCP necesita **V18 o superior** (V16/V17 no tienen la vía Openness)."
}

# ── Versión: detección → confirmación del usuario → elección del usuario (sin preselección, sin adivinar por el usuario) ──
function Show-Detected {
    Say ''
    Say '  TIA Portal detectado:'
    foreach ($k in ($tia.Keys | Sort-Object)) {
        if ($k -ge 18) { Say ("    V{0,-2}  {1}   [disponible]" -f $k, $tia[$k]) }
        else           { Say ("    V{0,-2}  {1}   [inferior a V18, no compatible con este MCP]" -f $k, $tia[$k]) }
    }
    Say ''
}

$choice = $null      # @{ Mode = 'pin'|'auto'; Ver = n }

if ($TiaMajorVersion -gt 0) {
    if (-not $tia.ContainsKey($TiaMajorVersion)) {
        Die "Se indicó V$TiaMajorVersion, pero en este equipo está instalado V$((($tia.Keys) | Sort-Object) -join '/V')"
    }
    $choice = @{ Mode = 'pin'; Ver = $TiaMajorVersion }
} elseif ($FollowOpenTia) {
    $choice = @{ Mode = 'auto'; Ver = 0 }
} elseif (-not $Remove) {
    $interactive = (-not $NonInteractive) -and (-not [Console]::IsInputRedirected)
    if (-not $interactive) {
        Die @"
Ejecución no interactiva sin versión indicada: este script no adivinará por usted.
Añada uno de los parámetros siguientes y vuelva a ejecutar:
  -TiaMajorVersion 18|19|20|21 fija esa versión
  -FollowOpenTia               sigue el TIA que tenga abierto en ese momento (sin fijar versión)
Disponible en este equipo: V$($supported -join ' / V')
"@
    }

    Show-Detected
    $ok = Read-Host '  ¿Es correcta la detección anterior? [S/n]'
    if ($ok -match '^[nN]') {
        Say ''
        Say '  Indique a este script el directorio de instalación correcto, reabra el terminal y vuelva a ejecutarlo:'
        Say '    setx TiaPortalLocation "D:/Siemens/Automation/Portal V20"'
        Say '  (la ruta debe apuntar al nivel que contiene PublicAPI, normalmente ...\Siemens\Automation\Portal VXX)'
        exit 3
    }

    $menu = @($supported)
    Say ''
    Say '  ¿Con qué versión va a trabajar?'
    for ($i = 0; $i -lt $menu.Count; $i++) {
        Say ("    [{0}] V{1}" -f ($i + 1), $menu[$i])
    }
    $autoIdx = $menu.Count + 1
    Say ("    [{0}] Seguir el TIA abierto en ese momento (sin fijar versión; no hará falta volver a ejecutar para cambiar de versión)" -f $autoIdx)
    $sel = Read-Host ("  Introduzca el número [Intro = 1 por defecto = V{0}]" -f $menu[0])
    if ([string]::IsNullOrWhiteSpace($sel)) { $sel = '1' }
    $n = 0
    if (-not [int]::TryParse($sel, [ref]$n) -or $n -lt 1 -or $n -gt $autoIdx) {
        Die "Número no válido: $sel (opciones: 1..$autoIdx)"
    }
    if ($n -eq $autoIdx) { $choice = @{ Mode = 'auto'; Ver = 0 } }
    else { $choice = @{ Mode = 'pin'; Ver = $menu[$n - 1] } }
}

if ($Remove -and -not $choice) { $choice = @{ Mode = 'auto'; Ver = 0 } }   # Desinstalar no requiere elegir versión

if ($choice.Mode -eq 'pin') {
    $tiaVer = $choice.Ver
    Ok "Versión: fijada en V$tiaVer"
} else {
    $tiaVer = ($supported | Sort-Object -Descending)[0]
    Ok 'Versión: sigue el TIA abierto en ese momento (sin fijar versión)'
    if ($supported.Count -gt 1) {
        Say '     ⚠ Si no hay un TIA abierto, el lanzador recurre a V18; si usa sobre todo otra versión, se recomienda volver a ejecutar indicándola'
    }
}
$tiaLocation = if ($tia.ContainsKey($tiaVer)) { $tia[$tiaVer] } else { '' }
if (-not $Remove -and $choice.Mode -eq 'auto' -and $supported.Count -gt 1) {
    Die 'The HTTP endpoint must be pinned to one version. With multiple TIA versions installed, specify -TiaMajorVersion explicitly; no TIA process will be inspected or attached.'
}

Step 'Localizando el exe del motor'
$root = $null
foreach ($cand in @($Source, $PSScriptRoot, (Split-Path -Parent $MyInvocation.MyCommand.Path))) {
    if ($cand -and (Test-Path (Join-Path $cand 'tools\tiaportal-mcp'))) { $root = (Resolve-Path $cand).Path; break }
}
if (-not $root -and -not $DryRun) { $root = Get-BundleFromGitHub }
$engine = if ($root) { Find-Engine -Root $root -TiaVer $tiaVer } else { $null }
if (-not $engine) {
    if ($DryRun) { Warn 'No se encontró el exe del motor (DryRun no descarga). En la ejecución real se obtendrá automáticamente de GitHub.' }
    else { Die "No se encontró el exe del motor. Directorio raíz: $root" }
} else {
    Ok "$($engine.Path)  (compilación V$($engine.Version))"
}

if (-not $DryRun -and -not $Remove -and $engine) {
    $dependencyInstaller = Join-Path $root 'installer\InstallOpcUaDependency.ps1'
    if (-not (Test-Path -LiteralPath $dependencyInstaller -PathType Leaf)) {
        Die 'No se encontró el instalador de la dependencia OPC UA.'
    }
    Step 'Instalando la dependencia OPC UA verificada desde NuGet'
    & (Join-Path $PSHOME 'powershell.exe') -NoProfile -NonInteractive `
        -ExecutionPolicy Bypass -File $dependencyInstaller `
        -InstallDir $root -RuntimeDirectory (Split-Path -Parent $engine.Path)
    if ($LASTEXITCODE -ne 0) {
        Die 'No se pudo instalar la dependencia OPC UA oficial desde NuGet; no se modificó la configuración MCP.'
    }
    Ok 'Dependencia OPC UA instalada y verificada.'
}

# Lanzador (la forma correcta en equipos con varias versiones: una sola configuración para cambiar de versión)
$launcherBat = $null
if ($root) {
    # Se usan barras normales: Windows también las acepta y ninguna regla de escape las altera
    $cand = Join-Path $root 'tools/tiaportal-mcp/tia_mcp_launcher.bat'
    if (Test-Path $cand) { $launcherBat = (Resolve-Path $cand).Path }
}
$useLauncher = (-not $Direct) -and $launcherBat
if ($Direct) {
    Write-Host '  Modo: conexión directa al exe (-Direct, la configuración queda bloqueada a esta compilación)' -ForegroundColor DarkGray
} elseif ($launcherBat) {
    Ok "Lanzador: $launcherBat"
    if ($choice.Mode -eq 'pin') { Say "     Versión: fijada en V$($choice.Ver) (env.TIA_MCP_VERSION)" }
    else { Say '     Versión: sin fijar; el lanzador la detecta automáticamente según el TIA abierto en ese momento' }
} else {
    Warn 'El paquete no contiene tia_mcp_launcher.bat; se vuelve al modo de conexión directa al exe'
}

Step 'Clientes de destino'
$targets = @()
if ($ConfigPath) {
    $style = if ($PSCmdlet.ParameterName -contains 'ConfigPath' -and $ConfigPath -match 'Code') { 'servers' } else { 'mcpServers' }
    $targets = @(@{ name = (Split-Path -Leaf $ConfigPath); style = $style; path = $ConfigPath })
} elseif ($Client -eq 'all') {
    foreach ($c in @('workbuddy', 'claude', 'cursor', 'vscode', 'claude-code')) {
        if (Test-ClientInstalled $c) {
            $t = Get-TargetConfig $c
            if ($t) { $targets += @{ name = $c; style = $t.style; path = $t.path } }
        }
    }
    if ($targets.Count -eq 0) {
        Warn 'No se detectó ningún cliente instalado; solo se procesará WorkBuddy.'
        $t = Get-TargetConfig 'workbuddy'
        $targets = @(@{ name = 'workbuddy'; style = $t.style; path = $t.path })
    }
} else {
    $t = Get-TargetConfig $Client
    if (-not $t) { Die "Cliente desconocido: $Client" }
    $targets = @(@{ name = $Client; style = $t.style; path = $t.path })
}
foreach ($t in $targets) { Say ("  {0,-12} {1}" -f $t.name, $t.path) }

# Validate client JSON before creating the endpoint. No local client is converted to HTTP.
if (-not $DryRun) {
    foreach ($t in $targets) {
        if (Test-Path -LiteralPath $t.path) {
            $raw = Get-Content -LiteralPath $t.path -Raw -Encoding UTF8
            if ($raw.Trim()) { $null = $raw | ConvertFrom-Json }
        }
    }
}
Step 'Authenticated HTTP endpoint (local client entries remain stdio)'
Install-HttpEndpoint -Engine $engine -PortalLocation $tiaLocation -DoRemove $Remove.IsPresent -PlanOnly $DryRun.IsPresent

Step $(if ($Remove) { 'Eliminando la configuración' } else { 'Escribiendo la configuración' })
if ($DryRun) {
    foreach ($t in $targets) { Warn "[DryRun] Se modificaría: $($t.path)" }
} elseif (-not $engine) {
    Die 'No hay exe del motor; no se puede escribir la configuración'
} else {
    foreach ($t in $targets) {
        try { Ok (Set-McpEntry -Path $t.path -Style $t.style -Exe $engine.Path -Ver $engine.Version -IsLite $Lite.IsPresent -DoRemove $Remove.IsPresent -UseLauncher ([bool]$useLauncher) -LauncherBat $launcherBat -PinVer $choice.Ver -TiaLocation $tiaLocation) }
        catch { Warn "Error al escribir $($t.name): $($_.Exception.Message)" }
    }
}

if (-not $Remove -and -not $DryRun -and $engine) {
    # Health/authentication above are deliberately used instead of doctor (which can
    # repair machine configuration) or any MCP call that could attach to TIA.
    Step 'Cierre'
    Say '  1) Reinicie el cliente de IA (la configuración se lee al arrancar)'
    Say '  2) Pídale que llame a Bootstrap de tia-portal para verificar la conectividad'
    if ($useLauncher) { Say '  Para cambiar de versión de TIA: modifique env.TIA_MCP_VERSION en la configuración (18 / 19 / 20 / 21) o elimine esa línea para que se detecte automáticamente' }
    else { Say '  Para cambiar de versión de TIA: vuelva a ejecutar este script añadiendo -TiaMajorVersion 18, 19, 20 o 21' }
    Say '  También puede ejecutar switch-version.ps1 en cualquier momento: lista las versiones del equipo para que elija'
    Say ('  3) Si hay problemas, ejecute primero: ' + $engine.Path + ' doctor')
}

if ($DryRun) { Say "`nTerminado. (DryRun: no se escribió ningún archivo)" -ForegroundColor Green } else { Say "`nTerminado." -ForegroundColor Green }
