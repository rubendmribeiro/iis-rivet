function Get-DeployRoot {
    Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'IISRivet.Deploy'
}

function Assert-PlainDirectory([string]$path) {
    if (![IO.Directory]::Exists($path) -or ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Deployment directory is missing or redirects to another location.'
    }
}

function Get-DeploySids {
    @('S-1-5-18', 'S-1-5-32-544')
}

function Add-DirectoryRule($acl, [string]$sid, [Security.AccessControl.FileSystemRights]$rights) {
    $identity = [Security.Principal.SecurityIdentifier]::new($sid)
    $rule = [Security.AccessControl.FileSystemAccessRule]::new($identity, $rights,
        'ContainerInherit, ObjectInherit', 'None', 'Allow')
    $acl.AddAccessRule($rule)
}

function Assert-PrivateDirectory([string]$path) {
    Assert-PlainDirectory $path
    $sids = Get-DeploySids
    $acl = [IO.Directory]::GetAccessControl($path)
    $owner = $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value
    if (!$acl.AreAccessRulesProtected -or $owner -notin $sids) { throw 'Deployment storage has an unsafe owner or ACL.' }
    foreach ($rule in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Value -notin $sids) {
            throw 'Deployment storage grants access to an unexpected account.'
        }
    }
}

function New-PrivateDirectory([string]$path) {
    if (![IO.Directory]::Exists($path)) {
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $acl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
        $acl.SetAccessRuleProtection($true, $false)
        foreach ($sid in (Get-DeploySids)) { Add-DirectoryRule $acl $sid 'FullControl' }
        $null = [IO.Directory]::CreateDirectory($path, $acl)
    }
    Assert-PrivateDirectory $path
}

function Open-DeployLock([string]$directory) {
    try { [IO.File]::Open((Join-Path $directory 'lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch [IO.IOException] { throw 'A deployment is already running for this site.' }
}

function Write-DeployFile([string]$path, [string]$value) {
    $temporary = $path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::WriteAllText($temporary, $value, [Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($temporary, $path, [NullString]::Value) }
        else { [IO.File]::Move($temporary, $path) }
    } finally { [IO.File]::Delete($temporary) }
}

function Read-DeployJson([string]$path) {
    if ([IO.File]::Exists($path)) { ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) }
}

function Write-DeployJson([string]$path, $value) {
    Write-DeployFile $path (ConvertTo-Json -InputObject $value -Depth 10 -Compress)
}

function Open-IisManager {
    Add-Type -Path (Join-Path ([Environment]::SystemDirectory) 'inetsrv\Microsoft.Web.Administration.dll')
    [Microsoft.Web.Administration.ServerManager]::new()
}

function Get-DeploySite($manager, [long]$id, [string]$name) {
    $site = $manager.get_Sites() | Where-Object { $_.Id -eq $id -and $_.Name -ceq $name } | Select-Object -First 1
    if ($null -eq $site -or $null -eq $site.Applications['/'] -or $null -eq $site.Applications['/'].VirtualDirectories['/']) {
        throw 'The target IIS site or its root directory changed.'
    }
    return $site
}

function Open-DeployTasks([bool]$create) {
    $service = New-Object -ComObject 'Schedule.Service'
    $service.Connect()
    try { $folder = $service.GetFolder('\IIS Rivet Deploy') }
    catch {
        if ($_.Exception.GetBaseException().HResult -notin -2147024894, -2147024893) { throw }
        if (!$create) { return $null }
        try { $folder = $service.GetFolder('\').CreateFolder('IIS Rivet Deploy', $null) }
        catch {
            if ($_.Exception.GetBaseException().HResult -ne -2147024713) { throw }
            $folder = $service.GetFolder('\IIS Rivet Deploy')
        }
    }
    return @{ Service = $service; Folder = $folder }
}

function Get-DeployTask($folder, [long]$id) {
    if ($null -eq $folder) { return $null }
    try { $task = $folder.GetTask("Site-$id") }
    catch {
        if ($_.Exception.GetBaseException().HResult -notin -2147024894, -2147024893) { throw }
        return $null
    }
    if ($task.Definition.RegistrationInfo.Source -cne 'IIS Rivet Deploy') { throw 'The scheduled task is owned by another application.' }
    return $task
}
