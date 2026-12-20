# SUMMARY: Entrada de instalación en una línea: puede descargarse de GitHub e invocar install-mcp.ps1; sin versión solo detecta y muestra el siguiente comando (sin adivinar)
# WHEN: Cuando otra persona quiere instalar este MCP en su equipo; basta copiar la línea de comando del README
# ENV: python
<#
.SYNOPSIS
    Entrada de instalación en una línea (bootstrap) de TIA Portal Openness MCP.

.DESCRIPTION
    El objetivo del diseño es «copiar un comando y listo», sin **decidir por el usuario la versión de TIA**:

      · Sin -Version / -FollowOpenTia  → solo detecta qué TIA hay en el equipo, imprime la lista y muestra el **siguiente comando listo para copiar** (con la versión ya rellenada)
      · Con -Version 20                → descarga el paquete a %USERPROFILE%\tia-mcp y después invoca install-mcp.ps1 -TiaMajorVersion 20
      · Con -FollowOpenTia             → igual que el anterior, pero sin fijar la versión: el lanzador sigue el TIA abierto en ese momento

    Uso típico (copie esta línea completa y sustituya el número de versión por el suyo):

      powershell -NoProfile -ExecutionPolicy Bypass -Command "Invoke-WebRequest -UseBasicParsing 'https://raw.githubusercontent.com/1748477582/tia-portal-openness-mcp/master/bootstrap.ps1' -OutFile .\tia-bootstrap.ps1; & .\tia-bootstrap.ps1 -Version 20"

    Nota: el script solo hace «obtener el paquete + reenviar la llamada»; la detección, la confirmación y la escritura de la configuración se realizan en install-mcp.ps1.

.PARAMETER Version
    Versión principal de TIA que se desea fijar (18 / 20 / 21).

.PARAMETER FollowOpenTia
    No fija la versión: el lanzador sigue el TIA abierto en ese momento.

.PARAMETER Lite
    Expone solo unas 40 herramientas básicas (se transmite a install-mcp.ps1).

.PARAMETER DryRun
    Solo muestra el plan, sin escribir ningún archivo (se transmite).

.PARAMETER Direct
    Configura la conexión directa al exe de una versión, sin usar el lanzador (se transmite).

.PARAMETER Ref
    Rama o etiqueta que se descarga; por defecto, master.

.PARAMETER Source
    Directorio del paquete ya descomprimido; si se indica, no se descarga nada.

.EXAMPLE
    & .\bootstrap.ps1
    & .\bootstrap.ps1 -Version 20
    & .\bootstrap.ps1 -FollowOpenTia -Lite
