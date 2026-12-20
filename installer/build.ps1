# Build an internal installer from already-built, locally available artifacts.
# Requires Windows PowerShell, Inno Setup 6 (ISCC.exe), the four checked-in
# runtime directories, and a Release/net48 launcher build. No source is downloaded.
[CmdletBinding()]
param(
    [string]$Iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    [string]$LauncherOutput = (Join-Path $PSScriptRoot '..\tools\tiaportal-mcp\launcher\bin\Release\net48'),
    [string]$OutputDir = (Join-Path $PSScriptRoot 'output')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not (Test-Path -LiteralPath $Iscc -PathType Leaf)) { throw "ISCC.exe not found: $Iscc" }
if (-not (Test-Path -LiteralPath (Join-Path $LauncherOutput 'TiaMcpTray.exe') -PathType Leaf)) {
    throw "Build the launcher first; TiaMcpTray.exe is missing from $LauncherOutput"
}
foreach ($v in 18, 19, 20, 21) {
    $exe = Join-Path $root "runtime\v$v\TiaMcpServer.exe"
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Missing packaged engine: $exe" }
}

# Keep staging under the assigned installer path, never under a shared temp folder.
$stage = Join-Path $PSScriptRoot 'staging'
if (Test-Path -LiteralPath $stage) { throw "Staging path already exists; inspect and remove it manually: $stage" }
New-Item -ItemType Directory -Path $stage, $OutputDir -Force | Out-Null
try {
    New-Item -ItemType Directory -Path (Join-Path $stage 'launcher'), (Join-Path $stage 'runtime') | Out-Null
    Copy-Item -Path (Join-Path $LauncherOutput '*') -Destination (Join-Path $stage 'launcher') -Recurse -Force
    foreach ($v in 18, 19, 20, 21) {
        Copy-Item -LiteralPath (Join-Path $root "runtime\v$v") -Destination (Join-Path $stage 'runtime') -Recurse -Force
    }
    $absoluteStage = (Resolve-Path -LiteralPath $stage).Path
    $absoluteOutput = (Resolve-Path -LiteralPath $OutputDir).Path
    & $Iscc "/DPayloadDir=$absoluteStage" "/O$absoluteOutput" (Join-Path $PSScriptRoot 'TiaMcp.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compiler failed with exit code $LASTEXITCODE" }
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
