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

    Frente a 配置MCP.bat / 配置MCP-v20.bat, incluidos en el repositorio, hace tres cosas más:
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

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -Client workbuddy
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -TiaMajorVersion 18
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -Direct -TiaMajorVersion 20
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -Lite
    powershell -ExecutionPolicy Bypass -File install-mcp.ps1 -DryRun

.NOTES
    No necesita permisos de administrador. Al terminar, reinicie el cliente de IA.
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
        @{ v = 20; rel = 'tools/tiaportal-mcp/src/TiaMcpServer/bin-v20/Release/net48/TiaMcpServer.exe' },
        @{ v = 21; rel = 'tools/tiaportal-mcp/src/TiaMcpServer/bin/Release/net48/TiaMcpServer.exe' },
        @{ v = 18; rel = 'runtime/v18/TiaMcpServer.exe' },
        @{ v = 20; rel = 'runtime/v20/TiaMcpServer.exe' },
        @{ v = 21; rel = 'runtime/v21/TiaMcpServer.exe' }
    )
    foreach ($c in $candidates) {
        if ($TiaVer -gt 0 -and $c.v -ne $TiaVer) { continue }
        $p = Join-Path $Root $c.rel
        if (Test-Path $p) { return [pscustomobject]@{ Path = $p; Version = $c.v } }
    }
    # Si la versión no coincide, se opta por la segunda mejor opción: la compilación existente de versión más alta (el motor se reenruta solo al arrancar)
    foreach ($c in $candidates) {
        $p = Join-Path $Root $c.rel
        if (Test-Path $p) { return [pscustomobject]@{ Path = $p; Version = $c.v } }
    }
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
  -TiaMajorVersion 18|20|21    fija esa versión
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

if (-not $Remove -and -not $DryRun -and $engine -and -not $SkipDoctor) {
    Step 'Comprobación (doctor)'
    try {
        $out = & $engine.Path doctor 2>&1 | Out-String
        ($out -split "`r?`n") | Where-Object { $_ -match '\S' } | Select-Object -Last 14 | ForEach-Object { Say "  $_" }
    } catch { Warn "doctor no se ejecutó correctamente: $($_.Exception.Message) (no afecta a la configuración ya escrita)" }

    Step 'Cierre'
    Say '  1) Reinicie el cliente de IA (la configuración se lee al arrancar)'
    Say '  2) Pídale que llame a Bootstrap de tia-portal para verificar la conectividad'
    if ($useLauncher) { Say '  Para cambiar de versión de TIA: modifique env.TIA_MCP_VERSION en la configuración (18 / 20 / 21) o elimine esa línea para que se detecte automáticamente' }
    else { Say '  Para cambiar de versión de TIA: vuelva a ejecutar este script añadiendo -TiaMajorVersion 18 (o 20)' }
    Say '  También puede ejecutar switch-version.ps1 en cualquier momento: lista las versiones del equipo para que elija'
    Say ('  3) Si hay problemas, ejecute primero: ' + $engine.Path + ' doctor')
}

if ($DryRun) { Say "`nTerminado. (DryRun: no se escribió ningún archivo)" -ForegroundColor Green } else { Say "`nTerminado." -ForegroundColor Green }
