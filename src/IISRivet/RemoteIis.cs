using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;

namespace IISRivet;

internal sealed record RemoteIisItem(string Name, string State);
internal sealed record RemoteIisInventory(bool Iis, RemoteIisItem[] Sites, RemoteIisItem[] Pools);

internal static class RemoteIis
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

    internal static async Task<RemoteIisInventory> Read(Uri endpoint, string account, SecureString password, CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(account) || account.Any(char.IsControl) || password.Length == 0)
            throw new InvalidOperationException(Lang.T("Indique o utilizador e a palavra-passe."));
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
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
                     Convert.ToBase64String(Encoding.Unicode.GetBytes(ProbeScript)) })
            start.ArgumentList.Add(argument);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException(Lang.T("Não foi possível iniciar o Windows PowerShell."));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(token);
            var errors = process.StandardError.ReadToEndAsync(token);
            using (var input = process.StandardInput)
            {
                await input.WriteLineAsync(endpoint.AbsoluteUri.AsMemory(), token);
                await input.WriteLineAsync(account.Trim().AsMemory(), token);
                await input.WriteLineAsync(password.Length.ToString(CultureInfo.InvariantCulture).AsMemory(), token);
                await WritePassword(input, password, token);
            }
            await Task.WhenAll(output, errors, process.WaitForExitAsync(token));
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(errors.Result)
                    ? Lang.T("A ligação ao IIS remoto falhou.") : errors.Result.Trim());
            return JsonSerializer.Deserialize<RemoteIisInventory>(output.Result)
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

    internal const string ProbeScript = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
        try {
            $endpoint = [uri][Console]::ReadLine()
            $username = [Console]::ReadLine()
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
                    -SessionOption $options -WarningAction SilentlyContinue -ScriptBlock {
                    $ErrorActionPreference = 'Stop'
                    $appcmd = Join-Path $env:SystemRoot 'System32\inetsrv\appcmd.exe'
                    if (!(Test-Path -LiteralPath $appcmd -PathType Leaf)) {
                        return [pscustomobject]@{ Iis = $false; Sites = @(); Pools = @() }
                    }
                    $siteLines = & $appcmd list site /xml
                    if ($LASTEXITCODE -ne 0) { throw 'IIS could not read sites with this account.' }
                    $poolLines = & $appcmd list apppool /xml
                    if ($LASTEXITCODE -ne 0) { throw 'IIS could not read application pools with this account.' }
                    $sites = @(([xml]($siteLines -join "`n")).appcmd.SITE | Where-Object { $_ } | ForEach-Object {
                        [pscustomobject]@{ Name = [string]$_.'SITE.NAME'; State = [string]$_.state }
                    })
                    $pools = @(([xml]($poolLines -join "`n")).appcmd.APPPOOL | Where-Object { $_ } | ForEach-Object {
                        [pscustomobject]@{ Name = [string]$_.'APPPOOL.NAME'; State = [string]$_.state }
                    })
                    [pscustomobject]@{ Iis = $true; Sites = $sites; Pools = $pools }
                }
                [Console]::WriteLine((@{Iis = $result.Iis; Sites = @($result.Sites | Select-Object Name, State);
                    Pools = @($result.Pools | Select-Object Name, State)} | ConvertTo-Json -Depth 4 -Compress))
            } finally { $secret.Dispose() }
        } catch {
            [Console]::Error.WriteLine($_.Exception.Message)
            exit 1
        }
        """;
}
