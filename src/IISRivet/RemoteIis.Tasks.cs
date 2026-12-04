namespace IISRivet;

internal static partial class RemoteIis
{
    internal const string TaskScript = SessionHeader + "\n" + """
                    $request = ConvertFrom-Json -InputObject $operation
                    $scheduler = New-Object -ComObject 'Schedule.Service'
                    $scheduler.Connect()
                    $folderPath = '\IIS Rivet'
                    $account = [Security.Principal.WindowsIdentity]::GetCurrent()
                    $powerShell = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
                    $folder = $null
                    try { $folder = $scheduler.GetFolder($folderPath) }
                    catch {
                        $code = $_.Exception.GetBaseException().HResult
                        if ($code -notin -2147024894, -2147024893) { throw }
                    }
                    function Owned($definition) {
                        return $definition.RegistrationInfo.Source -ceq 'IIS Rivet' -and
                            ([string]$definition.RegistrationInfo.Documentation).StartsWith('IISRivet:http:v1:', [StringComparison]::Ordinal)
                    }
                    function TaskDate($time) {
                        if ($time.Year -ge 2000) { return $time.ToString("yyyy-MM-dd'T'HH:mm:ss", [Globalization.CultureInfo]::InvariantCulture) }
                    }
                    function DescribeTask($task, $definition) {
                        $data = @{ Name = $task.Name; Xml = $task.Xml; Enabled = $task.Enabled; Running = $task.State -eq 4;
                            Next = if ($task.Enabled) { TaskDate $task.NextRunTime }; Last = TaskDate $task.LastRunTime;
                            Result = $task.LastTaskResult; Documentation = $definition.RegistrationInfo.Documentation;
                            Managed = $false; Frequency = 0; Start = $null; Interval = $null; DayMask = 0 }
                        if ($definition.Triggers.Count -ne 1 -or $definition.Actions.Count -ne 1 -or
                            $definition.Principal.RunLevel -ne 0) { return $data }
                        $action = $definition.Actions.Item(1)
                        if ($action.Type -ne 0 -or $action.Path -ne $powerShell) { return $data }
                        $userId = [string]([xml]$task.Xml).Task.Principals.Principal.UserId
                        $logon = [int]$definition.Principal.LogonType
                        $serviceAccount = $userId -in 'S-1-5-19', 'LocalService' -or $userId.EndsWith('\LocalService', [StringComparison]::OrdinalIgnoreCase)
                        $sameUser = $userId -in $account.User.Value, $account.Name
                        if (!(($logon -eq 5 -and $serviceAccount) -or ($logon -eq 3 -and $sameUser))) { return $data }
                        $trigger = $definition.Triggers.Item(1)
                        if (!$trigger.Enabled -or $trigger.EndBoundary) { return $data }
                        switch ([int]$trigger.Type) {
                            2 { if ($trigger.DaysInterval -ne 1 -or $trigger.Repetition.Interval) { return $data } }
                            3 {
                                if ($trigger.WeeksInterval -ne 1 -or $trigger.Repetition.Interval) { return $data }
                                $data.DayMask = [int]$trigger.DaysOfWeek
                            }
                            1 {
                                if (!$trigger.Repetition.Interval -or $trigger.Repetition.Duration) { return $data }
                                $data.Interval = [string]$trigger.Repetition.Interval
                            }
                            default { return $data }
                        }
                        $data.Frequency = [int]$trigger.Type
                        $data.Start = [string]$trigger.StartBoundary
                        $data.Managed = $true
                        return $data
                    }
                    try {
                        if ($request.Operation -eq 'List') {
                            $data = @(if ($null -ne $folder) {
                                $tasks = $folder.GetTasks(0)
                                for ($i = 1; $i -le $tasks.Count; $i++) {
                                    $task = $tasks.Item($i)
                                    $definition = $task.Definition
                                    if (Owned $definition) { DescribeTask $task $definition }
                                }
                            })
                            ConvertTo-Json -InputObject $data -Depth 5 -Compress
                            return
                        }
                        if ($request.Operation -eq 'SetMachineVariable') {
                            if ([string]$request.Name -cnotmatch '^[A-Za-z_][A-Za-z0-9_]{0,99}$') { throw 'Invalid variable name.' }
                            $value = [string]$request.Input.Value
                            if ([string]::IsNullOrWhiteSpace($value) -or $value.IndexOfAny([char[]](0, 10, 13)) -ge 0) { throw 'Invalid variable value.' }
                            [Environment]::SetEnvironmentVariable([string]$request.Name, $value, 'Machine')
                            'true'
                            return
                        }
                        if ($request.Name -notmatch '^HTTP-[1-9]\d*-[0-9a-f]{32}$') { throw 'Invalid HTTP task key.' }
                        if ($request.Operation -eq 'Save') {
                            $job = $request.Input.Job
                            Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
                            $manager = [Microsoft.Web.Administration.ServerManager]::new()
                            try {
                                if ($null -eq ($manager.get_Sites() | Where-Object { $_.Id -eq $request.Id } | Select-Object -First 1)) {
                                    throw 'The remote site no longer exists.'
                                }
                            } finally { $manager.Dispose() }
                            $edit = $null -ne $request.Previous
                            if ($edit) {
                                if ($null -eq $folder) { throw 'The remote task folder is missing.' }
                                $task = $folder.GetTask([string]$request.Name)
                                $definition = $task.Definition
                                if (!(Owned $definition) -or $task.Xml -cne $request.Previous) {
                                    throw 'The scheduled task changed. Refresh before editing.'
                                }
                                $definition.Settings.Enabled = $task.Enabled
                                $registration = 4
                            } else {
                                if ($null -eq $folder) {
                                    try { $folder = $scheduler.GetFolder('\').CreateFolder('IIS Rivet', $null) }
                                    catch {
                                        if ($_.Exception.GetBaseException().HResult -ne -2147024713) { throw }
                                        $folder = $scheduler.GetFolder($folderPath)
                                    }
                                }
                                $definition = $scheduler.NewTask(0)
                                $definition.RegistrationInfo.Source = 'IIS Rivet'
                                $definition.RegistrationInfo.Author = 'IIS Rivet'
                                $definition.Settings.MultipleInstances = 2
                                $definition.Settings.DisallowStartIfOnBatteries = $false
                                $definition.Settings.StopIfGoingOnBatteries = $false
                                $definition.Settings.StartWhenAvailable = $true
                                $registration = 2
                            }
                            $definition.RegistrationInfo.Description = "HTTP - $($job.Name)"
                            $definition.RegistrationInfo.Documentation = [string]$request.Input.Documentation
                            $user = if ($job.Account -eq 0) { 'S-1-5-19' } else { $account.User.Value }
                            $logonType = if ($job.Account -eq 0) { 5 } else { 3 }
                            $definition.Principal.UserId = $user
                            $definition.Principal.LogonType = $logonType
                            $definition.Principal.RunLevel = 0
                            if ($request.Input.ReplaceTrigger) {
                                $null = $definition.Triggers.Clear()
                                $now = [DateTime]::Now
                                $time = [TimeSpan]::ParseExact($request.Input.Clock, 'hh\:mm', [Globalization.CultureInfo]::InvariantCulture)
                                switch ([int]$job.Frequency) {
                                    0 {
                                        $trigger = $definition.Triggers.Create(2)
                                        $trigger.DaysInterval = 1
                                        $start = $now.Date.Add($time)
                                        if ($start -le $now) { $start = $start.AddDays(1) }
                                    }
                                    1 {
                                        $trigger = $definition.Triggers.Create(3)
                                        $trigger.WeeksInterval = 1
                                        $trigger.DaysOfWeek = [int16](1 -shl [int]$job.Day)
                                        $days = ([int]$job.Day - [int]$now.DayOfWeek + 7) % 7
                                        $start = $now.Date.AddDays($days).Add($time)
                                        if ($start -le $now) { $start = $start.AddDays(7) }
                                    }
                                    2 {
                                        $trigger = $definition.Triggers.Create(1)
                                        $trigger.Repetition.Interval = [string]$request.Input.Interval
                                        $start = $now.AddMinutes($job.Minutes)
                                    }
                                    default { throw 'Unsupported task schedule.' }
                                }
                                $trigger.StartBoundary = $start.ToString("yyyy-MM-dd'T'HH:mm:ss", [Globalization.CultureInfo]::InvariantCulture)
                            }
                            $action = if ($edit) { $definition.Actions.Item(1) } else { $definition.Actions.Create(0) }
                            $action.Path = $powerShell
                            $action.Arguments = [string]$request.Input.Arguments
                            $null = $folder.RegisterTaskDefinition([string]$request.Name, $definition, $registration, $user, $null, $logonType, $null)
                        } else {
                            if ($null -eq $folder) { throw 'The remote task folder is missing.' }
                            $task = $folder.GetTask([string]$request.Name)
                            if (!(Owned $task.Definition)) { throw 'The task is not managed by IIS Rivet.' }
                            switch ($request.Operation) {
                                'Run' {
                                    if (!$task.Enabled) { throw 'Enable this task before running it.' }
                                    $null = $task.Run($null)
                                }
                                'Enable' { $task.Enabled = $true }
                                'Disable' { $task.Enabled = $false }
                                'Delete' { $null = $folder.DeleteTask([string]$request.Name, 0) }
                                default { throw 'Unsupported task operation.' }
                            }
                        }
                        'true'
                    } finally { $account.Dispose() }
                }
                [Console]::WriteLine([string]$result)
        """ + "\n" + SessionFooter;
}
