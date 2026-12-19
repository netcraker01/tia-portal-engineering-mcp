# SUMMARY: Cambia la versión de TIA usada por MCP: enumera las instaladas, permite elegir y modifica solo TIA_MCP_VERSION
# WHEN: Al cambiar de versión de TIA o fijar una versión después de elegir el seguimiento automático
# ENV: python
<#
.SYNOPSIS
    Cambia la versión de TIA utilizada por TIA Portal Openness MCP.

.DESCRIPTION
    Modifica env.TIA_MCP_VERSION en la entrada registrada tia-portal:
      · Versión indicada -> escribe "18"/"20"/"21" para cargar la compilación correspondiente.
      · Seguir TIA abierto -> elimina la variable para que el lanzador detecte la instancia abierta.
    Solo modifica esta variable, no comandos, parámetros ni otras entradas MCP;
    antes crea una copia *.bak. Reinicie el cliente de IA para aplicar los cambios.
    Sin parámetros pregunta de forma interactiva; en modo no interactivo es obligatorio
    indicar -TiaMajorVersion o -FollowOpenTia.

.PARAMETER TiaMajorVersion
    Fija la versión indicada (por ejemplo, 18 / 20).

.PARAMETER FollowOpenTia
    Elimina TIA_MCP_VERSION para seguir la instancia de TIA abierta.

.PARAMETER Show
    Muestra el estado y las versiones instaladas sin modificar nada.

.PARAMETER Client
    workbuddy | claude | claude-code | cursor | vscode | all (por defecto, todos los registrados).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File switch-version.ps1
    powershell -ExecutionPolicy Bypass -File switch-version.ps1 -Show
    powershell -ExecutionPolicy Bypass -File switch-version.ps1 -TiaMajorVersion 18
    powershell -ExecutionPolicy Bypass -File switch-version.ps1 -FollowOpenTia
