namespace IISRivet;

internal static partial class RemoteIis
{
    internal const string LogScript = SessionHeader + "\n" + """
                    $request = ConvertFrom-Json -InputObject $operation
                    $scope = $request.Input.Scope
                    $notices = [Collections.Generic.List[string]]::new()
                    $files = [Collections.Generic.List[object]]::new()
                    $events = [Collections.Generic.List[object]]::new()
                    $sites = @()
                    function ReadBytes($stream, [int]$count) {
                        $buffer = [byte[]]::new($count)
                        $total = 0
                        while ($total -lt $count) {
                            $read = $stream.Read($buffer, $total, $count - $total)
                            if ($read -eq 0) { break }
                            $total += $read
                        }
                        return [Text.Encoding]::UTF8.GetString($buffer, 0, $total)
                    }
                    try {
                        Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
                        $manager = [Microsoft.Web.Administration.ServerManager]::new()
                        try {
                            $sites = @($manager.get_Sites() | ForEach-Object {
                                @{ Id = $_.Id; Name = $_.Name; Directory = $_.LogFile.Directory;
                                    Routes = @($_.Applications | Sort-Object { -$_.Path.Length } | ForEach-Object {
                                        @{ Path = $_.Path; Pool = $_.ApplicationPoolName }
                                    }) }
                            })
                            $configuration = $manager.GetApplicationHostConfiguration().GetSection('system.applicationHost/log')
                            $directories = @(switch ([string]$configuration['centralLogFileMode']) {
                                { $_ -in '2', 'CentralW3C' } {
                                    $directory = [Environment]::ExpandEnvironmentVariables([string]$configuration.GetChildElement('centralW3CLogFile')['directory'])
                                    @{ Path = $directory; Site = $null }
                                    @{ Path = (Join-Path $directory 'W3SVC'); Site = $null }
                                }
                                { $_ -in '1', 'CentralBinary' } { $notices.Add('O IIS usa logs binários centralizados. A vista HTTP requer ficheiros W3C.') }
                                default {
                                    foreach ($site in $sites) {
                                        if ($null -ne $scope.SiteId -and $site.Id -ne $scope.SiteId) { continue }
                                        if ($null -ne $scope.Pool -and $scope.Pool -notin $site.Routes.Pool) { continue }
                                        $directory = [Environment]::ExpandEnvironmentVariables([string]$site.Directory)
                                        if ([IO.Path]::IsPathRooted($directory)) {
                                            @{ Path = (Join-Path $directory "W3SVC$($site.Id)"); Site = $site.Id }
                                        }
                                    }
                                }
                            })
                        } finally { $manager.Dispose() }

                        $recent = @(foreach ($dir in $directories) {
                            try {
                                if ([IO.Path]::IsPathRooted($dir.Path)) {
                                    Get-ChildItem -LiteralPath $dir.Path -File -Filter '*.log' |
                                        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 3 |
                                        ForEach-Object { @{ File = $_; Site = $dir.Site } }
                                }
                            } catch [System.Management.Automation.ItemNotFoundException] {
                            } catch { $notices.Add("$($dir.Path): $($_.Exception.Message)") }
                        })
                        foreach ($item in ($recent | Sort-Object { $_.File.LastWriteTimeUtc } -Descending | Select-Object -First 18)) {
                            try {
                                $path = $item.File.FullName
                                $stream = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite, Delete')
                                try {
                                    $limit = if ($null -eq $scope.SiteId) { 98304 } else { 524288 }
                                    $length = $stream.Length
                                    $start = [Math]::Max(0, $length - $limit)
                                    $head = $null
                                    if ($start -gt 0) {
                                        $head = ReadBytes $stream 8192
                                        $stream.Position = $start - 1
                                    }
                                    $tail = ReadBytes $stream ([int][Math]::Min($length, $limit + 1))
                                    $files.Add(@{ Path = $path; SiteId = $item.Site; Head = $head; Tail = $tail; Truncated = $start -gt 0 })
                                } finally { $stream.Dispose() }
                            } catch [IO.FileNotFoundException] {
                            } catch { $notices.Add("$($item.File.Name): $($_.Exception.Message)") }
                        }
                    } catch { $notices.Add("IIS: $($_.Exception.Message)") }

                    foreach ($source in $request.Input.EventSources) {
                        $channel = [string]$source.Channel
                        try {
                            $clauses = ($source.Providers | ForEach-Object { "Provider[@Name='$_']" }) -join ' or '
                            $query = [Diagnostics.Eventing.Reader.EventLogQuery]::new($channel, 'LogName',
                                "*[System[($clauses) and TimeCreated[timediff(@SystemTime) <= 604800000]]]")
                            $query.ReverseDirection = $true
                            $reader = [Diagnostics.Eventing.Reader.EventLogReader]::new($query)
                            try {
                                for ($i = 0; $i -lt 400; $i++) {
                                    $entry = $reader.ReadEvent()
                                    if ($null -eq $entry) { break }
                                    try {
                                        if ($null -eq $entry.TimeCreated -or ($scope.ProblemsOnly -and $entry.Level -notin 1, 2, 3)) { continue }
                                        $description = $null
                                        try { $description = $entry.FormatDescription() } catch [Diagnostics.Eventing.Reader.EventLogException] {}
                                        $xml = $entry.ToXml()
                                        if ($xml.Length -gt 16384) { continue }
                                        if ($description.Length -gt 4096) { $description = $description.Substring(0, 4096) }
                                        $events.Add(@{ When = $entry.TimeCreated.ToUniversalTime().ToString('o'); Provider = $entry.ProviderName;
                                            Id = $entry.Id; Level = $entry.Level; Description = $description; Xml = $xml })
                                    } finally { $entry.Dispose() }
                                }
                            } finally { $reader.Dispose() }
                        } catch { $notices.Add("$($channel): $($_.Exception.Message)") }
                    }

                    ConvertTo-Json -InputObject @{ Sites = $sites; Files = $files.ToArray(); Events = $events.ToArray();
                        Notices = $notices.ToArray() } -Depth 10 -Compress
                }
                [Console]::WriteLine([string]$result)
        """ + "\n" + SessionFooter;
}
