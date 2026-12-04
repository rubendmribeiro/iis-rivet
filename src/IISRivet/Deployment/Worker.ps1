$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# Windows PowerShell 5.1 on older servers may default to TLS 1.0; GitHub requires TLS 1.2.
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.Net.Http
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.Security

function Get-CurrentPath {
    $manager = Open-IisManager
    try { [string](Get-DeploySite $manager $deploymentSiteId $config.Site).Applications['/'].VirtualDirectories['/'].PhysicalPath }
    finally { $manager.Dispose() }
}

function Set-PublishedPath([string]$expected, [string]$destination) {
    $manager = Open-IisManager
    try {
        $site = Get-DeploySite $manager $deploymentSiteId $config.Site
        $virtual = $site.Applications['/'].VirtualDirectories['/']
        if ($virtual.PhysicalPath -cne $expected) { throw 'The physical path changed outside Automatic deploy.' }
        $folder = [Environment]::ExpandEnvironmentVariables($destination)
        if ($folder -notmatch '^[A-Za-z]:\\' -or ![IO.Directory]::Exists($folder)) { throw 'The target deployment directory is unavailable.' }
        $virtual.PhysicalPath = $destination
        $manager.CommitChanges()
    } finally { $manager.Dispose() }
    if ((Get-CurrentPath) -cne $destination) { throw 'IIS did not confirm the new physical path.' }
}

function Add-History([string]$status, [string]$sha, [string]$detail) {
    $last = $state.History | Select-Object -First 1
    if ($null -eq $last -or $last.State -cne $status -or $last.Commit -cne $sha -or $last.Detail -cne $detail) {
        $state.History = @(@{ When = [DateTimeOffset]::UtcNow.ToString('o'); State = $status; Commit = $sha; Detail = $detail }) +
            @($state.History | Select-Object -First 19)
    }
    Write-DeployJson $statePath $state
}

function Recover-Pending {
    $pending = $state.Pending
    if ($null -eq $pending) { return }
    $actual = Get-CurrentPath
    if ($actual -ceq $pending.To) { Set-PublishedPath $pending.To $pending.From }
    elseif ($actual -cne $pending.From) { throw 'IIS uses another physical path. Automatic recovery was paused.' }
    $state.Pending = $null
    if ($pending.Commit) { $state.Rejected = $pending.Commit }
    Add-History 'reverted' $pending.Commit ''
}

function New-Client([int]$seconds) {
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $false
    $handler.UseCookies = $false
    $client = [Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds($seconds)
    return $client
}

function Invoke-GitHub([string]$path) {
    $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get, "https://api.github.com/$path")
    $request.Headers.UserAgent.ParseAdd('IISRivet-Deploy')
    $request.Headers.Accept.ParseAdd('application/vnd.github+json')
    $request.Headers.Authorization = [Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $token)
    try { return $api.SendAsync($request).GetAwaiter().GetResult() }
    catch { throw 'Could not reach the GitHub API from the IIS server.' }
    finally { $request.Dispose() }
}

function Read-GitHub([string]$path) {
    $response = Invoke-GitHub $path
    try {
        if (!$response.IsSuccessStatusCode) { throw ('GitHub API returned HTTP ' + [int]$response.StatusCode + '.') }
        ConvertFrom-Json -InputObject ($response.Content.ReadAsStringAsync().GetAwaiter().GetResult())
    } finally { $response.Dispose() }
}

