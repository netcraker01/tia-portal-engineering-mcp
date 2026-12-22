# Compila el instalador a partir de los artefactos locales ya construidos.
# Requiere Windows PowerShell, Inno Setup 7 (ISCC.exe), los cuatro directorios
# runtime y una compilación Release/net48 del lanzador. No descarga código fuente.
[CmdletBinding()]
param(
    [string]$Iscc = "${env:LOCALAPPDATA}\Programs\Inno Setup 7\ISCC.exe",
    [string]$LauncherOutput = (Join-Path $PSScriptRoot '..\tools\tiaportal-mcp\launcher\bin\Release\net48'),
    [string]$OutputDir = (Join-Path $PSScriptRoot 'output')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$packageManifest = Get-Content -LiteralPath (Join-Path $root 'manifest\package-manifest.json') -Raw | ConvertFrom-Json
$appVersion = [string]$packageManifest.bundleVersion
if ($appVersion -notmatch '^\d+\.\d+\.\d+$') { throw "bundleVersion no válida en package-manifest.json: $appVersion" }
if (-not (Test-Path -LiteralPath $Iscc -PathType Leaf)) { throw "No se encontró ISCC.exe: $Iscc" }
if (-not (Test-Path -LiteralPath (Join-Path $LauncherOutput 'TiaMcpTray.exe') -PathType Leaf)) {
    throw "Compile primero el lanzador; falta TiaMcpTray.exe en $LauncherOutput"
}
foreach ($v in 18, 19, 20, 21) {
    $exe = Join-Path $root "runtime\v$v\TiaMcpServer.exe"
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Falta el motor para empaquetar: $exe" }
    $expectedEngines = @{
        18 = @{ Version = '2.5.3.0'; Sha256 = 'f78dcc6cda5c087f9a3ef9abf9a3a7a428dcf843b5b4ec88725949bf1ab024a0' }
        19 = @{ Version = '0.0.5.0'; Sha256 = 'dd1808b60ef32ff38aa5a78254117ddd8da60075c2c7f14f81100ab493770de1' }
        20 = @{ Version = '2.5.3.0'; Sha256 = '6a2d7fa2ad300af33ffeded1cb4ff8c6200685b216af1574443a5b46b416a4d1' }
        21 = @{ Version = '2.3.0.0'; Sha256 = '8d28858e9279fb1a20000935a4b3a296b53471f4ff74161392b05a9aa0bb9d4e' }
    }
    $assemblyVersion = [System.Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString()
    $expected = $expectedEngines[$v]
    if ($assemblyVersion -ne $expected.Version) {
        throw "El motor V$v es la versión $assemblyVersion; se esperaba $($expected.Version) según el manifiesto de procedencia."
    }
    if ($expected.Sha256 -and
        (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected.Sha256) {
        throw "La huella del motor V$v no coincide con la compilación original autorizada."
    }
    $binaryText = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($exe))
    if ($binaryText -match '(?i)C:\\Users\\[^\\\x00\r\n" ]+') {
        throw "El motor V$v aún contiene una ruta de usuario de Windows; vuelva a compilarlo o anonimícelo antes de empaquetar."
    }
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
    # El instalador obtiene esta dependencia firmada del paquete NuGet oficial;
    # no se redistribuye dentro del instalador.
    Get-ChildItem -LiteralPath (Join-Path $stage 'runtime') -Filter 'Workstation.UaClient.dll' -Recurse |
        Remove-Item -Force
    # Los símbolos y logs de compilación pueden revelar rutas locales y no son
    # necesarios en el paquete distribuido.
    Get-ChildItem -LiteralPath $stage -Recurse -File |
        Where-Object { $_.Extension -eq '.pdb' -or $_.Name -like '*.startup.log' } |
        Remove-Item -Force
    $absoluteStage = (Resolve-Path -LiteralPath $stage).Path
    $absoluteOutput = (Resolve-Path -LiteralPath $OutputDir).Path
    & $Iscc "/DPayloadDir=$absoluteStage" "/DAppVersion=$appVersion" "/O$absoluteOutput" (Join-Path $PSScriptRoot 'TiaMcp.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compiler failed with exit code $LASTEXITCODE" }
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
