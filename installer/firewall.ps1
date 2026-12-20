# Firewall changes are machine-wide and may interrupt remote administration.
# Profile changes intentionally persist on uninstall. Only our named rules are removed.
[CmdletBinding()]
param(
    [string]$InstallDir,
    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
$names = @('TiaPortalMcp-TCP8765')
$url = 'http://+:8765/'
$markerPath = 'HKLM:\SOFTWARE\TiaPortalMcpInstaller\Network'
$createdUrl = $false
$createdRule = $false
$expectedSddl = $null
$ruleDescription = $null

function Get-ReservationDescriptor {
    $output = @(& "$env:SystemRoot\System32\netsh.exe" http show urlacl "url=$url" 2>&1)
    if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect the URL reservation.' }
    $text = $output -join "`n"
    if ($text.IndexOf($url, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw 'URL reservation was not found or the inspection output was ambiguous.'
    }
    $matches = [regex]::Matches($text, '(?im)^\s*SDDL:\s*(\S+)\s*$')
    if ($matches.Count -ne 1) { throw 'Cannot identify exactly one URL security descriptor.' }
    return $matches[0].Groups[1].Value
}

function Test-DescriptorMatches([string]$actual, [string]$expected) {
    $a = New-Object System.Security.AccessControl.RawSecurityDescriptor($actual)
    $b = New-Object System.Security.AccessControl.RawSecurityDescriptor($expected)
    $ab = New-Object byte[] $a.BinaryLength
    $bb = New-Object byte[] $b.BinaryLength
    $a.GetBinaryForm($ab, 0)
    $b.GetBinaryForm($bb, 0)
    return [Convert]::ToBase64String($ab) -ceq [Convert]::ToBase64String($bb)
}

function Remove-ExactReservation([string]$descriptor) {
    if (-not (Test-DescriptorMatches (Get-ReservationDescriptor) $descriptor)) {
        throw 'URL reservation has changed; refusing to remove it.'
    }
    & "$env:SystemRoot\System32\netsh.exe" http delete urlacl "url=$url" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'URL reservation removal failed.' }
}

function Get-OwnedRule([string]$description) {
    $rule = Get-NetFirewallRule -Name $names[0] -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    if ($null -eq $rule) { return $null }
    if ($rule.Description -cne $description -or
        $rule.Direction.ToString() -ne 'Inbound' -or
        $rule.Action.ToString() -ne 'Allow' -or
        $rule.Enabled.ToString() -ne 'True' -or
        $rule.EdgeTraversalPolicy.ToString() -ne 'Block' -or
        ((@($rule.Profile -split ',\s*' | Sort-Object) -join ',')) -cne 'Domain,Private') {
        throw 'Firewall rule no longer matches the recorded installer-owned rule; refusing to remove or overwrite it.'
    }
    $port = $rule | Get-NetFirewallPortFilter -ErrorAction Stop
    $address = $rule | Get-NetFirewallAddressFilter -ErrorAction Stop
    if ($port.Protocol.ToString() -ne 'TCP' -or
        "$($port.LocalPort)" -ne '8765' -or
        "$($address.RemoteAddress)" -ne 'LocalSubnet') {
        throw 'Firewall rule filters changed; refusing to remove or overwrite it.'
    }
    return $rule
}

function Remove-OwnedRules([string]$description) {
    $rule = Get-OwnedRule $description
    if ($null -ne $rule) { $rule | Remove-NetFirewallRule -ErrorAction Stop }
}

try {
    Import-Module NetSecurity -ErrorAction Stop
    if ($Remove) {
        if (Test-Path -LiteralPath $markerPath) {
            $marker = Get-ItemProperty -LiteralPath $markerPath
            if ($marker.Url -cne $url -or $marker.Sid -notmatch '^S-1-5-21-(\d+-){3}\d+$') {
                throw 'Invalid ownership marker; refusing to remove network configuration.'
            }
            $ownedSddl = "D:(A;;GX;;;$($marker.Sid))"
            $ownedRuleDescription = "TIA MCP installer-owned rule; owner=$($marker.Sid); marker=$($marker.RuleMarker)"
            # Validate both components before mutating either, so an administrator-
            # modified rule or URL reservation is left untouched for inspection.
            $null = Get-OwnedRule $ownedRuleDescription
            if (-not (Test-DescriptorMatches (Get-ReservationDescriptor) $ownedSddl)) {
                throw 'URL reservation has changed; refusing to remove network configuration.'
            }
            Remove-ExactReservation $ownedSddl
            Remove-OwnedRules $ownedRuleDescription
            Remove-Item -LiteralPath $markerPath -Force
        }
        exit 0
    }
    if (-not $InstallDir -or -not [IO.Path]::IsPathRooted($InstallDir)) {
        throw 'A fully qualified installation directory is required.'
    }
    foreach ($version in 18, 19, 20, 21) {
        $path = Join-Path $InstallDir "runtime\v$version\TiaMcpServer.exe"
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Missing engine: $path"
        }
    }

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $sid = $identity.User.Value
    if ($sid -notmatch '^S-1-5-21-(\d+-){3}\d+$') {
        throw 'The elevated account is not an individual local or domain user SID.'
    }
    $expectedSddl = "D:(A;;GX;;;$sid)"
    if (Test-Path -LiteralPath $markerPath) {
        throw 'An existing installation ownership marker was found; refusing to replace it.'
    }
    if (Get-NetFirewallRule -Name $names[0] -PolicyStore PersistentStore -ErrorAction SilentlyContinue) {
        throw 'An existing rule with the installer rule name was found; refusing to replace it.'
    }
    # Inspect the complete list first. Never adopt or replace an existing URL ACL,
    # even if it happens to contain the same SID. netsh add also fails on races.
    $reservations = @(& "$env:SystemRoot\System32\netsh.exe" http show urlacl 2>&1)
    if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect existing URL reservations.' }
    if (($reservations -join "`n").IndexOf($url, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw 'The requested URL is already reserved; ownership is ambiguous.'
    }
    $ruleMarker = [Guid]::NewGuid().ToString('N')
    $ruleDescription = "TIA MCP installer-owned rule; owner=$sid; marker=$ruleMarker"
    & "$env:SystemRoot\System32\netsh.exe" http add urlacl "url=$url" "sddl=$expectedSddl" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'URL reservation creation failed.' }
    $createdUrl = $true
    if (-not (Test-DescriptorMatches (Get-ReservationDescriptor) $expectedSddl)) {
        throw 'Created URL reservation descriptor did not match.'
    }
    New-Item -Path $markerPath -Force | Out-Null
    New-ItemProperty -Path $markerPath -Name Url -Value $url -PropertyType String -Force | Out-Null
    New-ItemProperty -Path $markerPath -Name Sid -Value $sid -PropertyType String -Force | Out-Null
    New-ItemProperty -Path $markerPath -Name RuleMarker -Value $ruleMarker -PropertyType String -Force | Out-Null

    Set-NetFirewallProfile -Profile Domain,Private,Public -Enabled True -DefaultInboundAction Block -ErrorAction Stop
    foreach ($profile in 'Domain', 'Private', 'Public') {
        $effective = Get-NetFirewallProfile -Name $profile -PolicyStore ActiveStore -ErrorAction Stop
        if ($effective.Enabled.ToString() -ne 'True' -or
            $effective.DefaultInboundAction.ToString() -ne 'Block') {
            throw "Effective $profile firewall settings are not enabled with inbound Block. Managed policy may override local settings."
        }
    }
    # Launcher runs a copy in a per-user temporary directory; no stable program
    # path exists. This rule therefore applies to ANY program using this port.
    New-NetFirewallRule -Name $names[0] -DisplayName 'TIA Portal MCP (TCP 8765)' -Description $ruleDescription `
        -PolicyStore PersistentStore -Direction Inbound -Action Allow -Enabled True `
        -Profile Domain,Private -Protocol TCP -LocalPort 8765 -RemoteAddress LocalSubnet `
        -EdgeTraversalPolicy Block -ErrorAction Stop | Out-Null
    $createdRule = $true
    exit 0
} catch {
    Write-Error "Firewall operation failed: $_" -ErrorAction Continue
    if (-not $Remove) {
        if ($createdRule) {
            try { Remove-OwnedRules $ruleDescription } catch { Write-Error "Rule cleanup failed: $_" -ErrorAction Continue }
        }
        if ($createdUrl) {
            try {
                Remove-ExactReservation $expectedSddl
                if (Test-Path -LiteralPath $markerPath) { Remove-Item -LiteralPath $markerPath -Force }
            } catch { Write-Error "URL cleanup failed: $_" -ErrorAction Continue }
        }
    }
    exit 1
}