function Save-GitHubArchive([long]$artifact, [string]$digest, [string]$file) {
    $response = Invoke-GitHub "$base/actions/artifacts/$artifact/zip"
    try {
        if ([int]$response.StatusCode -ne 302) { throw ('GitHub artifact download returned HTTP ' + [int]$response.StatusCode + '.') }
        $uri = $response.Headers.Location
    } finally { $response.Dispose() }
    if ($null -eq $uri -or !$uri.IsAbsoluteUri -or $uri.Scheme -cne 'https' -or $uri.UserInfo -or
        $uri.Host -notmatch '\.(?:blob\.core\.windows\.net|githubusercontent\.com)$') {
        throw 'GitHub returned an unsupported artifact download location.'
    }
    $client = New-Client 240
    $limit = 512MB
    try {
        $response = $client.GetAsync($uri, [Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
        try {
            if (!$response.IsSuccessStatusCode -or $response.Content.Headers.ContentLength -gt $limit) {
                throw 'GitHub download failed or exceeded its size limit.'
            }
            $data = $response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
            $output = [IO.File]::Open($file, 'CreateNew', 'Write', 'None')
            try {
                $buffer = [byte[]]::new(65536)
                $size = [long]0
                $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromMinutes(5))
                try {
                    while (($count = $data.ReadAsync($buffer, 0, $buffer.Length, $timeout.Token).GetAwaiter().GetResult()) -gt 0) {
                        $size += $count
                        if ($size -gt $limit) { throw 'The artifact exceeded the download size limit.' }
                        $output.Write($buffer, 0, $count)
                    }
                } finally { $timeout.Dispose() }
            } finally { $output.Dispose(); $data.Dispose() }
        } finally { $response.Dispose() }
    } catch { throw 'The GitHub artifact could not be downloaded within the permitted size or time.' }
    finally { $client.Dispose() }
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    if ('sha256:' + $hash -ne $digest) { throw 'The downloaded artifact did not match its GitHub SHA-256 digest.' }
}

function Expand-DeployArchive([string]$file, [string]$destination) {
    $stream = [IO.File]::OpenRead($file)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, 'Read', $true)
        try {
            if ($archive.Entries.Count -eq 0 -or $archive.Entries.Count -gt 25000) { throw 'The deployment archive has an invalid entry count.' }
            $rootPath = [IO.Path]::GetFullPath($destination) + '\'
            $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            $expanded = [long]0
            $files = 0
            foreach ($entry in $archive.Entries) {
                $name = $entry.FullName.Replace('\', '/')
                $segments = $name.TrimEnd('/').Split('/')
                if (!$paths.Add($name.TrimEnd('/')) -or ($segments | Where-Object {
                    $_ -in '', '.', '..' -or $_ -match '[<>:"|?*\x00-\x1f]|[ .]$|^(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)'
                }) -or (($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) {
                    throw 'The archive contains an unsafe path, link or duplicate entry.'
                }
                $path = [IO.Path]::GetFullPath((Join-Path $destination ($segments -join '\')))
                if (!$path.StartsWith($rootPath, [StringComparison]::OrdinalIgnoreCase)) { throw 'The archive path escapes the deployment directory.' }
                if ($name.EndsWith('/')) { $null = [IO.Directory]::CreateDirectory($path); continue }
                if ($segments[0] -ieq 'app_offline.htm') { throw 'Remove app_offline.htm from the deployment artifact.' }
                $expanded += $entry.Length
                if ($expanded -gt 1GB) { throw 'The expanded artifact exceeded its size limit.' }
                $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
                $data = $entry.Open()
                try {
                    $output = [IO.File]::Open($path, 'CreateNew', 'Write', 'None')
                    try {
                        $size = [long]0
                        $buffer = [byte[]]::new(65536)
                        while (($count = $data.Read($buffer, 0, $buffer.Length)) -gt 0) {
                            $size += $count
                            if ($size -gt $entry.Length) { throw 'Invalid archive entry length.' }
                            $output.Write($buffer, 0, $count)
                        }
                        if ($size -ne $entry.Length) { throw 'Incomplete archive entry.' }
                    } finally { $output.Dispose() }
                } finally { $data.Dispose() }
                $files++
            }
            if ($files -eq 0) { throw 'The deployment artifact has no files.' }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
}

function Test-Deployment([string]$url) {
    if (!$url) { return }
    $client = New-Client 5
    try {
        for ($attempt = 0; $attempt -lt 6; $attempt++) {
            try {
                $response = $client.GetAsync($url, [Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
                try { if ($response.IsSuccessStatusCode) { return } } finally { $response.Dispose() }
            } catch [Net.Http.HttpRequestException] {} catch [Threading.Tasks.TaskCanceledException] {}
            if ($attempt -lt 5) { Start-Sleep -Seconds 3 }
        }
        throw 'The health check did not return HTTP success.'
    } finally { $client.Dispose() }
}

function Remove-UnusedVersions {
    try { if ((Get-CurrentPath) -cne $state.Path) { return } } catch { return }
    foreach ($item in (Get-ChildItem -LiteralPath $versions -Directory)) {
        if ($item.Name -match '^[a-f0-9]{32}$' -and !$item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -and
            $item.FullName -notin $state.Path, $state.PreviousPath) {
            try { [IO.Directory]::Delete($item.FullName, $true) }
            catch [IO.IOException] {} catch [UnauthorizedAccessException] {}
        }
    }
}

$root = Get-DeployRoot
$directory = Join-Path $root "site-$deploymentSiteId"
Assert-PrivateDirectory $root
Assert-PrivateDirectory $directory
try { $lock = Open-DeployLock $directory } catch { exit 0 }
$api = $null
$archivePath = $null
$exitCode = 0
try {
    $config = Read-DeployJson (Join-Path $directory 'config.json')
    if ($null -eq $config) { throw 'Deployment settings are missing.' }
    $statePath = Join-Path $directory 'state.json'
    $commandPath = Join-Path $directory 'command'
    foreach ($oldArchive in (Get-ChildItem -LiteralPath $directory -File -Filter '*.zip')) {
        if ($oldArchive.Name -match '^[a-f0-9]{32}\.zip$' -and !$oldArchive.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            [IO.File]::Delete($oldArchive.FullName)
        }
    }
    $versions = Join-Path $directory 'versions'
    $null = [IO.Directory]::CreateDirectory($versions)
    Assert-PlainDirectory $versions
    $state = Read-DeployJson $statePath
    if ($null -eq $state) {
        $state = [pscustomobject]@{ Path = Get-CurrentPath; Commit = $null; Target = $null; PreviousPath = $null;
            PreviousCommit = $null; PreviousTarget = $null; Pending = $null; Rejected = $null; History = @() }
    }
    $sha = $null
    try {
        Recover-Pending
        $command = if ([IO.File]::Exists($commandPath)) { [IO.File]::ReadAllText($commandPath) } else { '' }
        [IO.File]::Delete($commandPath)
        if ($command -eq 'Rollback') {
            if (!$state.PreviousPath) { throw 'There is no previous deployment to restore.' }
            $state.Pending = @{ From = $state.Path; To = $state.PreviousPath; Commit = $null }
            Write-DeployJson $statePath $state
            Set-PublishedPath $state.Path $state.PreviousPath
            $state.Rejected = $state.Commit
            $state.Path = $state.PreviousPath
            $state.Commit = $state.PreviousCommit
            $state.Target = $state.PreviousTarget
            $state.PreviousPath = $state.PreviousCommit = $state.PreviousTarget = $state.Pending = $null
            Add-History 'rolledback' $state.Commit ''
        } elseif ($config.Plan.Automatic -or $command -eq 'Run') {
            $plan = $config.Plan
            $target = [string]::Join('|', @($plan.Repository, $plan.Branch, $plan.Workflow, $plan.Artifact))
            $entropy = [Text.Encoding]::UTF8.GetBytes("IISRivet Deploy $deploymentSiteId")
            $bytes = [Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($config.Token), $entropy, 'LocalMachine')
            try { $token = [Text.Encoding]::UTF8.GetString($bytes) }
            finally { [Array]::Clear($bytes, 0, $bytes.Length) }
            $api = New-Client 24
            $base = "repos/$($plan.Repository)"
            $branch = [uri]::EscapeDataString($plan.Branch)
            $workflow = [uri]::EscapeDataString($plan.Workflow)
            $head = Read-GitHub "$base/branches/$branch"
            $sha = [string]$head.commit.sha
            if ($sha -notmatch '^[0-9a-f]{40}$') { throw 'GitHub returned an invalid commit.' }
            if ($state.Commit -cne $sha -or $state.Target -cne $target) {
                if ($state.Rejected -cne $sha -or $command -eq 'Run') {
                    $runsPath = "$base/actions/workflows/$workflow/runs"
                    $runs = Read-GitHub ($runsPath + "?branch=$branch&event=push&head_sha=$sha&per_page=10")
                    $run = $runs.workflow_runs | Where-Object { $_.head_sha -ceq $sha -and $_.head_branch -ceq $plan.Branch -and $_.event -ceq 'push' } |
                        Sort-Object created_at -Descending | Select-Object -First 1
                    if ($null -eq $run -or $run.status -ne 'completed') { Add-History 'waiting' $sha ''; return }
                    if ($run.conclusion -ne 'success') { Add-History 'buildfailed' $sha ''; exit 1 }
                    $artifacts = Read-GitHub "$base/actions/runs/$([long]$run.id)/artifacts?name=$([uri]::EscapeDataString($plan.Artifact))&per_page=100"
                    $matching = @($artifacts.artifacts | Where-Object { $_.name -ceq $plan.Artifact -and !$_.expired })
                    if ($matching.Count -ne 1 -or $matching[0].digest -notmatch '^sha256:[0-9a-f]{64}$' -or $matching[0].size_in_bytes -gt 512MB) {
                        throw 'The run must contain one unexpired artifact with a GitHub SHA-256 digest.'
                    }
                    if ((Get-CurrentPath) -cne $state.Path) { throw 'The physical path changed outside Automatic deploy.' }
                    $archivePath = Join-Path $directory ([Guid]::NewGuid().ToString('N') + '.zip')
                    $next = Join-Path $versions ([Guid]::NewGuid().ToString('N'))
                    Save-GitHubArchive ([long]$matching[0].id) $matching[0].digest $archivePath
                    $null = [IO.Directory]::CreateDirectory($next)
                    Expand-DeployArchive $archivePath $next
                    $acl = [IO.Directory]::GetAccessControl($next)
                    foreach ($sid in @('S-1-5-17', 'S-1-5-32-568')) { Add-DirectoryRule $acl $sid 'ReadAndExecute' }
                    [IO.Directory]::SetAccessControl($next, $acl)
                    $state.Pending = @{ From = $state.Path; To = $next; Commit = $sha }
                    Write-DeployJson $statePath $state
                    Set-PublishedPath $state.Path $next
                    Test-Deployment $plan.HealthUrl
                    $state.PreviousPath = $state.Path
                    $state.PreviousCommit = $state.Commit
                    $state.PreviousTarget = $state.Target
                    $state.Path = $next
                    $state.Commit = $sha
                    $state.Target = $target
                    $state.Pending = $state.Rejected = $null
                    Add-History 'published' $sha ''
                }
            }
        }
    } catch {
        $message = $_.Exception.Message
        try { Recover-Pending }
        catch { $message += ' Recovery failed: ' + $_.Exception.Message }
        Add-History 'failed' $sha $message
        $exitCode = 1
    }
    if ($null -eq $state.Pending) { Remove-UnusedVersions }
} finally {
    if ($null -ne $api) { $api.Dispose() }
    if ($archivePath) { [IO.File]::Delete($archivePath) }
    $lock.Dispose()
}
exit $exitCode
