$request = ConvertFrom-Json -InputObject $operation
$id = [long]$request.Id
if ($id -lt 1 -or [string]::IsNullOrWhiteSpace($request.Name)) { throw 'Select an IIS site.' }
$root = Get-DeployRoot
$directory = Join-Path $root "site-$id"
$configPath = Join-Path $directory 'config.json'
$statePath = Join-Path $directory 'state.json'
$commandPath = Join-Path $directory 'command'
$result = $false

switch ($request.Operation) {
    'Status' {
        $result = @{ Plan = $null; Running = $false; TaskInstalled = $false; Current = $null; CanRollback = $false; History = @() }
        if ([IO.Directory]::Exists($directory)) {
            Assert-PrivateDirectory $root
            Assert-PrivateDirectory $directory
            $config = Read-DeployJson $configPath
            if ($null -ne $config -and $config.Site -ceq $request.Name) {
                $task = Get-DeployTask (Open-DeployTasks $false).Folder $id
                $state = Read-DeployJson $statePath
                $result.Plan = $config.Plan
                $result.TaskInstalled = $null -ne $task
                $result.Running = $null -ne $task -and $task.State -in 2, 4
                $result.Current = $state.Commit
                $result.CanRollback = [bool]$state.PreviousPath
                $result.History = @($state.History | Where-Object { $_ })
            }
        }
    }
    'Save' {
        $inputData = $request.Input
        $plan = $inputData.Plan
        if ($plan.Repository -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.-]{1,100}$' -or
            ($plan.Repository.Split('/')[-1]) -in '.', '..' -or
            $plan.Branch -notmatch '^[^\s\p{C}]{1,250}$' -or
            $plan.Workflow -notmatch '^(?:[0-9]+|[A-Za-z0-9_-][A-Za-z0-9._-]{0,120}\.ya?ml)$' -or
            $plan.Artifact -notmatch '^[A-Za-z0-9_.-]{1,120}$' -or
            $plan.Minutes -lt 1 -or $plan.Minutes -gt 1440 -or
            $inputData.Token -notmatch '^github_pat_[A-Za-z0-9_]{20,250}$') {
            throw 'Check the repository, branch, workflow, artifact and interval.'
        }
        if ($plan.HealthUrl) {
            $uri = $null
            if (![uri]::TryCreate($plan.HealthUrl, [UriKind]::Absolute, [ref]$uri) -or
                $uri.Scheme -notin 'http', 'https' -or $uri.UserInfo -or $uri.Fragment) { throw 'Enter a valid HTTP or HTTPS health check URL.' }
        }
        $manager = Open-IisManager
        try { $site = Get-DeploySite $manager $id $request.Name; $currentPath = [string]$site.Applications['/'].VirtualDirectories['/'].PhysicalPath }
        finally { $manager.Dispose() }
        $expanded = [Environment]::ExpandEnvironmentVariables($currentPath)
        if ($expanded -notmatch '^[A-Za-z]:\\' -or ![IO.Directory]::Exists($expanded)) { throw 'The IIS site must use an existing local physical path.' }
        New-PrivateDirectory $root
        New-PrivateDirectory $directory
        $lock = Open-DeployLock $directory
        try {
            $old = Read-DeployJson $configPath
            if ($null -ne $old -and $old.Site -cne $request.Name) { throw 'The site identity changed. The previous deployment configuration was kept.' }
            $workers = Join-Path $directory 'Worker.ps1'
            Write-DeployFile $workers ([string]$inputData.Worker)
            Add-Type -AssemblyName System.Security
            $clear = [Text.Encoding]::UTF8.GetBytes([string]$inputData.Token)
            try {
                $entropy = [Text.Encoding]::UTF8.GetBytes("IISRivet Deploy $id")
                $encrypted = [Security.Cryptography.ProtectedData]::Protect($clear, $entropy, 'LocalMachine')
            } finally { [Array]::Clear($clear, 0, $clear.Length) }
            $config = @{ Site = [string]$request.Name; Plan = $plan; Token = [Convert]::ToBase64String($encrypted) }
            $tasks = Open-DeployTasks $true
            $existing = Get-DeployTask $tasks.Folder $id
            $definition = $tasks.Service.NewTask(0)
            $definition.RegistrationInfo.Source = 'IIS Rivet Deploy'
            $definition.RegistrationInfo.Description = 'Apply a successful GitHub Actions artifact to this IIS site.'
            $definition.Settings.MultipleInstances = 2
            $definition.Settings.StartWhenAvailable = $true
            $definition.Settings.DisallowStartIfOnBatteries = $false
            $definition.Settings.StopIfGoingOnBatteries = $false
            $definition.Settings.ExecutionTimeLimit = 'PT30M'
            $definition.Principal.UserId = 'S-1-5-18'
            $definition.Principal.LogonType = 5
            $trigger = $definition.Triggers.Create(1)
            $trigger.StartBoundary = [DateTime]::Now.AddMinutes([int]$plan.Minutes).ToString("yyyy-MM-dd'T'HH:mm:ss", [Globalization.CultureInfo]::InvariantCulture)
            $trigger.Repetition.Interval = [Xml.XmlConvert]::ToString([TimeSpan]::FromMinutes($plan.Minutes))
            $trigger.Enabled = [bool]$plan.Automatic
            $action = $definition.Actions.Create(0)
            $action.Path = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
            $action.WorkingDirectory = [Environment]::SystemDirectory
            $command = '$deploymentSiteId = ' + $id + '; $p = Join-Path ([Environment]::GetFolderPath(''CommonApplicationData'')) ' +
                "'IISRivet.Deploy\site-$id\Worker.ps1'; " + '& ([ScriptBlock]::Create([IO.File]::ReadAllText($p)))'
            $action.Arguments = '-NoLogo -NoProfile -NonInteractive -EncodedCommand ' +
                [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
            Write-DeployJson $configPath $config
            try {
                $registration = if ($null -eq $existing) { 2 } else { 4 }
                $null = $tasks.Folder.RegisterTaskDefinition("Site-$id", $definition, $registration, 'S-1-5-18', $null, 5, $null)
                $result = $true
            } catch {
                if ($null -eq $old) { [IO.File]::Delete($configPath) }
                else { Write-DeployJson $configPath $old }
                throw
            }
        } finally { $lock.Dispose() }
    }
    'Remove' {
        Assert-PrivateDirectory $root
        Assert-PrivateDirectory $directory
        $lock = Open-DeployLock $directory
        try {
            $config = Read-DeployJson $configPath
            if ($null -eq $config -or $config.Site -cne $request.Name) { throw 'The deployment configuration changed.' }
            $task = Get-DeployTask (Open-DeployTasks $false).Folder $id
            if ($null -ne $task) {
                if ($task.State -in 2, 4) { throw 'A deployment is already running for this site.' }
                if ((Read-DeployJson $statePath).Pending) { throw 'Run a deployment check first to recover the unfinished publication.' }
                $tasks = Open-DeployTasks $false
                $null = $tasks.Folder.DeleteTask("Site-$id", 0)
            }
            foreach ($path in @($configPath, $commandPath, $statePath, (Join-Path $directory 'Worker.ps1'))) {
                [IO.File]::Delete($path)
            }
            $result = $true
        } finally { $lock.Dispose() }
    }
    { $_ -in 'Run', 'Rollback' } {
        Assert-PrivateDirectory $root
        Assert-PrivateDirectory $directory
        $lock = Open-DeployLock $directory
        try {
            $config = Read-DeployJson $configPath
            if ($null -eq $config -or $config.Site -cne $request.Name) { throw 'Set up Automatic deploy first.' }
            $task = Get-DeployTask (Open-DeployTasks $false).Folder $id
            if ($null -eq $task) { throw 'The deployment task is missing. Save the settings again.' }
            if ($task.State -in 2, 4) { throw 'A deployment is already running for this site.' }
            # Not queued nor running, and the lock is ours: a command left by a worker that failed early is stale.
            if ([IO.File]::Exists($commandPath)) { [IO.File]::Delete($commandPath) }
            $state = Read-DeployJson $statePath
            if ($request.Operation -eq 'Rollback' -and !$state.PreviousPath) { throw 'There is no previous deployment to restore.' }
            Write-DeployFile $commandPath $request.Operation
        } finally { $lock.Dispose() }
        try { $null = $task.Run($null); $result = $true }
        catch { [IO.File]::Delete($commandPath); throw }
    }
    default { throw 'Unsupported deployment operation.' }
}
ConvertTo-Json -InputObject $result -Depth 10 -Compress
