# summary: Reserva de forma segura la URL HTTP local requerida por TIA Portal MCP
# kind: script
# when: Durante la instalación y desinstalación de TIA Portal MCP
# env: none
# Solo reserva el prefijo loopback de MCP en HTTP.sys; no configura el Firewall.
[CmdletBinding()]
param([switch]$Remove)

$ErrorActionPreference = 'Stop'
$url = 'http://127.0.0.1:8765/'
$markerPath = 'HKLM:\SOFTWARE\TiaPortalMcpInstaller\Loopback'

function Get-ReservationSddl {
    $output = @(& "$env:SystemRoot\System32\netsh.exe" http show urlacl "url=$url" 2>&1)
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo inspeccionar la reserva URL loopback.' }
    $text = $output -join "`n"
    if ($text.IndexOf($url, [StringComparison]::OrdinalIgnoreCase) -lt 0) { return $null }
    $matches = [regex]::Matches($text, '(?im)^\s*SDDL:\s*(\S+)\s*$')
    if ($matches.Count -ne 1) { throw 'No se pudo identificar la reserva URL loopback de forma inequívoca.' }
    return $matches[0].Groups[1].Value
}

$sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$expectedSddl = "D:(A;;GX;;;$sid)"

try {
    $existing = Get-ReservationSddl
    if ($Remove) {
        if (-not (Test-Path -LiteralPath $markerPath)) { exit 0 }
        $marker = Get-ItemProperty -LiteralPath $markerPath -ErrorAction Stop
        if ($marker.Url -ne $url -or $marker.Sid -ne $sid) {
            throw 'El marcador de propiedad de la reserva loopback no coincide; no se elimina.'
        }
        if ($null -ne $existing) {
            if ($existing -ne $expectedSddl) {
                throw 'El descriptor de la reserva loopback cambió; no se elimina.'
            }
            & "$env:SystemRoot\System32\netsh.exe" http delete urlacl "url=$url" | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'No se pudo eliminar la reserva URL loopback propia.' }
        }
        Remove-Item -LiteralPath $markerPath -Force
        exit 0
    }

    if ($null -ne $existing) {
        if ($existing -ne $expectedSddl) {
            throw 'La URL loopback ya está reservada con permisos distintos; no se modifica.'
        }
        # A matching pre-existing reservation is usable but is not claimed for uninstall.
        exit 0
    }

    & "$env:SystemRoot\System32\netsh.exe" http add urlacl "url=$url" "sddl=$expectedSddl" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo crear la reserva URL loopback.' }
    if ((Get-ReservationSddl) -ne $expectedSddl) {
        & "$env:SystemRoot\System32\netsh.exe" http delete urlacl "url=$url" | Out-Null
        throw 'El descriptor de la reserva URL loopback creada no coincide.'
    }
    New-Item -Path $markerPath -Force | Out-Null
    New-ItemProperty -Path $markerPath -Name Url -Value $url -PropertyType String -Force | Out-Null
    New-ItemProperty -Path $markerPath -Name Sid -Value $sid -PropertyType String -Force | Out-Null
    exit 0
} catch {
    Write-Error "No se pudo configurar la reserva URL loopback: $_"
    exit 1
}
