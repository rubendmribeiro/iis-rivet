namespace IISRivet;

internal static partial class RemoteIis
{
    internal const string ConfigurationScript = SessionHeader + "\n" + """
                    Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
                    $request = ConvertFrom-Json -InputObject $operation
                    $manager = [Microsoft.Web.Administration.ServerManager]::new()
                    function Site {
                        if ($null -ne $request.Id) {
                            $item = $manager.get_Sites() | Where-Object { $_.Id -eq $request.Id } | Select-Object -First 1
                        } else { $item = $manager.get_Sites()[[string]$request.Name] }
                        if ($null -eq $item) { throw 'The site no longer exists.' }
                        return $item
                    }
                    function Pool([string]$name) {
                        $item = $manager.get_ApplicationPools()[$name]
                        if ($null -eq $item) { throw 'The application pool no longer exists.' }
                        return $item
                    }
                    function State($item) {
                        try {
                            switch ([string]$item.State) {
                                'Started' { return 0 }
                                'Stopped' { return 1 }
                                'Starting' { return 2 }
                                'Stopping' { return 3 }
                                default { return 4 }
                            }
                        } catch { return 4 }
                    }
                    function Binding($item) {
                        $info = [string]$item.BindingInformation
                        $parts = [regex]::Match($info, '^(.*):(\d+):([^:]*)$')
                        $flags = if ($item.Protocol -eq 'https') { [int]$item.SslFlags } else { 0 }
                        $cert = $null
                        $readable = $true
                        try {
                            if ($item.Protocol -eq 'https' -and ($flags -band 2) -eq 0 -and $item.CertificateHash.Length -gt 0) {
                                $store = if ($item.CertificateStoreName) { $item.CertificateStoreName } else { 'My' }
                                $cert = @{ Store = $store; Hash = [Convert]::ToBase64String($item.CertificateHash); Label = 'Current certificate' }
                            }
                        } catch { $readable = $false }
                        return @{ Protocol = [string]$item.Protocol; Address = $parts.Groups[1].Value; Port = [int]$parts.Groups[2].Value;
                            Host = $parts.Groups[3].Value; SslFlags = $flags; Certificate = $cert; OriginalInformation = $info;
                            CertificateReadable = $readable }
                    }
                    function Store([string]$name) {
                        if ($name -notin 'My', 'WebHosting') { throw 'Unsupported certificate store.' }
                        $store = [System.Security.Cryptography.X509Certificates.X509Store]::new($name, 'LocalMachine')
                        try { $store.Open('ReadOnly, OpenExistingOnly'); return $store }
                        catch { $store.Dispose(); throw }
                    }
                    function DescribePool($pool) {
                        $associated = @($manager.get_Sites() | Where-Object {
                            @($_.Applications | Where-Object { $_.ApplicationPoolName -eq $pool.Name }).Count -gt 0
                        } | ForEach-Object Name | Sort-Object)
                        return @{ Name = $pool.Name; Runtime = [string]$pool.ManagedRuntimeVersion; State = (State $pool);
                            AssociatedSites = $associated }
                    }
                    function ReadVariableCopyTarget {
                        $site = Site
                        if (![string]::Equals([string]$site.Name, [string]$request.Name, [StringComparison]::OrdinalIgnoreCase)) {
                            throw 'O destino mudou. Volte a selecionar o site.'
                        }
                        $poolName = [string]$site.Applications['/'].ApplicationPoolName
                        if (!$poolName) { throw 'Sem application pool associado.' }
                        $pool = DescribePool (Pool $poolName)
                        return @{ Id = $site.Id; Site = $site.Name; Pool = $pool.Name; PoolSites = $pool.AssociatedSites.Count }
                    }
                    function StoreVariable($variables, $entry, [string]$name, [string]$value) {
                        if ($null -ne $entry -and $entry.IsLocallyStored -and
                            [string]::Equals([string]$entry['name'], $name, [StringComparison]::Ordinal)) {
                            $entry['value'] = $value
                        } else {
                            if ($null -ne $entry) { $null = $variables.Remove($entry) }
                            $entry = $variables.CreateElement('add')
                            $entry['name'] = $name
                            $entry['value'] = $value
                            $null = $variables.Add($entry)
                        }
                    }
                    try {
                        switch ($request.Operation) {
                            'DescribeSite' {
                                $site = Site
                                $app = $site.Applications['/']
                                $root = if ($null -ne $app) { $app.VirtualDirectories['/'] } else { $null }
                                $data = @{ Site = @{ Id = $site.Id; Name = $site.Name; Pool = [string]$app.ApplicationPoolName;
                                    Directory = [string]$root.PhysicalPath; AutoStart = $site.ServerAutoStart; State = (State $site);
                                    Bindings = @($site.Bindings | ForEach-Object { Binding $_ }) };
                                    Pools = @($manager.get_ApplicationPools() | ForEach-Object { DescribePool $_ }) }
                            }
                            'DescribePool' {
                                $data = @{ Site = $null; Pools = @((DescribePool (Pool $request.Name))) }
                            }
                            'SaveSite' {
                                if ($null -eq $request.Id) { throw 'Remote sites cannot be created.' }
                                $site = Site
                                $inputData = $request.Input
                                $app = $site.Applications['/']
                                if ($null -eq $app -or $null -eq $app.VirtualDirectories['/']) { throw 'The root application or directory is missing.' }
                                $root = $app.VirtualDirectories['/']
                                $path = [Environment]::ExpandEnvironmentVariables([string]$inputData.Directory)
                                if ($path -notmatch '^(?:[a-zA-Z]:[\\/]|\\\\[^\\]+\\[^\\]+)') { throw 'Enter a full physical path on the remote server.' }
                                if ($manager.get_Sites() | Where-Object { $_.Id -ne $site.Id -and $_.Name -eq $inputData.Name }) { throw 'A site with that name already exists.' }
                                if ($app.ApplicationPoolName -ne $inputData.Pool) { $null = Pool $inputData.Pool }
                                if ($site.Name -cne $inputData.Name) { $site.Name = $inputData.Name }
                                if ($root.PhysicalPath -cne $inputData.Directory) { $root.PhysicalPath = $inputData.Directory }
                                if ($app.ApplicationPoolName -ne $inputData.Pool) { $app.ApplicationPoolName = $inputData.Pool }
                                if ($site.ServerAutoStart -ne [bool]$inputData.AutoStart) { $site.ServerAutoStart = [bool]$inputData.AutoStart }
                                $manager.CommitChanges()
                                $data = $true
                            }
                            'Variables' {
                                $data = @((Pool $request.Name).GetCollection('environmentVariables') | ForEach-Object {
                                    @{ Name = [string]$_['name']; Value = [string]$_['value'] }
                                } | Sort-Object { $_.Name })
                            }
                            'SaveVariable' {
                                try {
                                    $variables = (Pool $request.Name).GetCollection('environmentVariables')
                                    $before = $request.Previous
                                    $after = $request.Input
                                    $entry = $null
                                    if ($null -ne $before) {
                                        $entry = $variables | Where-Object { $_['name'] -eq $before.Name } | Select-Object -First 1
                                        if ($null -eq $entry -or $entry['value'] -cne $before.Value) { throw 'The variable changed. Reopen the editor.' }
                                    }
                                    if ($null -eq $after) {
                                        if ($null -ne $entry) { $null = $variables.Remove($entry) }
                                    } else {
                                        if (($null -eq $before -or $before.Name -ne $after.Name) -and
                                            ($variables | Where-Object { $_['name'] -eq $after.Name })) { throw 'That variable already exists.' }
                                        StoreVariable $variables $entry ([string]$after.Name) ([string]$after.Value)
                                    }
                                    $manager.CommitChanges()
                                    $data = $true
                                } catch {
                                    if ($_.Exception.Message -in 'The application pool no longer exists.',
                                        'The variable changed. Reopen the editor.', 'That variable already exists.') { throw }
                                    throw 'IIS could not save the remote variable.'
                                }
                            }
                            'VariableCopyTarget' { $data = ReadVariableCopyTarget }
                            'CopyVariables' {
                                $target = ReadVariableCopyTarget
                                $copy = $request.Input
                                if ($null -eq $request.Id -or $target.Pool -cne $copy.Pool -or $target.PoolSites -ne $copy.PoolSites) {
                                    throw 'O destino mudou. Volte a selecionar o site.'
                                }
                                $data = @{ Added = 0; Replaced = 0; Kept = 0 }
                                try {
                                    $variables = (Pool $target.Pool).GetCollection('environmentVariables')
                                    $existing = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::OrdinalIgnoreCase)
                                    foreach ($entry in $variables) { $existing.Add([string]$entry['name'], $entry) }
                                    foreach ($item in $copy.Source) {
                                        $entry = $null
                                        if (!$existing.TryGetValue([string]$item.Name, [ref]$entry)) {
                                            StoreVariable $variables $null ([string]$item.Name) ([string]$item.Value)
                                            $data.Added++
                                        } elseif ($copy.Overwrite -and
                                            ![string]::Equals([string]$entry['value'], [string]$item.Value, [StringComparison]::Ordinal)) {
                                            StoreVariable $variables $entry ([string]$entry['name']) ([string]$item.Value)
                                            $data.Replaced++
                                        } else { $data.Kept++ }
                                    }
                                    if ($data.Added + $data.Replaced -gt 0) { $manager.CommitChanges() }
                                } catch { throw 'Não foi possível guardar as variáveis no pool de destino.' }
                            }
                            'Recycling' {
                                $periodic = (Pool $request.Name).Recycling.PeriodicRestart
                                $data = @{ Interval = $periodic.Time.ToString('c'); Times = @($periodic.Schedule | ForEach-Object { $_.Time.ToString('c') }) }
                            }
                            'SaveRecycling' {
                                $periodic = (Pool $request.Name).Recycling.PeriodicRestart
                                $interval = [TimeSpan]::ParseExact($request.Input.Interval, 'c', [Globalization.CultureInfo]::InvariantCulture)
                                $times = @($request.Input.Times | ForEach-Object { [TimeSpan]::ParseExact($_, 'c', [Globalization.CultureInfo]::InvariantCulture) } | Sort-Object -Unique)
                                if ($periodic.Time -ne $interval) { $periodic.Time = $interval }
                                $schedule = @($periodic.Schedule | ForEach-Object Time | Sort-Object)
                                if (($schedule -join ',') -ne ($times -join ',')) {
                                    $null = $periodic.Schedule.Clear()
                                    foreach ($time in $times) { $null = $periodic.Schedule.Add($time) }
                                }
                                $manager.CommitChanges()
                                $data = $true
                            }
                            'Certificates' {
                                $data = @(foreach ($name in @('My', 'WebHosting')) {
                                    try { $store = Store $name } catch { if ($name -eq 'WebHosting') { continue } else { throw } }
                                    try {
                                        foreach ($cert in $store.Certificates) {
                                            try {
                                                if (!$cert.HasPrivateKey) { continue }
                                                $label = '{0} · {1:yyyy-MM-dd} · {2}' -f $cert.GetNameInfo('SimpleName', $false), $cert.NotAfter,
                                                    $cert.Thumbprint.Substring($cert.Thumbprint.Length - 8)
                                                @{ Store = $name; Hash = [Convert]::ToBase64String($cert.GetCertHash()); Label = $label }
                                            } finally { $cert.Dispose() }
                                        }
                                    } finally { $store.Dispose() }
                                })
                            }
                            'CertificatesForBindings' {
                                $data = @(foreach ($group in $request.Input) {
                                    $name = [string]$group.Store
                                    try { $store = Store $name }
                                    catch {
                                        @{ Store = $name; Available = $false; Certificates = @() }
                                        continue
                                    }
                                    try {
                                        $certificates = @(foreach ($cert in $store.Certificates) {
                                            try {
                                                if ($cert.HasPrivateKey -and $cert.Thumbprint -in $group.Hashes) {
                                                    @{ Hash = $cert.Thumbprint; PublicCertificate = [Convert]::ToBase64String($cert.RawData) }
                                                }
                                            } finally { $cert.Dispose() }
                                        })
                                        @{ Store = $name; Available = $true; Certificates = $certificates }
                                    } finally { $store.Dispose() }
                                })
                            }
                            'SaveBinding' {
                                $site = Site
                                $previous = $request.Previous
                                $inputData = $request.Input
                                $binding = $null
                                if ($null -ne $previous) {
                                    $binding = $site.Bindings | Where-Object {
                                        $_.Protocol -eq $previous.Protocol -and $_.BindingInformation -eq $previous.Information
                                    } | Select-Object -First 1
                                    if ($null -eq $binding) { throw 'The binding changed. Refresh before editing.' }
                                    if ($binding.Protocol -notin 'http', 'https' -or
                                        ($binding.Protocol -eq 'https' -and [int]$binding.SslFlags -notin 0, 1)) { throw 'This binding uses advanced settings.' }
                                }
                                if ($null -eq $inputData) {
                                    if ($null -eq $binding -or $site.Bindings.Count -lt 2) { throw 'A site must retain at least one binding.' }
                                    $null = $site.Bindings.Remove($binding)
                                } else {
                                    if ($inputData.Protocol -notin 'http', 'https' -or [int]$inputData.SslFlags -notin 0, 1) { throw 'Invalid binding.' }
                                    $certificate = $inputData.Certificate
                                    foreach ($otherSite in $manager.get_Sites()) {
                                        foreach ($other in $otherSite.Bindings) {
                                            if ($otherSite.Id -eq $site.Id -and $null -ne $previous -and
                                                $other.Protocol -eq $previous.Protocol -and $other.BindingInformation -eq $previous.Information) { continue }
                                            if ($other.Protocol -eq $inputData.Protocol -and $other.BindingInformation -eq $inputData.Information) {
                                                throw 'This binding already belongs to a site.'
                                            }
                                            if ($null -ne $certificate -and $other.Protocol -eq 'https') {
                                                $endpoint = Binding $other
                                                $same = $endpoint.Port -eq $inputData.Port -and
                                                    (($inputData.SslFlags -eq 1 -and ($endpoint.SslFlags -band 1) -ne 0 -and $endpoint.Host -eq $inputData.Host) -or
                                                    ($inputData.SslFlags -eq 0 -and ($endpoint.SslFlags -band 1) -eq 0 -and $endpoint.Address -eq $inputData.Address))
                                                if ($same -and ($endpoint.Certificate.Hash -cne $certificate.Hash -or $endpoint.Certificate.Store -ne $certificate.Store)) {
                                                    throw 'The TLS endpoint already uses another certificate.'
                                                }
                                            }
                                        }
                                    }
                                    if ($inputData.Protocol -eq 'https') {
                                        if ($null -eq $certificate -or ($inputData.SslFlags -eq 1 -and !$inputData.Host)) { throw 'Select a certificate and a hostname for SNI.' }
                                        $hash = [Convert]::FromBase64String($certificate.Hash)
                                        $store = Store $certificate.Store
                                        try {
                                            $found = $false
                                            foreach ($cert in $store.Certificates) {
                                                try { if ($cert.HasPrivateKey -and [Convert]::ToBase64String($cert.GetCertHash()) -ceq $certificate.Hash) { $found = $true } }
                                                finally { $cert.Dispose() }
                                            }
                                            if (!$found) { throw 'The certificate or its private key is unavailable on the remote server.' }
                                        } finally { $store.Dispose() }
                                    }
                                    if ($null -ne $binding -and $binding.Protocol -eq $inputData.Protocol) {
                                        $binding.BindingInformation = $inputData.Information
                                        if ($null -ne $certificate) {
                                            $binding.SslFlags = [Microsoft.Web.Administration.SslFlags][int]$inputData.SslFlags
                                            $binding.CertificateStoreName = $certificate.Store
                                            $binding.CertificateHash = $hash
                                        }
                                    } else {
                                        if ($null -ne $binding) { $null = $site.Bindings.Remove($binding) }
                                        if ($null -ne $certificate) {
                                            $null = $site.Bindings.Add($inputData.Information, $hash, $certificate.Store, [Microsoft.Web.Administration.SslFlags][int]$inputData.SslFlags)
                                        } else { $null = $site.Bindings.Add($inputData.Information, $inputData.Protocol) }
                                    }
                                }
                                $manager.CommitChanges()
                                $data = $true
                            }
                            default { throw 'Unsupported remote IIS configuration operation.' }
                        }
                        ConvertTo-Json -InputObject $data -Depth 10 -Compress
                    } finally { $manager.Dispose() }
                }
                [Console]::WriteLine([string]$result)
        """ + "\n" + SessionFooter;
}
