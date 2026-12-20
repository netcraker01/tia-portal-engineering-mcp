# Detección de instalaciones de TIA Portal para tia_mcp_launcher.bat
#
# POR QUÉ EXISTE
#   El script antiguo solo miraba (1) la variable TIA_MCP_VERSION y (2) un proceso de TIA EN
#   EJECUCIÓN, y luego el lanzador caía en silencio a V18 y a una ruta de instalación fija. En un
#   equipo nuevo (sin TIA en ejecución, V20 instalada en otra unidad) eso producía
#   «ruta de instalación no encontrada» o un motor de versión equivocada. Esta reescritura corrige la detección.
#
# QUÉ CUENTA COMO «INSTALADO» (el disco es la única autoridad)
#   <root>\Portal V<XX>\bin\Siemens.Automation.Portal.exe         <- el propio Portal
#   <root>\Portal V<XX>\PublicAPI\V<XX>\Siemens.Engineering.dll    <- esta instalación sirve Openness para su propia versión
#   AMBOS deben existir, y <XX> debe coincidir con el nombre de la carpeta.
#
# QUÉ NO CUENTA
#   - Carpetas PublicAPI\V<YY>: una instalación de Portal V20 incluye PublicAPI de V17..V20, y una
#     instalación de Portal V18 incluye V15.1..V18. Su presencia no prueba nada sobre los Portal instalados.
#   - HKLM\SOFTWARE\Siemens\Automation\Openness\<ver>: registra esas DLL de cliente incluidas,
#     así que lista versiones que nunca se instalaron y sobrevive a desinstalaciones incompletas.
#     Verificado en un equipo real: el registro mostraba 16/17/18/19/20 mientras el disco solo tenía V18 + V20.
#
# REGLA DE SELECCIÓN (requisito del usuario, 2026-10-28)
#   - exactamente una versión utilizable      -> úsala
#   - un proceso de TIA en ejecución          -> usa su versión/ruta (lo más cercano a la intención del usuario)
#   - TIA_MCP_VERSION definida                -> respétala, pero falla de forma llamativa si no es utilizable
#   - varias versiones utilizables, sin pista -> status=ambiguous, NO ADIVINES
#     (el usuario elige una vez; el instalador/lanzador escribe TIA_MCP_VERSION + TIA_MCP_PORTAL_LOCATION)
#
# MODOS
#   (predeterminado) imprime solo la versión principal, nada si no es resoluble de forma única (contrato heredado)
#   -Full      imprime líneas clave=valor:  STATUS/VER/ROOT/SOURCE/CANDIDATES/UNSUPPORTED
#   -List      imprime JSON: cada instalación detectada con sus indicadores de usabilidad
#
# LA SALIDA ES SOLO ASCII A PROPÓSITO: cmd.exe la lee mediante la página de códigos OEM.

[CmdletBinding()]
param(
    [switch]$Full,
    [switch]$List
)

$ErrorActionPreference = 'Continue'

$scriptDir = $PSScriptRoot
if (-not $scriptDir) { $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path }