#>
[CmdletBinding()]
param(
    [int]$Version = 0,
    [switch]$FollowOpenTia,
    [switch]$Lite,
    [switch]$DryRun,
    [switch]$Direct,
    [switch]$Check,
    [string]$Ref = 'master',
    [string]$Source
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$Repo   = '1748477582/tia-portal-openness-mcp'
$RawUrl = "https://raw.githubusercontent.com/$Repo/$Ref/bootstrap.ps1"
# Los canales de descarga se ordenan por disponibilidad: github.com/archive se bloquea en algunas redes corporativas o de ciertos países (comprobado en este equipo);
# codeload y api zipball suelen seguir funcionando. Se prueban uno a uno y, si todos fallan, se ofrecen instrucciones manuales.
$ZipUrls = @(
    "https://codeload.github.com/$Repo/zip/refs/heads/$Ref",
    "https://api.github.com/repos/$Repo/zipball/$Ref",
    "https://github.com/$Repo/archive/refs/heads/$Ref.zip"
)
$Dest   = Join-Path $env:USERPROFILE 'tia-mcp'

function Say  { param($m) Write-Host $m }
function Ok   { param($m) Write-Host "  [ok]   $m" -ForegroundColor Green }
function Warn { param($m) Write-Host "  [warn] $m" -ForegroundColor Yellow }
function Die  { param($m) Write-Host "`n[x] $m" -ForegroundColor Red; exit 1 }

# ── Detección de versiones locales (mismo criterio que install-mcp.ps1 / switch-version.ps1) ─────────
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

# ── -Check: autocomprobación previa a la instalación (no modifica nada) ──────────────────────────
if ($Check) {
    Say ''
    Say '  Autocomprobación previa a la instalación (solo lectura, no modifica nada)'
    Say ''

    # 1) Versión de PowerShell
    $psv = $PSVersionTable.PSVersion
    $psOk = $psv.Major -ge 5
    if ($psOk) { Ok  "PowerShell $psv" } else { Warn "PowerShell $psv —— se necesita la versión 5.0 o superior" }

    # 2) .NET Framework 4.8 (incluido en Win10 1903+/Win11)
    $rel = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -Name Release -ErrorAction SilentlyContinue).Release
    if ($rel -ge 528040) { Ok "\.NET Framework 4.8 (Release=$rel)" }
    elseif ($rel)        { Warn "Versión de .NET Framework demasiado baja (Release=$rel) —— el motor necesita 4.8; incluido en Windows 10 1903+ / 11" }
    else                 { Warn '.NET Framework 4.x no detectado (poco habitual; Windows 10/11 debería incluir 4.8)' }

    # 3) Política de ejecución
    $ep = Get-ExecutionPolicy -Scope CurrentUser
    Say ("  Política de ejecución (CurrentUser): $ep" + $(if ($ep -in @('Restricted','AllSigned')) { '  ← el comando de instalación ya incluye -ExecutionPolicy Bypass, normalmente no afecta' } else { '' }))

    # 4) Versiones de TIA
    $tia = Find-TiaPortal
    $supported = @($tia.Keys | Where-Object { $_ -ge 18 } | Sort-Object)
    if ($supported.Count -gt 0) { Ok ("TIA Portal: V" + ($supported -join ' / V')) }
    else { Warn 'No se detectó V18+ —— se necesita TIA Portal V18/V19/V20/V21 (con la opción Openness)' }
    foreach ($k in ($tia.Keys | Where-Object { $_ -lt 18 } | Sort-Object)) {
        Say ("     V$k  $($tia[$k])   [inferior a V18, no compatible]")
    }

    # 5) Espacio en disco (el paquete ocupa unos 17 MB y unos 40 MB descomprimido)
    $drive = (Get-Item $env:USERPROFILE).PSDrive
    $freeGB = [math]::Round($drive.Free / 1GB, 1)
    if ($drive.Free -gt 200MB) { Ok "Espacio libre en disco: $freeGB GB (directorio de instalación $env:USERPROFILE\tia-mcp)" }
    else { Warn "Espacio libre en disco de solo $freeGB GB —— se recomienda dejar al menos 200 MB" }

    # 6) Accesibilidad de red (decide qué canal de descarga se usa)
    Say ''
    Say '  Accesibilidad de los canales de descarga (sondeo HEAD, tiempo límite de 10 segundos):'
    $probe = @(
        @{ n = 'codeload (principal)  '; u = "https://codeload.github.com/$Repo/zip/refs/heads/$Ref" },
        @{ n = 'api (alt., zipball)   '; u = "https://api.github.com/repos/$Repo/zipball/$Ref" },
        @{ n = 'github (alt., archive)'; u = "https://github.com/$Repo/archive/refs/heads/$Ref.zip" },
        @{ n = 'raw (script una línea)'; u = $RawUrl }
    )
    $reachable = @()
    foreach ($p in $probe) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        try {
            Invoke-WebRequest -UseBasicParsing -Method Head -Uri $p.u -TimeoutSec 10 | Out-Null
            $reachable += $p.n
            Ok ("{0} {1,5} ms" -f $p.n, $sw.ElapsedMilliseconds)
        } catch {
            Warn ("{0} no accesible ({1})" -f $p.n, $sw.ElapsedMilliseconds + ' ms')
        }
    }

    # 7) Clientes registrados (la instalación modifica estos archivos y antes crea una copia .bak)
    Say ''
    Say '  Clientes con tia-portal registrado (se actualizarán durante la instalación, con copia .bak previa):'
    $home_ = $env:USERPROFILE; $app = $env:APPDATA
    $cfgs = @(
        @{ n = 'workbuddy';   p = (Join-Path $home_ '.workbuddy\mcp.json') },
        @{ n = 'claude';      p = (Join-Path $app 'Claude\claude_desktop_config.json') },
        @{ n = 'claude-code'; p = (Join-Path $home_ '.claude.json') },
        @{ n = 'cursor';      p = (Join-Path $home_ '.cursor\mcp.json') },
        @{ n = 'vscode';      p = (Join-Path $app 'Code\User\mcp.json') }
    )
    $any = $false
    foreach ($c in $cfgs) {
        if (-not (Test-Path $c.p)) { continue }
        $has = $false
        try { $j = Get-Content $c.p -Raw -Encoding UTF8 | ConvertFrom-Json; $has = ($null -ne $j.mcpServers.'tia-portal') } catch { }
        Say ("    {0,-12} {1}" -f $c.n, $(if ($has) { 'registrado (se actualizará)' } else { 'existe, pero tia-portal no está registrado' }))
        $any = $true
    }
    if (-not $any) { Say '    (No se encontró ninguna configuración de cliente: abra primero el cliente una vez y después instale)' }

    # 8) Conclusión
    Say ''
    if ($psOk -and $supported.Count -gt 0 -and $reachable.Count -gt 0) {
        Say '  Conclusión: se puede instalar. Siguiente paso (sustituya 20 por la versión que quiera usar):'
        Say ''
        Say "    powershell -NoProfile -ExecutionPolicy Bypass -Command `"& '$PSCommandPath' -Version 20`""
        Say ''
    } else {
        Say '  Conclusión: no se cumplen algunos requisitos previos; vea las líneas [warn] anteriores.'
        if ($supported.Count -eq 0) { Say '    · Instale primero TIA Portal V18+ (con la opción Openness) o defina TiaPortalLocation apuntando al directorio de instalación' }
        if ($reachable.Count -eq 0) { Say '    · No hay conexión con GitHub: use el método sin conexión (descargue el ZIP en un equipo con internet, cópielo, descomprímalo y ejecute install-mcp.ps1)' }
        Say ''
    }
    exit 0
}

# ── Sin versión: solo detecta y muestra el siguiente comando (sin adivinar) ──────────────────────
if ($Version -eq 0 -and -not $FollowOpenTia) {
    $tia = Find-TiaPortal
    $supported = @($tia.Keys | Where-Object { $_ -ge 18 } | Sort-Object)

    Say ''
    Say '  TIA Portal Openness MCP —— entrada de instalación en una línea'
    Say ''
    Say '  TIA Portal detectado en este equipo:'
    if ($tia.Count -eq 0) {
        Say '    (No se detectó ninguno) Si está seguro de que está instalado, defina primero TiaPortalLocation y reintente:'
        Say '      setx TiaPortalLocation "D:\Siemens\Automation\Portal V20"'
    }
    foreach ($k in ($tia.Keys | Sort-Object)) {
        $tag = if ($k -ge 18) { 'disponible' } else { 'inferior a V18, no compatible con este MCP' }
        Say ("    V{0,-2}  {1}   [{2}]" -f $k, $tia[$k], $tag)
    }

    if ($supported.Count -eq 0) {
        Die 'Este MCP necesita V18 o superior.'
    }

    Say ''
    Say '  Siguiente paso: copie y ejecute uno de los comandos siguientes (sustituya la versión por la que quiera usar)'
    Say ''
    # Si ya se está dentro del paquete (descomprimido), se muestra el comando local: no hace falta descargar de nuevo ni depender de que raw sea accesible.
    $localInstaller = Join-Path $PSScriptRoot 'install-mcp.ps1'
    $inPackage = Test-Path $localInstaller
    foreach ($v in $supported) {
        if ($inPackage) {
            Say ("    V{0}: powershell -NoProfile -ExecutionPolicy Bypass -File `"{1}`" -TiaMajorVersion {0}" -f $v, $localInstaller)
        } else {
            Say ("    V{0}: powershell -NoProfile -ExecutionPolicy Bypass -Command `"Invoke-WebRequest -UseBasicParsing '{1}' -OutFile .\tia-mcp.zip; Expand-Archive .\tia-mcp.zip -DestinationPath .\tia-mcp-pkg -Force; & .\tia-mcp-pkg\tia-portal-openness-mcp-master\install-mcp.ps1 -TiaMajorVersion {0}`"" -f $v, $ZipUrls[0])
        }
    }
    if ($inPackage) {
        Say ("    Seguir el TIA abierto: powershell -NoProfile -ExecutionPolicy Bypass -File `"{0}`" -FollowOpenTia" -f $localInstaller)
    } else {
        Say ("    Seguir el TIA abierto: powershell -NoProfile -ExecutionPolicy Bypass -Command `"Invoke-WebRequest -UseBasicParsing '{0}' -OutFile .\tia-mcp.zip; Expand-Archive .\tia-mcp.zip -DestinationPath .\tia-mcp-pkg -Force; & .\tia-mcp-pkg\tia-portal-openness-mcp-master\install-mcp.ps1 -FollowOpenTia`"" -f $ZipUrls[0])
    }
    Say ''
    Say '  (Si después quiere cambiar de versión: ejecute switch-version.ps1 en el directorio de instalación)'
    Say ''
    exit 0
}

if ($Version -gt 0 -and $FollowOpenTia) {
    Die 'Version y FollowOpenTia son excluyentes: elija solo uno.'
}
if ($Version -gt 0 -and $Version -lt 18) {
    Die "V$Version es inferior a V18 y no es compatible con este MCP."
}

# Fail before downloading/unpacking anything. Elevate as the same TIA user, not
# another administrator: both the private runtime and interactive task belong to it.
if (-not $DryRun) {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { Die 'Installation requires Windows.' }
    if ($PSVersionTable.PSVersion.Major -ne 5) { Die 'Use Windows PowerShell 5.1 (powershell.exe), not PowerShell Core.' }
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        Die 'Run Windows PowerShell as administrator under the SAME account that runs TIA. HTTP.sys/task/firewall setup requires elevation. No changes were made.'
    }
} else {
    Say '[DryRun] No download, extraction, writes, secrets or task startup. Real installation requires administrator elevation under the TIA user account.'
}

# ── Obtención del paquete ───────────────────────────────────────────────────────────────────────
$pkg = $null
if ($Source) {
    if (-not (Test-Path (Join-Path $Source 'install-mcp.ps1'))) { Die "Source no contiene install-mcp.ps1: $Source" }
    $pkg = (Resolve-Path $Source).Path
} elseif ((Test-Path (Join-Path $Dest 'install-mcp.ps1'))) {
    $pkg = $Dest
    Ok "Se reutiliza el paquete existente: $pkg (para forzar la actualización, elimine este directorio y vuelva a ejecutar)"
} elseif (Test-Path (Join-Path $PSScriptRoot 'install-mcp.ps1')) {
    $pkg = $PSScriptRoot
} elseif ($DryRun) {
    Say "[DryRun] Would download/extract the package to $Dest and invoke install-mcp.ps1."
    Say '[DryRun] Keep local stdio clients; install a private version-matched runtime with a random bearer token, HTTP.sys port 8765, interactive-logon task and Domain/Private LocalSubnet firewall rule.'
    Say '[DryRun] No firewall profile will be enabled. Real installation refuses disabled firewall profiles and task/port/ownership conflicts, and verifies HTTP process/health/authentication without attaching to TIA.'
    exit 0
} else {
    Say ''
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $zip = Join-Path $env:TEMP 'tia-mcp-bootstrap.zip'
    $proxy = if ($env:HTTPS_PROXY) { $env:HTTPS_PROXY } elseif ($env:HTTP_PROXY) { $env:HTTP_PROXY } else { $null }

    $downloaded = $false
    foreach ($u in $ZipUrls) {
        Say "  Descargando el paquete: $u"
        try {
            $iwr = @{ UseBasicParsing = $true; Uri = $u; OutFile = $zip; TimeoutSec = 300 }
            if ($proxy) { $iwr['Proxy'] = $proxy }
            if (Test-Path $zip) { Remove-Item $zip -Force }
            Invoke-WebRequest @iwr
            if ((Get-Item $zip).Length -gt 1024) { $downloaded = $true; break }
        } catch {
            Warn ("  Este canal no está disponible: " + $_.Exception.Message.Split("`n")[0])
        }
    }
    if (-not $downloaded) {
        Die @"
Descarga fallida: los tres canales están inaccesibles. Use uno de los métodos siguientes y vuelva a ejecutar:

  1) Abra con el navegador (o pida a un compañero que se lo envíe):
     https://github.com/$Repo/archive/refs/heads/$Ref.zip
     Descomprímalo en %USERPROFILE%\tia-mcp y ejecute el install-mcp.ps1 que contiene con -TiaMajorVersion <su versión>

  2) Si la red de la empresa exige proxy, configúrelo y vuelva a ejecutar:
     set HTTPS_PROXY=http://<dirección del proxy>:<puerto>
