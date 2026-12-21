# SUMMARY: Parse and exercise installer helpers offline without provisioning Windows components
# WHEN: After installer edits; run powershell -NoProfile -File scripts/tests/Test-InstallerHttp.ps1
# ENV: none
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$functions = @(
    'Say', 'Warn', 'Write-JsonNoBom', 'Set-McpEntry', 'Install-HttpEndpoint',
    'Assert-HttpTask', 'Assert-HttpRule', 'Assert-HttpHealth',
    'Get-HttpPortReservations', 'Assert-HttpReservation'
)
foreach ($file in @('install-mcp.ps1', 'bootstrap.ps1')) {
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $repo $file), [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw "$file parse errors: $($errors | Out-String)" }
    if ($file -eq 'install-mcp.ps1') {
        # Import functions only, NEVER execute the installer's main body/preflight.
        foreach ($node in $ast.FindAll({
            param($n)
            $n -is [Management.Automation.Language.FunctionDefinitionAst]
        }, $true)) {
            if ($node.Name -in $functions) { . ([scriptblock]::Create($node.Extent.Text)) }
        }
    }
}
$script:checks = 0
function Check { param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw $Message }
    $script:checks++
}
function Must-Fail { param([scriptblock]$Action, [string]$Message)
    $failed = $false
    try { & $Action } catch { $failed = $true }
    Check $failed $Message
}

# Any accidental OS provisioning from PlanOnly fails rather than touching the host.
function Get-HttpInstallSpec { throw 'DryRun attempted OS provisioning' }
Install-HttpEndpoint -Engine $null -PortalLocation '' -DoRemove $false -PlanOnly $true
Install-HttpEndpoint -Engine $null -PortalLocation '' -DoRemove $true -PlanOnly $true
$script:checks += 2

$spec = @{
    Sid = 'S-1-5-21-1-2-3-1001'; Exe = 'C:\private\runtime\TiaMcpServer.exe'
    Runtime = 'C:\private\runtime'; Arguments = '--tia-major-version 19 --transport http --http-prefix http://+:8765/'
    Description = 'owned-test-description'; Prefix = 'http://+:8765/'
    Sddl = 'D:(A;;GX;;;S-1-5-21-1-2-3-1001)'
}
$task = [pscustomobject]@{
    Description = $spec.Description
    Actions = @([pscustomobject]@{ Execute = $spec.Exe; Arguments = $spec.Arguments; WorkingDirectory = $spec.Runtime })
    Principal = [pscustomobject]@{ UserId = $spec.Sid; LogonType = 'Interactive'; RunLevel = 'Limited' }
    Settings = [pscustomobject]@{ MultipleInstances = 'IgnoreNew'; ExecutionTimeLimit = 'PT0S' }
    Triggers = @([pscustomobject]@{ CimClass = [pscustomobject]@{ CimClassName = 'MSFT_TaskLogonTrigger' }; UserId = $spec.Sid })
}
Assert-HttpTask $spec $task
$script:checks++
$task.Actions[0].Execute = 'C:\foreign.exe'
Must-Fail { Assert-HttpTask $spec $task } 'Foreign task action accepted'
$task.Actions[0].Execute = $spec.Exe
$task.Principal.RunLevel = 'Highest'
Must-Fail { Assert-HttpTask $spec $task } 'Elevated task accepted'

function Get-NetFirewallPortFilter { [pscustomobject]@{ Protocol = 'TCP'; LocalPort = '8765' } }
function Get-NetFirewallAddressFilter { [pscustomobject]@{ RemoteAddress = 'LocalSubnet' } }
$rule = [pscustomobject]@{
    Description = $spec.Description; Direction = 'Inbound'; Action = 'Allow'
    Enabled = 'True'; Profile = 'Domain, Private'; EdgeTraversalPolicy = 'Block'
}
Assert-HttpRule $spec $rule
$script:checks++
$rule.Profile = 'Public'
Must-Fail { Assert-HttpRule $spec $rule } 'Public firewall rule accepted'
$rule.Profile = 'Domain, Private'
function Get-NetFirewallAddressFilter { [pscustomobject]@{ RemoteAddress = 'Any' } }
Must-Fail { Assert-HttpRule $spec $rule } 'Unrestricted remote addresses accepted'

$script:reservationSddl = $spec.Sddl
function Invoke-HttpNetsh { "HTTP://+:8765/`nSDDL: $script:reservationSddl" }
Assert-HttpReservation $spec
$script:checks++
$script:reservationSddl += '(A;;GX;;;WD)'
Must-Fail { Assert-HttpReservation $spec } 'URL ACL with an extra principal accepted'
function Invoke-HttpNetsh { "HTTP://+:8765/`nHTTP://localhost:8765/foreign/`nSDDL: $($spec.Sddl)" }
Must-Fail { Assert-HttpReservation $spec } 'Conflicting URL reservation accepted'

