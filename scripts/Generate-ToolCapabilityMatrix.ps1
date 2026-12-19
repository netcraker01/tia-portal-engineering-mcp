#Requires -Version 5.1
<#
.SYNOPSIS
    Regenera docs/tool-capability-matrix.md a partir de atributos [McpServerTool].
.DESCRIPTION
    Extracción estática sin conexión. Sustituye el generador anterior, que escribía la
    expresión literal "$(@{name=...}.name)" en lugar del nombre de cada herramienta.
    Admite atributos Description de una línea o de varias cadenas concatenadas.
    Se puede ejecutar desde cualquier directorio; las rutas predeterminadas parten de la raíz del paquete.
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Generate-ToolCapabilityMatrix.ps1
#>
param(
    [string]$SourceFile = "",
    [string]$OutFile = ""
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
if (-not $OutFile)    { $OutFile    = Join-Path $root "docs\tool-capability-matrix.md" }

# Los atributos [McpServerTool] aparecen en varios archivos parciales McpServer.
# Se examinan todos para no omitir herramientas.
if (-not $SourceFile) {
    $dir = Join-Path $root "tools\tiaportal-mcp\src\TiaMcpServer\ModelContextProtocol"
    $files = Get-ChildItem -LiteralPath $dir -Filter "McpServer*.cs" | Sort-Object Name
    if (-not $files) { throw "No se encontró McpServer*.cs en: $dir" }
    $text = ($files | ForEach-Object { [System.IO.File]::ReadAllText($_.FullName, [System.Text.Encoding]::UTF8) }) -join "`n"
} else {
    if (-not (Test-Path -LiteralPath $SourceFile)) { throw "No se encontró el archivo fuente: $SourceFile" }
    $text = [System.IO.File]::ReadAllText($SourceFile, [System.Text.Encoding]::UTF8)
}

# Encontrar cada bloque [McpServerTool(Name = "X"), Description( <body> )].
# El cuerpo puede concatenar cadenas en varias líneas; Singleline permite que . las cruce.
# La expresión `(?m)^[ \t]*\[McpServerTool` omite declaraciones comentadas como
# `// [DISABLED-A] [McpServerTool(Name = "...")...]` para no inflar la matriz.
$blockRx = [regex]::new(
    '(?m)^[ \t]*\[McpServerTool\(Name\s*=\s*"(?<name>[^"]+)"\)\s*,\s*Description\((?<body>.*?)\)\]',
    [System.Text.RegularExpressions.RegexOptions]::Singleline)
$segRx = [regex]'"(?<seg>[^"]*)"'

$tools = New-Object System.Collections.Generic.List[object]
foreach ($m in $blockRx.Matches($text)) {
    $name = $m.Groups['name'].Value
    # Reconstruir la descripción concatenando los segmentos entre comillas.
    $desc = (($segRx.Matches($m.Groups['body'].Value) | ForEach-Object { $_.Groups['seg'].Value }) -join '').Trim()
    $layer = "L?"; $domain = "Misc"
    $tag = ([regex]'^\[(?<layer>L[0-9])\]\[(?:Category:)?(?<domain>[^\]]+)\]').Match($desc)
    if ($tag.Success) { $layer = $tag.Groups['layer'].Value; $domain = $tag.Groups['domain'].Value }
    $descCell = $desc -replace '\|', '\|'
    $tools.Add([pscustomobject]@{ Name = $name; Layer = $layer; Domain = $domain; Desc = $descCell; Order = $tools.Count })
}
if ($tools.Count -eq 0) { throw "No se encontraron entradas [McpServerTool] en $SourceFile" }

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("# Matriz de capacidades de herramientas MCP")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("Este archivo se genera mediante extracción estática de ``[McpServerTool]``; durante la ejecución prevalece ``tools/list``.")
[void]$sb.AppendLine("")
[void]$sb.AppendLine(("- Fecha de generación: {0}" -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss")))
[void]$sb.AppendLine(("- Número de herramientas: {0}" -f $tools.Count))
[void]$sb.AppendLine("")

foreach ($layer in @("L0", "L1", "L2", "L?")) {
    $inLayer = @($tools | Where-Object { $_.Layer -eq $layer })
    if ($inLayer.Count -eq 0) { continue }
    [void]$sb.AppendLine("## $layer")
    [void]$sb.AppendLine("")
    foreach ($domain in ($inLayer | Select-Object -ExpandProperty Domain -Unique | Sort-Object)) {
        [void]$sb.AppendLine("### $domain")
        [void]$sb.AppendLine("")
        [void]$sb.AppendLine("| Herramienta | Descripción |")
        [void]$sb.AppendLine("|---|---|")
        foreach ($t in ($inLayer | Where-Object { $_.Domain -eq $domain } | Sort-Object Order)) {
            [void]$sb.AppendLine(("| ``{0}`` | {1} |" -f $t.Name, $t.Desc))
        }
        [void]$sb.AppendLine("")
    }
}

[System.IO.File]::WriteAllText($OutFile, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("Se escribieron {0} herramientas en {1}" -f $tools.Count, $OutFile) -ForegroundColor Green
