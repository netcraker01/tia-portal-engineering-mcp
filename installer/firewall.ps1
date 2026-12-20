# Los cambios del Firewall afectan a todo el equipo y pueden interrumpir la
# administración remota. Los cambios de perfil persisten al desinstalar; solo se
# eliminan las reglas identificadas como propias.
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
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo inspeccionar la reserva URL.' }
    $text = $output -join "`n"
    if ($text.IndexOf($url, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw 'No se encontró la reserva URL o la salida de inspección es ambigua.'
    }
    $matches = [regex]::Matches($text, '(?im)^\s*SDDL:\s*(\S+)\s*$')
    if ($matches.Count -ne 1) { throw 'No se pudo identificar exactamente un descriptor de seguridad URL.' }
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
        throw 'La reserva URL ha cambiado; se rechaza su eliminación.'
    }
    & "$env:SystemRoot\System32\netsh.exe" http delete urlacl "url=$url" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo eliminar la reserva URL.' }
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
        throw 'La regla del Firewall ya no coincide con la regla registrada por el instalador; se rechaza su eliminación o sustitución.'
    }
    $port = $rule | Get-NetFirewallPortFilter -ErrorAction Stop
    $address = $rule | Get-NetFirewallAddressFilter -ErrorAction Stop
    if ($port.Protocol.ToString() -ne 'TCP' -or
        "$($port.LocalPort)" -ne '8765' -or
        "$($address.RemoteAddress)" -ne 'LocalSubnet') {
        throw 'Los filtros de la regla del Firewall cambiaron; se rechaza su eliminación o sustitución.'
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
                throw 'El marcador de propiedad no es válido; se rechaza la eliminación de la configuración de red.'
            }
            $ownedSddl = "D:(A;;GX;;;$($marker.Sid))"
            $ownedRuleDescription = "TIA MCP installer-owned rule; owner=$($marker.Sid); marker=$($marker.RuleMarker)"
            # Validar ambos componentes antes de modificar cualquiera; así, una
            # regla o reserva URL alterada por un administrador queda intacta.
            $null = Get-OwnedRule $ownedRuleDescription
            if (-not (Test-DescriptorMatches (Get-ReservationDescriptor) $ownedSddl)) {
                throw 'La reserva URL ha cambiado; se rechaza la eliminación de la configuración de red.'
            }
            Remove-ExactReservation $ownedSddl
            Remove-OwnedRules $ownedRuleDescription
            Remove-Item -LiteralPath $markerPath -Force
        }
        exit 0
    }
    if (-not $InstallDir -or -not [IO.Path]::IsPathRooted($InstallDir)) {
        throw 'Se requiere una ruta completa del directorio de instalación.'
    }
    foreach ($version in 18, 19, 20, 21) {
        $path = Join-Path $InstallDir "runtime\v$version\TiaMcpServer.exe"
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Falta el motor: $path"
        }
    }

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $sid = $identity.User.Value
    if ($sid -notmatch '^S-1-5-21-(\d+-){3}\d+$') {
        throw 'La cuenta elevada no corresponde a un SID de usuario local o de dominio.'
    }
    $expectedSddl = "D:(A;;GX;;;$sid)"
    if (Test-Path -LiteralPath $markerPath) {
        throw 'Se encontró un marcador de propiedad de una instalación existente; se rechaza su sustitución.'
    }
    if (Get-NetFirewallRule -Name $names[0] -PolicyStore PersistentStore -ErrorAction SilentlyContinue) {
        throw 'Ya existe una regla con el nombre del instalador; se rechaza su sustitución.'
    }
    # Inspeccionar primero la lista completa. No adoptar ni sustituir una URL ACL
    # existente, aunque contenga el mismo SID. netsh add también detecta carreras.
    $reservations = @(& "$env:SystemRoot\System32\netsh.exe" http show urlacl 2>&1)
    if ($LASTEXITCODE -ne 0) { throw 'No se pudieron inspeccionar las reservas URL existentes.' }
    if (($reservations -join "`n").IndexOf($url, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw 'La URL solicitada ya está reservada; no se puede determinar la propiedad.'
    }
    $ruleMarker = [Guid]::NewGuid().ToString('N')
    $ruleDescription = "TIA MCP installer-owned rule; owner=$sid; marker=$ruleMarker"
    & "$env:SystemRoot\System32\netsh.exe" http add urlacl "url=$url" "sddl=$expectedSddl" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo crear la reserva URL.' }
    $createdUrl = $true
    if (-not (Test-DescriptorMatches (Get-ReservationDescriptor) $expectedSddl)) {
        throw 'El descriptor de la reserva URL creada no coincide.'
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
            throw "La configuración efectiva del perfil $profile no está habilitada con Bloquear para el tráfico entrante. Una directiva administrada puede estar sustituyendo la configuración local."
        }
    }
    # El lanzador se ejecuta desde una copia en una carpeta temporal por usuario;
    # no existe una ruta de programa estable. La regla se aplica a CUALQUIER proceso
    # que use este puerto.
    New-NetFirewallRule -Name $names[0] -DisplayName 'TIA Portal MCP (TCP 8765)' -Description $ruleDescription `
        -PolicyStore PersistentStore -Direction Inbound -Action Allow -Enabled True `
        -Profile Domain,Private -Protocol TCP -LocalPort 8765 -RemoteAddress LocalSubnet `
        -EdgeTraversalPolicy Block -ErrorAction Stop | Out-Null
    $createdRule = $true
    exit 0
} catch {
    Write-Error "Falló una operación del Firewall: $_" -ErrorAction Continue
    if (-not $Remove) {
        if ($createdRule) {
            try { Remove-OwnedRules $ruleDescription } catch { Write-Error "Falló la limpieza de la regla: $_" -ErrorAction Continue }
        }
        if ($createdUrl) {
            try {
                Remove-ExactReservation $expectedSddl
                if (Test-Path -LiteralPath $markerPath) { Remove-Item -LiteralPath $markerPath -Force }
            } catch { Write-Error "Falló la limpieza de la reserva URL: $_" -ErrorAction Continue }
        }
    }
    exit 1
}