"@
    }
    Ok ("Descargados {0:N0} bytes" -f (Get-Item $zip).Length)
    $tmp = Join-Path $env:TEMP ('tia-mcp-unzip-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    Expand-Archive -Path $zip -DestinationPath $tmp -Force
    $inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
    if (-not $inner) { Die 'El archivo comprimido descargado está vacío.' }
    if (Test-Path $Dest) { Remove-Item $Dest -Recurse -Force }
    Move-Item $inner.FullName $Dest
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $zip -Force -ErrorAction SilentlyContinue
    $pkg = $Dest
    Ok "Descomprimido en $pkg"
}

$installer = Join-Path $pkg 'install-mcp.ps1'
if (-not (Test-Path $installer)) { Die "El paquete no contiene install-mcp.ps1: $pkg" }

# ── Reenvío al instalador (la versión ya está decidida, por lo que no se lanzan preguntas interactivas) ──
# Se usa splatting con tabla hash: un splat de matriz se trata como «parámetros posicionales» y nombres como `-TiaMajorVersion` se pasarían como valor al primer parámetro
# (ocurrió de verdad: '-TiaMajorVersion' se enlazó a -Client y falló la coincidencia de ValidateSet).
$installArgs = @{}
$installArgs['Source'] = $pkg
if ($Version -gt 0) { $installArgs['TiaMajorVersion'] = $Version } else { $installArgs['FollowOpenTia'] = $true }
if ($Lite.IsPresent)   { $installArgs['Lite'] = $true }
if ($DryRun.IsPresent) { $installArgs['DryRun'] = $true }
if ($Direct.IsPresent) { $installArgs['Direct'] = $true }

Say ''
Say ("  Invocando el instalador: install-mcp.ps1 " + (($installArgs.GetEnumerator() | ForEach-Object {
    if ($_.Value -is [bool]) { "-$($_.Key)" } else { "-$($_.Key) $($_.Value)" }
}) -join ' '))
Say ''
$global:LASTEXITCODE = 0
& $installer @installArgs
exit $LASTEXITCODE