function Get-EnumeratedInstall {
    # Walk every FIXED drive; network/removable drives are skipped on purpose (slow / unrelated).
    $results = @()
    $drives = @()
    try {
        $drives = Get-CimInstance Win32_LogicalDisk -Filter "DriveType=3" |
            Select-Object -ExpandProperty DeviceID
    } catch { $drives = @() }
    if (-not $drives -or $drives.Count -eq 0) {
        foreach ($d in (Get-PSDrive -PSProvider FileSystem -ErrorAction SilentlyContinue)) {
            if ($d.Root) { $drives += $d.Root.TrimEnd('\') }
        }
    }

    foreach ($d in $drives) {
        foreach ($base in @('Program Files\Siemens\Automation',
                            'Program Files (x86)\Siemens\Automation',
                            'Siemens\Automation')) {
            $p = Join-Path ($d + '\') $base
            if (-not (Test-Path -LiteralPath $p)) { continue }
            foreach ($dir in (Get-ChildItem -LiteralPath $p -Directory -Filter 'Portal V*' -ErrorAction SilentlyContinue)) {
                $ver = $dir.Name -replace '^Portal V', ''
                if ($ver -notmatch '^\d+(\.\d+)?$') { continue }
                $major = [int]($ver.Split('.')[0])

                $portalExe   = Join-Path $dir.FullName 'bin\Siemens.Automation.Portal.exe'
                $opennessDll = Join-Path $dir.FullName ("PublicAPI\V{0}\Siemens.Engineering.dll" -f $ver)

                $results += [pscustomobject]@{
                    Version       = $major
                    VersionFolder = $ver
                    Root          = $dir.FullName
                    HasPortalExe  = Test-Path -LiteralPath $portalExe
                    HasOpenness   = Test-Path -LiteralPath $opennessDll
                }
            }
        }
    }
    return $results
}

function Get-BuildAvailable {
    param([int]$Version)
    $a = Join-Path $scriptDir ("src\TiaMcpServer\bin-v{0}\Release\net48\TiaMcpServer.exe" -f $Version)
    $b = Join-Path $scriptDir ("..\..\runtime\v{0}\TiaMcpServer.exe" -f $Version)
    return ((Test-Path -LiteralPath $a) -or (Test-Path -LiteralPath $b))
}

function Get-RunningPortal {
    $best = $null
    foreach ($p in (Get-Process -Name 'Siemens.Automation.Portal' -ErrorAction SilentlyContinue)) {
        try {
            $path = $p.Path
            if (-not $path) { continue }
            if ($path -match 'Portal V(\d+)') {
                $v = [int]$matches[1]
                # root = two levels above ...\Portal VXX\bin\Siemens.Automation.Portal.exe
                $root = Split-Path -Parent (Split-Path -Parent $path)
                if (-not $best -or $v -gt $best.Version) {
                    $best = [pscustomobject]@{ Version = $v; Root = $root; Pid = $p.Id }
                }
            }
        } catch { }
    }
    return $best
}

# ---- discover ------------------------------------------------------------------
$install = Get-EnumeratedInstall
$usable = @()
foreach ($i in $install) {
    if ($i.HasPortalExe -and $i.HasOpenness) {
        $usable += [pscustomobject]@{
            Version = $i.Version
            Root    = $i.Root
            Build   = (Get-BuildAvailable -Version $i.Version)
        }
    }
}

# one entry per version; prefer Program Files over (x86), then the shortest path
$byVersion = @{}
foreach ($u in $usable) {
    if (-not $byVersion.ContainsKey($u.Version)) { $byVersion[$u.Version] = $u; continue }
    $cur = $byVersion[$u.Version]
    $curX86 = $cur.Root -match '\(x86\)'
    $newX86 = $u.Root -match '\(x86\)'
    if ($curX86 -and -not $newX86) { $byVersion[$u.Version] = $u }
    elseif ($curX86 -eq $newX86 -and $u.Root.Length -lt $cur.Root.Length) { $byVersion[$u.Version] = $u }
}

$supported = @($byVersion.Values | Where-Object { $_.Build } | Sort-Object Version -Descending)
$noBuild   = @($byVersion.Values | Where-Object { -not $_.Build } | Sort-Object Version -Descending)

$running = Get-RunningPortal
$pinRaw  = $env:TIA_MCP_VERSION
$pin     = $null
if ($pinRaw -match '^\s*(\d{1,2})\s*$') { $pin = [int]$matches[1] }
$pinRoot = $env:TIA_MCP_PORTAL_LOCATION

# ---- decide --------------------------------------------------------------------
$status = 'none'; $ver = $null; $root = $null; $source = ''

if ($pin -ne $null) {
    $hit = $supported | Where-Object { $_.Version -eq $pin } | Select-Object -First 1
    if ($hit) {
        $ver = $hit.Version; $root = $hit.Root; $source = 'env'
        if ($pinRoot) {
            # Una ruta errónea NO debe lanzar ni ser sustituida en silencio por otra instalación:
            # Join-Path lanza DriveNotFoundException si falta la unidad, así que sondea a la defensiva.
            $pinExe = $null
            $pinRootExists = $false
            try { $pinRootExists = Test-Path -LiteralPath $pinRoot } catch { $pinRootExists = $false }
            if ($pinRootExists) {
                try { $pinExe = Join-Path $pinRoot 'bin\Siemens.Automation.Portal.exe' } catch { $pinExe = $null }
            }
            $pinExeExists = $false
            if ($pinExe) {
                try { $pinExeExists = Test-Path -LiteralPath $pinExe } catch { $pinExeExists = $false }
            }
            if ($pinExeExists) {
                $root = $pinRoot; $source = 'env-location'
            } else {
                $status = 'bad-location'; $root = $pinRoot; $source = 'env-location'
            }
        }
        if ($status -ne 'bad-location') { $status = 'ok' }
    } else {
        $status = 'pinned-unusable'; $ver = $pin
    }
}
elseif ($running) {
    $hit = $supported | Where-Object { $_.Version -eq $running.Version } | Select-Object -First 1
    if ($hit) { $status = 'ok'; $ver = $hit.Version; $root = $running.Root; $source = 'running' }
    else { $status = 'running-unsupported'; $ver = $running.Version }
}
elseif ($supported.Count -eq 1) {
    $status = 'ok'; $ver = $supported[0].Version; $root = $supported[0].Root; $source = 'disk'
}
elseif ($supported.Count -gt 1) {
    $status = 'ambiguous'
}
elseif ($noBuild.Count -gt 0) {
    $status = 'unsupported'
}

$cand  = ($supported | ForEach-Object { '{0}@{1}' -f $_.Version, $_.Root }) -join ';'
$unsup = ($noBuild   | ForEach-Object { '{0}@{1}' -f $_.Version, $_.Root }) -join ';'

# ---- emit ----------------------------------------------------------------------
if ($List) {
    $json = @{
        status           = $status
        chosen           = @{ version = $ver; root = $root; source = $source }
        supported        = @($supported | ForEach-Object { @{ version = $_.Version; root = $_.Root } })
        installedNoBuild = @($noBuild   | ForEach-Object { @{ version = $_.Version; root = $_.Root } })
        running          = if ($running) { @{ version = $running.Version; root = $running.Root; pid = $running.Pid } } else { $null }
        env              = @{ version = $pin; portalLocation = $pinRoot }
    }
    $json | ConvertTo-Json -Depth 6
    exit 0
}

if ($Full) {
    # Líneas CLAVE=valor, NO separadas por tubos: el for /f de cmd colapsa los delimitadores consecutivos,
    # de modo que un campo vacío (p. ej. sin root cuando hay ambigüedad) desplazaría en silencio todos los tokens posteriores.
    Write-Output ("STATUS=" + $status)
    Write-Output ("VER=" + $(if ($ver -ne $null) { $ver } else { '' }))
    Write-Output ("ROOT=" + $(if ($root) { $root } else { '' }))
    Write-Output ("SOURCE=" + $source)
    Write-Output ("CANDIDATES=" + $cand)
    Write-Output ("UNSUPPORTED=" + $unsup)
    exit 0
}

# contrato heredado: solo la versión, y solo cuando es resoluble de forma única
if ($status -eq 'ok' -and $ver -ne $null) { Write-Output $ver }
exit 0