#>
[CmdletBinding()]
param(
    [int]$TiaMajorVersion = 0,
    [switch]$FollowOpenTia,
    [switch]$Show,
    [switch]$NonInteractive,
    [string]$ConfigPath,
    [ValidateSet('all', 'workbuddy', 'claude', 'claude-code', 'cursor', 'vscode')]
    [string]$Client = 'all'
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

function Say  { param($m) Write-Host $m }
function Ok   { param($m) Write-Host "  [ok]   $m" -ForegroundColor Green }
function Warn { param($m) Write-Host "  [warn] $m" -ForegroundColor Yellow }
function Die  { param($m) Write-Host "`n[x] $m" -ForegroundColor Red; exit 2 }

# ── Versiones instaladas (misma detección que install-mcp.ps1) ──────────────
function Find-TiaPortal {
    $found = @{}
    $envLoc = [Environment]::GetEnvironmentVariable('TiaPortalLocation')
    if ($envLoc -and (Test-Path (Join-Path $envLoc 'PublicAPI'))) {
        $ver = Get-ChildItem (Join-Path $envLoc 'PublicAPI') -Directory -ErrorAction SilentlyContinue |
               ForEach-Object { $_.Name } | Where-Object { $_ -match '^V(\d+)$' } |
               ForEach-Object { [int]$Matches[1] } | Sort-Object -Descending | Select-Object -First 1
        if ($ver) { $found[$ver] = $envLoc }
    }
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

function Get-Targets {
    if ($ConfigPath) { return @(@{ name = (Split-Path -Leaf $ConfigPath); path = $ConfigPath }) }
    $home_ = $env:USERPROFILE
    $app = $env:APPDATA
    $all = @(
        @{ name = 'workbuddy';   path = (Join-Path $home_ '.workbuddy\mcp.json') },
        @{ name = 'claude';      path = (Join-Path $app 'Claude\claude_desktop_config.json') },
        @{ name = 'claude-code'; path = (Join-Path $home_ '.claude.json') },
        @{ name = 'cursor';      path = (Join-Path $home_ '.cursor\mcp.json') },
        @{ name = 'vscode';      path = (Join-Path $app 'Code\User\mcp.json') }
    )
    if ($Client -eq 'all') { return @($all | Where-Object { Test-Path $_.path }) }
    return @($all | Where-Object { $_.name -eq $Client })
}

function Read-Json($path) {
    $raw = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    if (-not $raw.Trim()) { return $null }
    try { return ($raw | ConvertFrom-Json) } catch { Die "La configuración no es JSON válido: $path" }
}

function Write-JsonNoBom($path, $obj) {
    $json = ConvertTo-Json $obj -Depth 20
    [System.IO.File]::WriteAllText($path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

# ── Detección ───────────────────────────────────────────────────────────────
$tia = Find-TiaPortal
$supported = @($tia.Keys | Where-Object { $_ -ge 18 } | Sort-Object)

Say ''
Say '  Versiones de TIA Portal detectadas:'
if ($tia.Count -eq 0) { Say '    (No se detectó ninguna; si está instalado, configure TiaPortalLocation)' }
foreach ($k in ($tia.Keys | Sort-Object)) {
    $tag = if ($k -ge 18) { 'disponible' } else { 'anterior a V18, no compatible' }
    Say ("    V{0,-2}  {1}   [{2}]" -f $k, $tia[$k], $tag)
}
if ($supported.Count -eq 0) { Die 'Este MCP requiere V18 o posterior.' }

$targets = Get-Targets
if ($targets.Count -eq 0) { Die 'No se encontró ninguna configuración de cliente con tia-portal registrado. Ejecute primero install-mcp.ps1.' }

Say ''
Say '  Clientes registrados:'
foreach ($t in $targets) {
    $root = Read-Json $t.path
    $entry = $root.mcpServers.'tia-portal'
    if ($null -eq $entry) { Say ("    {0,-12} {1}   (sin entrada tia-portal, se omite)" -f $t.name, $t.path); continue }
    $pinned = $entry.env.TIA_MCP_VERSION
    $mode = if ($pinned) { "V$pinned fijada" } else { 'seguir el TIA abierto' }
    Say ("    {0,-12} {1}   Actual: {2}" -f $t.name, $t.path, $mode)
}

if ($Show) { Say ''; exit 0 }

# ── Selección ───────────────────────────────────────────────────────────────
$choice = $null
if ($TiaMajorVersion -gt 0) {
    if ($supported -notcontains $TiaMajorVersion) {
        Die "V$TiaMajorVersion no está instalada. Disponibles: V$($supported -join ' / V')"
    }
    $choice = @{ Mode = 'pin'; Ver = $TiaMajorVersion }
} elseif ($FollowOpenTia) {
    $choice = @{ Mode = 'auto'; Ver = 0 }
} else {
    $interactive = (-not $NonInteractive) -and (-not [Console]::IsInputRedirected)
    if (-not $interactive) {
        Die @"
Ejecución no interactiva sin selección explícita; no se elegirá automáticamente.
  -TiaMajorVersion 18|20|21    Fijar esa versión
  -FollowOpenTia               Seguir el TIA abierto
Disponibles: V$($supported -join ' / V')
"@
    }
    Say ''
    Say '  ¿Qué versión desea usar?'
    for ($i = 0; $i -lt $supported.Count; $i++) { Say ("    [{0}] V{1}" -f ($i + 1), $supported[$i]) }
    $autoIdx = $supported.Count + 1
    Say ("    [{0}] Seguir el TIA abierto" -f $autoIdx)
    $sel = Read-Host '  Introduzca el número'
    $n = 0
    if (-not [int]::TryParse($sel, [ref]$n) -or $n -lt 1 -or $n -gt $autoIdx) { Die "Número no válido: $sel" }
    if ($n -eq $autoIdx) { $choice = @{ Mode = 'auto'; Ver = 0 } }
    else { $choice = @{ Mode = 'pin'; Ver = $supported[$n - 1] } }
}

# ── Escritura (solo env.TIA_MCP_VERSION) ───────────────────────────────────
$changed = 0
foreach ($t in $targets) {
    $root = Read-Json $t.path
    $servers = $root.PSObject.Properties['mcpServers']
    if ($null -eq $servers -or $null -eq $servers.Value) { continue }
    $entry = $servers.Value.PSObject.Properties['tia-portal']
    if ($null -eq $entry) { continue }
    $e = $entry.Value

    Copy-Item -LiteralPath $t.path -Destination ($t.path + '.bak') -Force

    $envProp = $e.PSObject.Properties['env']
    if ($choice.Mode -eq 'pin') {
        if ($null -eq $envProp -or $null -eq $envProp.Value) {
            $e | Add-Member -NotePropertyName 'env' -NotePropertyValue (New-Object PSObject) -Force
            $envProp = $e.PSObject.Properties['env']
        }
        $envProp.Value | Add-Member -NotePropertyName 'TIA_MCP_VERSION' -NotePropertyValue "$($choice.Ver)" -Force
    } else {
        if ($null -ne $envProp -and $null -ne $envProp.Value) {
            $envProp.Value.PSObject.Properties.Remove('TIA_MCP_VERSION')
        }
    }
    Write-JsonNoBom $t.path $root
    $changed++
    Ok ("{0} -> {1}" -f $t.name, $(if ($choice.Mode -eq 'pin') { "V$($choice.Ver) fijada" } else { 'seguir el TIA abierto' }))
}

if ($changed -eq 0) { Warn 'No hay entradas modificables (puede que tia-portal no esté registrado). Ejecute primero install-mcp.ps1.'; exit 1 }
Say ''
Say '  Configuración modificada; reinicie el cliente de IA para aplicar los cambios.'
