using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;

namespace IISRivet;

internal enum RemoteResource { Site, Pool }
internal enum RemoteAction { Start, Stop, Recycle }
internal sealed record RemoteIisChange(RemoteResource Resource, string Name, RemoteAction Action, bool SkipInactive = false, long? SiteId = null);
internal sealed record RemoteIisItem(string Name, string State, string? Bindings = null, long? Id = null);
internal sealed record RemoteIisInventory(bool Iis, RemoteIisItem[] Sites, RemoteIisItem[] Pools, string? Recycle = null, string? OperationError = null);

internal static partial class RemoteIis
{
    internal static bool IsIp(string host) => IPAddress.TryParse(host.Trim().Trim('[', ']'), out _);

    internal static Uri Endpoint(string host, bool https)
    {
        host = host.Trim();
        var type = Uri.CheckHostName(host);
        if (type is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            throw new InvalidOperationException(Lang.T("Indique um nome de servidor ou endereço IP."));
        if (type == UriHostNameType.Dns && !https && !host.TrimEnd('.').Contains('.'))
            throw new InvalidOperationException(Lang.T("Indique o nome DNS completo do servidor para usar Kerberos."));
        https |= type is UriHostNameType.IPv4 or UriHostNameType.IPv6;
        return new UriBuilder(https ? "https" : "http", host, https ? 5986 : 5985, "wsman").Uri;
    }

    internal static Task<RemoteIisInventory> Read(Uri endpoint, string account, SecureString password,
        CancellationToken cancellation, RemoteIisChange? change = null) => Execute<RemoteIisInventory>(endpoint, account,
        password, cancellation, ProbeScript, change is null ? "null" : JsonSerializer.Serialize(new
        { Resource = change.Resource.ToString(), change.Name, Action = change.Action.ToString(), change.SkipInactive, change.SiteId }));

    internal static Task<T> Execute<T>(Uri endpoint, string account, SecureString password, CancellationToken cancellation,
        string script, string request)
    {
        if (string.IsNullOrWhiteSpace(account) || account.Any(char.IsControl) || password.Length == 0)
            throw new InvalidOperationException(Lang.T("Indique o utilizador e a palavra-passe."));
        return RunScript<T>(script, [endpoint.AbsoluteUri, account.Trim(), request, password.Length.ToString(CultureInfo.InvariantCulture)],
            password, cancellation);
    }

    internal static Task<T> ExecuteOnServer<T>(string code, string request, RemoteIisProfile? profile,
        RemoteIisProfileStore? store, CancellationToken cancellation)
    {
        if (profile is null) return RunScript<T>(LocalScriptHeader + "\n" + code + "\n" + LocalScriptFooter, [request], null, cancellation);
        return ExecuteRemote();

        async Task<T> ExecuteRemote()
        {
            using var password = profile.OpenPassword(store);
            return await Execute<T>(profile.Endpoint, profile.Account, password, cancellation,
                SessionHeader + "\n" + code + "\n" + RemoteJsonFooter + "\n" + SessionFooter, request);
        }
    }

    private static async Task<T> RunScript<T>(string script, string[] arguments, SecureString? password, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0");
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(Path.Combine(shell, "powershell.exe"))
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = shell,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8
        };
        start.Environment["PSModulePath"] = Path.Combine(shell, "Modules");
        const string bootstrap = """
            [Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
            $source = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::ReadLine()))
            & ([ScriptBlock]::Create($source))
            """;
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
                     Convert.ToBase64String(Encoding.Unicode.GetBytes(bootstrap)) })
            start.ArgumentList.Add(argument);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException(Lang.T("Não foi possível iniciar o Windows PowerShell."));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(token);
            var errors = process.StandardError.ReadToEndAsync(token);
            using (var input = process.StandardInput)
            {
                var encodedScript = Convert.ToBase64String(utf8.GetBytes(script));
                await input.WriteLineAsync(encodedScript.AsMemory(), token);
                foreach (var argument in arguments) await input.WriteLineAsync(argument.AsMemory(), token);
                if (password is not null) await WritePassword(input, password, token);
            }
            await Task.WhenAll(output, errors, process.WaitForExitAsync(token));
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(errors.Result)
                    ? Lang.T("A ligação ao IIS remoto falhou.") : errors.Result.Trim());
            return JsonSerializer.Deserialize<T>(output.Result)
                ?? throw new InvalidOperationException(Lang.T("O IIS remoto devolveu uma resposta inválida."));
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException(Lang.T("O servidor não respondeu a tempo."));
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        }
    }

    private static async Task WritePassword(TextWriter input, SecureString password, CancellationToken cancellation)
    {
        var buffer = new char[password.Length];
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(password);
        try { Marshal.Copy(pointer, buffer, 0, buffer.Length); }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(pointer); }
        try
        {
            await input.WriteAsync(buffer.AsMemory(), cancellation);
            await input.FlushAsync(cancellation);
        }
        finally { Array.Clear(buffer); }
    }

    private const string LocalScriptHeader = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
        try {
            $operation = [Console]::ReadLine()
        """;

    private const string LocalScriptFooter = """
        } catch {
            [Console]::Error.WriteLine($_.Exception.Message)
            exit 1
        }
        """;

    private const string RemoteJsonFooter = """
                }
                [Console]::WriteLine([string]$result)
        """;

    private const string SessionHeader = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
        try {
            $endpoint = [uri][Console]::ReadLine()
            $username = [Console]::ReadLine()
            $operation = [Console]::ReadLine()
            $length = [int][Console]::ReadLine()
            $chars = [char[]]::new($length)
            $secret = [System.Security.SecureString]::new()
            try {
                if ([Console]::In.ReadBlock($chars, 0, $length) -ne $length) { throw 'Incomplete credentials.' }
                foreach ($c in $chars) { $secret.AppendChar($c) }
                $secret.MakeReadOnly()
            } finally { [Array]::Clear($chars, 0, $length) }
            try {
                $credential = [System.Management.Automation.PSCredential]::new($username, $secret)
                $auth = if ($endpoint.Scheme -eq 'https') { 'Negotiate' } else { 'Kerberos' }
                $options = New-PSSessionOption -OpenTimeout 6000 -OperationTimeout 12000 -NoMachineProfile
                $result = Invoke-Command -ConnectionUri $endpoint -Authentication $auth -Credential $credential `
                    -SessionOption $options -WarningAction SilentlyContinue -ArgumentList $operation -ScriptBlock {
                    param([string]$operation)
                    $ErrorActionPreference = 'Stop'
        """;

    private const string SessionFooter = """
            } finally { $secret.Dispose() }
        } catch {
            [Console]::Error.WriteLine($_.Exception.Message)
            exit 1
        }
        """;

    internal const string ProbeScript = SessionHeader + "\n" + """
                    $appcmd = Join-Path $env:SystemRoot 'System32\inetsrv\appcmd.exe'
                    if (!(Test-Path -LiteralPath $appcmd -PathType Leaf)) {
                        return [pscustomobject]@{ Iis = $false; Sites = @(); Pools = @() }
                    }
                    $recycle = $null
                    $operationError = $null
                    if ($operation -ne 'null') {
                        $change = ConvertFrom-Json -InputObject $operation
                        if ($change.Resource -notin 'Site', 'Pool' -or $change.Action -notin 'Start', 'Stop', 'Recycle' -or
                            ($change.Action -eq 'Recycle' -and $change.Resource -ne 'Pool') -or
                            ([string]::IsNullOrWhiteSpace($change.Name) -and ($change.Resource -ne 'Site' -or $null -eq $change.SiteId))) {
                            throw 'Unsupported remote IIS operation.'
                        }
                        try {
                            Add-Type -Path (Join-Path $env:SystemRoot 'System32\inetsrv\Microsoft.Web.Administration.dll')
                            function Find-RivetResource($manager, $change) {
                                $name = [string]$change.Name
                                if ($change.Resource -eq 'Site') {
                                    if ($null -ne $change.SiteId) {
                                        return $manager.get_Sites() | Where-Object { $_.Id -eq $change.SiteId } | Select-Object -First 1
                                    }
                                    return $manager.get_Sites()[$name]
                                }
                                return $manager.get_ApplicationPools()[$name]
                            }
                            $manager = [Microsoft.Web.Administration.ServerManager]::new()
                            $oldWorkers = @()
                            $desired = if ($change.Action -eq 'Stop') { 'Stopped' } else { 'Started' }
                            try {
                                $target = Find-RivetResource $manager $change
                                $state = if ($null -ne $target) { [string]$target.State } else { '' }
                                if ($change.Action -eq 'Recycle' -and $change.SkipInactive -and
                                    ($null -eq $target -or $state -in 'Stopped', 'Stopping')) {
                                    $recycle = 'skipped'
                                } else {
                                    if ($null -eq $target) { throw 'This IIS resource no longer exists on the remote server.' }
                                    if ($state -notin 'Started', 'Stopped') { throw 'The resource state is changing. Refresh and try again.' }
                                    if ($change.Action -eq 'Recycle') {
                                        if ($state -ne 'Started') { throw 'The application pool is stopped.' }
                                        $oldWorkers = @($target.WorkerProcesses | Where-Object ProcessId -gt 0 | ForEach-Object ProcessId)
                                        $null = $target.Recycle()
                                    } elseif ($state -ne $desired) {
                                        if ($change.Action -eq 'Start') { $null = $target.Start() }
                                        else { $null = $target.Stop() }
                                    }
                                }
                            } finally { $manager.Dispose() }
                            if ($recycle -ne 'skipped') {
                                $deadline = [Diagnostics.Stopwatch]::StartNew()
                                do {
                                    $manager = [Microsoft.Web.Administration.ServerManager]::new()
                                    try {
                                        $target = Find-RivetResource $manager $change
                                        $confirmed = $null -ne $target -and [string]$target.State -eq $desired
                                        if ($confirmed -and $change.Action -eq 'Recycle') {
                                            $confirmed = $oldWorkers.Count -eq 0 -or @($target.WorkerProcesses | Where-Object {
                                                $_.State -eq 'Running' -and $_.ProcessId -gt 0 -and $_.ProcessId -notin $oldWorkers }).Count -gt 0
                                            if ($confirmed) { $recycle = if ($oldWorkers.Count -eq 0) { 'idle' } else { 'replaced' } }
                                        }
                                    } finally { $manager.Dispose() }
                                    if (!$confirmed) { Start-Sleep -Milliseconds 180 }
                                } until ($confirmed -or $deadline.Elapsed.TotalSeconds -ge 10)
                                if (!$confirmed) { throw 'IIS did not confirm the requested operation. Refresh to check the current state.' }
                            }
                        } catch { $operationError = $_.Exception.Message }
                    }
                    $siteLines = & $appcmd list site /xml
                    if ($LASTEXITCODE -ne 0) { throw 'IIS could not read sites with this account.' }
                    $poolLines = & $appcmd list apppool /xml
                    if ($LASTEXITCODE -ne 0) { throw 'IIS could not read application pools with this account.' }
                    $sites = @(([xml]($siteLines -join "`n")).appcmd.SITE | Where-Object { $_ } | ForEach-Object {
                        [pscustomobject]@{ Name = [string]$_.'SITE.NAME'; State = [string]$_.state; Bindings = [string]$_.bindings; Id = [long]$_.'SITE.ID' }
                    })
                    $pools = @(([xml]($poolLines -join "`n")).appcmd.APPPOOL | Where-Object { $_ } | ForEach-Object {
                        [pscustomobject]@{ Name = [string]$_.'APPPOOL.NAME'; State = [string]$_.state }
                    })
                    [pscustomobject]@{ Iis = $true; Sites = $sites; Pools = $pools; Recycle = $recycle; OperationError = $operationError }
                }
                [Console]::WriteLine((@{Iis = $result.Iis; Sites = @($result.Sites | Where-Object { $_ } | Select-Object Name, State, Bindings, Id);
                    Pools = @($result.Pools | Where-Object { $_ } | Select-Object Name, State); Recycle = $result.Recycle; OperationError = $result.OperationError} | ConvertTo-Json -Depth 4 -Compress))
        """ + "\n" + SessionFooter;
}