function Get-CimInstance {
    [pscustomobject]@{ ExecutablePath = $spec.Exe; CommandLine = "`"$($spec.Exe)`" $($spec.Arguments)" }
}
function Get-NetTCPConnection { [pscustomobject]@{ LocalPort = 8765; OwningProcess = 4 } }
function Invoke-HttpNetsh { 'HTTP://+:8765/' }
$script:authDisabled = $false
function Get-HttpStatus {
    param($Path, $Token)
    if ($Path -eq '/mcp/health') { return @{ Status = 200; Body = '{"server":"TIA Portal MCP","transport":"http","build":"0.0.2.0"}' } }
    if ($script:authDisabled -or $Token -eq 'test-token') { return @{ Status = 405 } }
    return @{ Status = 401 }
}
Assert-HttpHealth $spec 'test-token'
$script:checks++
$script:authDisabled = $true
Must-Fail { Assert-HttpHealth $spec 'test-token' } 'Unauthenticated endpoint accepted'
function Get-CimInstance { @() }
Must-Fail { Assert-HttpHealth $spec 'test-token' } 'Missing installed process accepted'

# The only disk writes are disposable client fixtures under this test's assigned path.
$fixture = Join-Path $PSScriptRoot ('.installer-fixture-' + [guid]::NewGuid().ToString('N'))
$ServerKey = 'tia-portal'
try {
    New-Item -ItemType Directory -Path $fixture | Out-Null
    $config = Join-Path $fixture 'mcp.json'
    Write-JsonNoBom $config @{ servers = @{ other = @{ command = 'keep-me' } }; unrelated = 42 }
    $null = Set-McpEntry -Path $config -Style servers -Exe 'C:\package\TiaMcpServer.exe' -Ver 19 `
        -IsLite $false -DoRemove $false -UseLauncher $false -LauncherBat '' -PinVer 19 -TiaLocation ''
    $json = Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
    Check ($json.servers.'tia-portal'.type -eq 'stdio') 'Local client no longer uses stdio'
    Check ($json.servers.'tia-portal'.command -eq 'C:\package\TiaMcpServer.exe') 'Local client points to private HTTP runtime'
    Check (($json.servers.'tia-portal'.args -join ' ') -eq '--tia-major-version 19') 'Unexpected local transport arguments'
    Check ($json.servers.other.command -eq 'keep-me' -and $json.unrelated -eq 42) 'Unrelated config lost'
    Check (Test-Path -LiteralPath ($config + '.bak')) 'Client backup missing'
    $null = Set-McpEntry -Path $config -Style servers -Exe '' -Ver 19 -IsLite $false `
        -DoRemove $true -UseLauncher $false -LauncherBat '' -PinVer 19 -TiaLocation ''
    $json = Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
    Check ($null -eq $json.servers.'tia-portal' -and $json.servers.other.command -eq 'keep-me') 'Client removal changed unrelated entries'

    # Exercise BOTH complete DryRun entry points in child processes. Fake TIA
    # detection is just an empty directory; no engine is executed or attached.
    $fakePortal = Join-Path $fixture 'Portal V19'
    New-Item -ItemType Directory -Path (Join-Path $fakePortal 'PublicAPI/V19') -Force | Out-Null
    $oldPortal = $env:TiaPortalLocation
    $oldHome = $env:USERPROFILE
    $oldAppData = $env:APPDATA
    $oldLocal = $env:LOCALAPPDATA
    try {
        $env:TiaPortalLocation = $fakePortal
        $env:USERPROFILE = $fixture
        $env:APPDATA = $fixture
        $env:LOCALAPPDATA = $fixture
        $hostExe = Join-Path $PSHOME 'powershell.exe'
        if (-not (Test-Path -LiteralPath $hostExe)) { $hostExe = Join-Path $PSHOME 'pwsh' }
        $before = @(Get-ChildItem -LiteralPath $fixture -Recurse -Force | ForEach-Object { $_.FullName }) -join "`n"
        $beforeHash = (Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash
        & $hostExe -NoProfile -File (Join-Path $repo 'install-mcp.ps1') -DryRun -TiaMajorVersion 19 `
            -Source $repo -ConfigPath $config
        Check ($LASTEXITCODE -eq 0) 'Installer DryRun failed'
        & $hostExe -NoProfile -File (Join-Path $repo 'bootstrap.ps1') -DryRun -Version 19 -Source $repo
        Check ($LASTEXITCODE -eq 0) 'Bootstrap DryRun failed'
        $after = @(Get-ChildItem -LiteralPath $fixture -Recurse -Force | ForEach-Object { $_.FullName }) -join "`n"
        Check ($before -eq $after) 'DryRun created/deleted files or directories'
        Check ((Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash -eq $beforeHash) 'DryRun changed client config'
    } finally {
        $env:TiaPortalLocation = $oldPortal
        $env:USERPROFILE = $oldHome
        $env:APPDATA = $oldAppData
        $env:LOCALAPPDATA = $oldLocal
    }
} finally {
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}
Write-Host "PASS: $script:checks installer helper/parse checks. No Windows task, URL ACL, firewall, server or TIA operation was invoked."
