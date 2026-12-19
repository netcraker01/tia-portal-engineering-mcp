#Requires -Version 5.1
<#
.SYNOPSIS
    Validación sin conexión: archivos requeridos, JSON, lista de archivos y número de herramientas.
.DESCRIPTION
    Se puede ejecutar desde cualquier directorio. La raíz predeterminada es el directorio
    superior a este script. No inicia TiaMcpServer ni TIA Portal.
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Validate-Bundle.ps1
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Validate-Bundle.ps1 -BundleRoot "D:\kits\TIA_MCP_交付包"
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$BundleRoot = "",
    [switch]$Strict
)

$ErrorActionPreference = "Stop"

function Resolve-BundleRoot {
    if ($BundleRoot -and (Test-Path -LiteralPath $BundleRoot)) {
        return (Resolve-Path -LiteralPath $BundleRoot).Path
    }
    return (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
}

$root = Resolve-BundleRoot
$failures = New-Object System.Collections.Generic.List[string]

function Fail([string]$msg) {
    [void]$failures.Add($msg)
    Write-Host "[FAIL] $msg" -ForegroundColor Red
}

function Ok([string]$msg) {
    Write-Host "[ OK ] $msg" -ForegroundColor Green
}

Write-Host "Raíz del paquete: $root"

$exe = Join-Path $root "tools\tiaportal-mcp\src\TiaMcpServer\bin\Release\net48\TiaMcpServer.exe"
if (-not (Test-Path -LiteralPath $exe)) { Fail "Falta el ejecutable del servidor: $exe" } else { Ok "TiaMcpServer.exe presente" }

$readme = Join-Path $root "README.md"
if (-not (Test-Path -LiteralPath $readme)) { Fail "Falta README.md" } else { Ok "README.md presente" }

$skill = Join-Path $root "tools\tiaportal-mcp\skill\SKILL.md"
if (-not (Test-Path -LiteralPath $skill)) { Fail "Falta SKILL.md" } else { Ok "SKILL.md presente" }

$blueprintPath = Join-Path $root "templates\project-blueprints\full_plc_hmi_project.json"
if (-not (Test-Path -LiteralPath $blueprintPath)) {
    Fail "Falta el JSON de la plantilla"
}
else {
    try {
        $blueprint = Get-Content -LiteralPath $blueprintPath -Raw -Encoding UTF8 | ConvertFrom-Json
        Ok "El JSON de la plantilla es válido"
        if ($blueprint.requiredBundleFiles) {
            foreach ($rel in $blueprint.requiredBundleFiles) {
                $p = Join-Path $root ($rel -replace "/", [IO.Path]::DirectorySeparatorChar)
                if (-not (Test-Path -LiteralPath $p)) {
                    Fail "Falta un archivo de requiredBundleFiles: $rel"
                }
            }
            Ok ("Existen todos los archivos de requiredBundleFiles ({0} rutas)" -f $blueprint.requiredBundleFiles.Count)
        }
    }
    catch {
        Fail ("JSON de la plantilla no válido: " + $_.Exception.Message)
    }
}

$manifestPath = Join-Path $root "manifest\package-manifest.json"
if (Test-Path -LiteralPath $manifestPath) {
    try {
        $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
        Ok "package-manifest.json es válido"
        $expectedTools = $manifest.capabilities.mcpToolCount
        $toolsPath = Join-Path $root "manifest\tools-list.json"
        if (Test-Path -LiteralPath $toolsPath) {
            $toolsDoc = Get-Content -LiteralPath $toolsPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $n = @($toolsDoc.tools).Count
            if ($expectedTools -and ($n -ne $expectedTools)) {
                $msg = "Número de herramientas de tools-list ($n) != mcpToolCount del manifiesto ($expectedTools)"
                if ($Strict) { Fail $msg } else { Write-Host "[WARN] $msg" -ForegroundColor Yellow }
            }
            else {
                Ok ("El número de tools-list coincide con el manifiesto ({0})" -f $n)
            }
        }
    }
    catch {
        Fail ("JSON del manifiesto no válido: " + $_.Exception.Message)
    }
}
else {
    Fail "Falta manifest\package-manifest.json"
}

$plcJsonDir = Join-Path $root "templates\plc\plcbuild-json"
if (Test-Path -LiteralPath $plcJsonDir) {
    Get-ChildItem -LiteralPath $plcJsonDir -Filter "*.json" -File | ForEach-Object {
        try {
            $null = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        }
        catch {
            Fail ("plcbuild-json no válido: $($_.Name) — " + $_.Exception.Message)
        }
    }
    Ok ("Todos los archivos plcbuild-json son válidos ({0} archivos)" -f @((Get-ChildItem -LiteralPath $plcJsonDir -Filter "*.json" -File)).Count)
}

$hmiDir = Join-Path $root "templates\hmi"
if (Test-Path -LiteralPath $hmiDir) {
    Get-ChildItem -LiteralPath $hmiDir -Filter "*.json" -File | ForEach-Object {
        try {
            $null = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        }
        catch {
            Fail ("JSON de plantilla HMI no válido: $($_.Name) — " + $_.Exception.Message)
        }
    }
    Ok ("Todos los archivos JSON de templates/hmi son válidos ({0} archivos)" -f @((Get-ChildItem -LiteralPath $hmiDir -Filter "*.json" -File)).Count)
}

if ($failures.Count -gt 0) {
    Write-Host ""
    Write-Host "Validación FALLIDA ($($failures.Count) problemas)." -ForegroundColor Red
    exit 1
}

Write-Host ""
Write-Host "Validación SUPERADA." -ForegroundColor Green
exit 0
