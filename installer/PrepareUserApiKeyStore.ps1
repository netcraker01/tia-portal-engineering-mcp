---
summary: Prepara el almacenamiento privado de la clave MCP para el usuario actual
kind: script
when: Setup va a guardar una clave personal en el perfil del usuario
env: none
---

$ErrorActionPreference = 'Stop'

$local = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
if ([string]::IsNullOrWhiteSpace($local)) {
    throw 'No está disponible el perfil local del usuario.'
}

for ($parent = [IO.DirectoryInfo]::new($local); $null -ne $parent; $parent = $parent.Parent) {
    if (($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'El perfil local contiene un punto de reanálisis.'
    }
}

$user = [Security.Principal.WindowsIdentity]::GetCurrent().User
if ($null -eq $user) {
    throw 'No se pudo determinar el usuario actual de Windows.'
}

$store = Join-Path $local 'TiaMcpTray'
$keyPath = Join-Path $store 'api-key.txt'
if (Test-Path -LiteralPath $store) {
    if (([IO.File]::GetAttributes($store) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'El almacenamiento de la clave es un punto de reanálisis.'
    }

    $security = [IO.Directory]::GetAccessControl($store)
    if (-not $security.AreAccessRulesProtected -or $user -ne $security.GetOwner([Security.Principal.SecurityIdentifier])) {
        throw 'El almacenamiento de la clave tiene un propietario o permisos inseguros.'
    }
    foreach ($rule in $security.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and $user -ne $rule.IdentityReference) {
            throw 'El almacenamiento de la clave es accesible por otra identidad.'
        }
    }
} else {
    $security = [Security.AccessControl.DirectorySecurity]::new()
    $security.SetOwner($user)
    $security.SetAccessRuleProtection($true, $false)
    $rule = [Security.AccessControl.FileSystemAccessRule]::new(
        $user,
        [Security.AccessControl.FileSystemRights]::FullControl,
        [Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit,
        [Security.AccessControl.PropagationFlags]::None,
        [Security.AccessControl.AccessControlType]::Allow
    )
    $security.AddAccessRule($rule)
    [void][IO.Directory]::CreateDirectory($store, $security)
}

if (Test-Path -LiteralPath $keyPath) {
    if (([IO.File]::GetAttributes($keyPath) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'El archivo de la clave es un punto de reanálisis.'
    }
    $keySecurity = [IO.File]::GetAccessControl($keyPath)
    if ($user -ne $keySecurity.GetOwner([Security.Principal.SecurityIdentifier])) {
        throw 'El archivo de la clave pertenece a otra identidad.'
    }
    foreach ($rule in $keySecurity.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Allow -and $user -ne $rule.IdentityReference) {
            throw 'El archivo de la clave es accesible por otra identidad.'
        }
    }
}
