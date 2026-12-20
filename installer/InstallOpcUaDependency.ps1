[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$InstallDir,
    [string]$RuntimeDirectory
)

$ErrorActionPreference = 'Stop'
$packageUrl = 'https://api.nuget.org/v3-flatcontainer/workstation.uaclient/3.2.3/workstation.uaclient.3.2.3.nupkg'
$expectedSha256 = '5853a7fa9aa8481633f5eed1a939b4a7f957759508bcefb309ca24a3bd963347'
$entryName = 'lib/netstandard2.0/Workstation.UaClient.dll'
$licenseEntryName = 'LICENSE.txt'
$packagePath = Join-Path $env:TEMP ('Workstation.UaClient.3.2.3.' + [Guid]::NewGuid().ToString('N') + '.nupkg')
$temporaryFiles = @()
$installedFiles = @()
$archive = $null

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri $packageUrl -OutFile $packagePath
    $actualSha256 = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualSha256 -ne $expectedSha256) {
        throw 'La huella SHA-256 del paquete NuGet no coincide; no se instalará la dependencia OPC UA.'
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($packagePath)
    $entry = $archive.GetEntry($entryName)
    if ($null -eq $entry) {
        throw 'El paquete NuGet verificado no contiene la biblioteca OPC UA esperada.'
    }
    $licenseEntry = $archive.GetEntry($licenseEntryName)
    if ($null -eq $licenseEntry) {
        throw 'El paquete NuGet verificado no contiene el aviso de licencia esperado.'
    }

    if ($RuntimeDirectory) {
        $runtimeDirs = @($RuntimeDirectory)
    } else {
        $runtimeDirs = @()
        foreach ($version in 18, 19, 20, 21) {
            $runtimeDirs += Join-Path $InstallDir "runtime\v$version"
        }
    }

    foreach ($runtimeDir in $runtimeDirs) {
        if (-not (Test-Path -LiteralPath $runtimeDir -PathType Container)) {
            throw "No se encontró la carpeta runtime: $runtimeDir"
        }
        $destination = Join-Path $runtimeDir 'Workstation.UaClient.dll'
        $temporary = "$destination.download"
        $temporaryFiles += $temporary
        $input = $entry.Open()
        try {
            $output = [IO.File]::Create($temporary)
            try { $input.CopyTo($output) } finally { $output.Dispose() }
        } finally {
            $input.Dispose()
        }
    }

    $licenseDir = Join-Path $InstallDir 'licenses'
    New-Item -ItemType Directory -Path $licenseDir -Force | Out-Null
    $licenseTemporary = Join-Path $licenseDir 'Workstation.UaClient-LICENSE.txt.download'
    $temporaryFiles += $licenseTemporary
    $licenseInput = $licenseEntry.Open()
    try {
        $licenseOutput = [IO.File]::Create($licenseTemporary)
        try { $licenseInput.CopyTo($licenseOutput) } finally { $licenseOutput.Dispose() }
    } finally {
        $licenseInput.Dispose()
    }

    foreach ($runtimeDir in $runtimeDirs) {
        $temporary = Join-Path $runtimeDir 'Workstation.UaClient.dll.download'
        $destination = Join-Path $runtimeDir 'Workstation.UaClient.dll'
        Move-Item -LiteralPath $temporary -Destination $destination -Force
        $installedFiles += $destination
    }
    Move-Item -LiteralPath $licenseTemporary -Destination (Join-Path $licenseDir 'Workstation.UaClient-LICENSE.txt') -Force
    $installedFiles += (Join-Path $licenseDir 'Workstation.UaClient-LICENSE.txt')
}
catch {
    foreach ($path in $temporaryFiles + $installedFiles) {
        if (Test-Path -LiteralPath $path) {
            Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        }
    }
    Write-Error -ErrorAction Continue ("No se pudo instalar la dependencia OPC UA oficial desde NuGet. Comprueba la conexión y vuelve a ejecutar el instalador. Detalle: " + $_.Exception.Message)
    exit 1
}
finally {
    if ($null -ne $archive) { $archive.Dispose() }
    if (Test-Path -LiteralPath $packagePath) {
        Remove-Item -LiteralPath $packagePath -Force -ErrorAction SilentlyContinue
    }
}

exit 0
