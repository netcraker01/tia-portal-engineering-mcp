# Set-TiaVersion.ps1
#
# Cambia el único conector 'tia-portal' entre las versiones instaladas de TIA Portal.
#
# Un solo conector mantiene una única entrada en la lista MCP. Cada proceso del
# motor se vincula a una versión de Openness; el cambio requiere actualizar env
# y volver a conectar. Este script no realiza otras operaciones.
#
# USO
#   powershell -ExecutionPolicy Bypass -File Set-TiaVersion.ps1            # mostrar actual y disponibles
#   powershell -ExecutionPolicy Bypass -File Set-TiaVersion.ps1 -Version 18
#   powershell -ExecutionPolicy Bypass -File Set-TiaVersion.ps1 -Version 18 -Apply
#
# SEGURIDAD
#   Simulación por defecto. Con -Apply crea primero una copia con fecha y solo modifica
#   mcpServers['tia-portal'].env.TIA_MCP_VERSION / TIA_MCP_PORTAL_LOCATION.
#
# La salida usa solo ASCII para evitar problemas con la página de códigos de cmd/OEM.

[CmdletBinding()]
param(
    [int]$Version = 0,
    [string]$PortalLocation = '',
    [switch]$Apply,
    [string]$McpJson = (Join-Path $env:USERPROFILE '.workbuddy\mcp.json')
)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$detect = [System.IO.Path]::GetFullPath((Join-Path $here '..\tools\tiaportal-mcp\detect_tia_version.ps1'))

if (-not (Test-Path -LiteralPath $detect)) { throw "No se encontro detect_tia_version.ps1: $detect" }
if (-not (Test-Path -LiteralPath $McpJson)) { throw "No se encontro la configuracion MCP: $McpJson" }

$raw = & powershell -NoProfile -ExecutionPolicy Bypass -File $detect -List
$info = ($raw -join "`n") | ConvertFrom-Json
$supported = @($info.supported)
$noBuild = @($info.installedNoBuild)

$cfg = Get-Content -LiteralPath $McpJson -Raw -Encoding UTF8 | ConvertFrom-Json
$entry = $cfg.mcpServers.'tia-portal'
if (-not $entry) { throw "Falta mcpServers['tia-portal'] en $McpJson" }

$curVer = $entry.env.TIA_MCP_VERSION
$curLoc = $entry.env.TIA_MCP_PORTAL_LOCATION
Write-Output "configuracion: $McpJson"
Write-Output "actual       : TIA_MCP_VERSION=$curVer  PORTAL_LOCATION=$(if ($curLoc) { $curLoc } else { '(auto)' })"
Write-Output ""
Write-Output "disponibles (instaladas y compatibles con esta compilacion):"
foreach ($s in $supported) { Write-Output ("  V{0}  {1}" -f $s.version, $s.root) }
if ($noBuild.Count -gt 0) {
    Write-Output "instaladas pero no compatibles con esta entrega (ignoradas):"
    foreach ($s in $noBuild) { Write-Output ("  V{0}  {1}" -f $s.version, $s.root) }
}

if ($Version -le 0) {
    Write-Output ""
    Write-Output "No se modifico nada. Indique -Version <n> para cambiar (agregue -Apply para escribir)."
    exit 0
}

$hit = $supported | Where-Object { $_.version -eq $Version } | Select-Object -First 1
if (-not $hit) {
    Write-Output ""
    Write-Output "ERROR: V$Version no se puede usar en esta maquina (no esta instalada o esta entrega no incluye V$Version)."
    Write-Output "Seleccione una de estas: $(($supported | ForEach-Object { 'V' + $_.version }) -join ', ')"
    exit 4
}

$newLoc = if ($PortalLocation) { $PortalLocation } else { $hit.root }
if (-not (Test-Path -LiteralPath (Join-Path $newLoc 'bin\Siemens.Automation.Portal.exe'))) {
    throw "No es una instalacion de TIA Portal (falta bin\Siemens.Automation.Portal.exe): $newLoc"
}

Write-Output ""
Write-Output "cambio previsto (mcpServers['tia-portal'].env):"
Write-Output ("  TIA_MCP_VERSION         : {0} -> {1}" -f $curVer, $Version)
Write-Output ("  TIA_MCP_PORTAL_LOCATION : {0} -> {1}" -f $(if ($curLoc) { $curLoc } else { '(auto)' }), $newLoc)

if (-not $Apply) {
    Write-Output ""
    Write-Output "SIMULACION. Vuelva a ejecutar con -Apply para escribir."
    exit 0
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = "$McpJson.bak-$stamp"
Copy-Item -LiteralPath $McpJson -Destination $backup -Force
Write-Output ""
Write-Output "copia     : $backup"

$envObj = [ordered]@{}
foreach ($p in $entry.env.PSObject.Properties) { $envObj[$p.Name] = $p.Value }
$envObj['TIA_MCP_VERSION'] = "$Version"
$envObj['TIA_MCP_PORTAL_LOCATION'] = $newLoc

$entry.env = $envObj
$json = $cfg | ConvertTo-Json -Depth 12
[System.IO.File]::WriteAllText($McpJson, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Output "escrito   : $McpJson"
Write-Output "Vuelva a conectar el conector 'tia-portal' para aplicar el cambio."
