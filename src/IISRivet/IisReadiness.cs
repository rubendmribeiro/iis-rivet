using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace IISRivet;

internal enum IisInstallOutcome { Complete, RestartRequired }

internal sealed record IisReadiness(bool HasWebService, bool HasManagementTools, bool IsServer)
{
    public bool Ready => HasWebService && HasManagementTools;
    public string FeatureManager => Path.Combine(Environment.SystemDirectory, IsServer ? "ServerManager.exe" : "OptionalFeatures.exe");

    public string InstallCommand => IsServer
        ? HasWebService
            ? "Install-WindowsFeature -Name Web-Scripting-Tools"
            : "Install-WindowsFeature -Name Web-Server,Web-Scripting-Tools -IncludeManagementTools"
        : HasWebService
            ? "Enable-WindowsOptionalFeature -Online -FeatureName IIS-ManagementScriptingTools -All -NoRestart"
            : "Enable-WindowsOptionalFeature -Online -FeatureName IIS-WebServer,IIS-ManagementScriptingTools -All -NoRestart";

    internal static IisReadiness Detect()
    {
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        using var webService = services?.OpenSubKey("W3SVC");
        using var activation = services?.OpenSubKey("WAS");
        using var product = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ProductOptions");
        var type = product?.GetValue("ProductType") as string;
        return new IisReadiness(webService is not null && activation is not null,
            File.Exists(Path.Combine(Environment.SystemDirectory, @"inetsrv\appcmd.exe")),
            type is "ServerNT" or "LanmanNT");
    }

    internal void OpenFeatureManager()
    {
        if (!File.Exists(FeatureManager))
            throw new InvalidOperationException("Abra o PowerShell como administrador e use o comando abaixo.");
        using var process = Process.Start(new ProcessStartInfo(FeatureManager) { UseShellExecute = true });
    }

    internal async Task<IisInstallOutcome> InstallAsync()
    {
        using var process = Process.Start(CreateInstallProcess())
            ?? throw new InvalidOperationException(Lang.T("Não foi possível iniciar o Windows PowerShell."));
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        await Task.WhenAll(process.WaitForExitAsync(), errors, output);
        return process.ExitCode switch
        {
            0 => IisInstallOutcome.Complete,
            10 => IisInstallOutcome.RestartRequired,
            _ => throw new InvalidOperationException(string.IsNullOrWhiteSpace(errors.Result)
                ? string.Format(Lang.Culture, Lang.T("A instalação do IIS falhou (código {0})."), process.ExitCode)
                : errors.Result.Trim())
        };
    }

    internal ProcessStartInfo CreateInstallProcess()
    {
        var psDirectory = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0");
        var command = (IsServer ? @"ServerManager\" : @"Dism\") + InstallCommand;
        var script = $$"""
            [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
            $ErrorActionPreference = 'Stop'
            try {
                $result = {{command}}
                if ($null -eq $result -or ($result.PSObject.Properties['Success'] -and -not $result.Success)) {
                    throw 'Windows did not confirm the component installation.'
                }
                if ([string]$result.RestartNeeded -in 'True', 'Yes') { exit 10 }
                exit 0
            } catch {
                [Console]::Error.WriteLine($_.Exception.Message)
                exit 1
            }
            """;
        var start = new ProcessStartInfo(Path.Combine(psDirectory, "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = psDirectory,
            RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["PSModulePath"] = Path.Combine(psDirectory, "Modules");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script })
            start.ArgumentList.Add(argument);
        return start;
    }
}
