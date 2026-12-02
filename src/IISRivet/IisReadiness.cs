using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace IISRivet;

internal sealed record IisReadiness(bool HasWebService, bool HasManagementTools, bool IsServer)
{
    public bool Ready => HasWebService && HasManagementTools;
    public string FeatureManager => Path.Combine(Environment.SystemDirectory, IsServer ? "ServerManager.exe" : "OptionalFeatures.exe");

    public string InstallCommand => IsServer
        ? HasWebService
            ? "Install-WindowsFeature -Name Web-Scripting-Tools"
            : "Install-WindowsFeature -Name Web-Server,Web-Scripting-Tools -IncludeManagementTools"
        : HasWebService
            ? "Enable-WindowsOptionalFeature -Online -FeatureName IIS-ManagementScriptingTools -All"
            : "Enable-WindowsOptionalFeature -Online -FeatureName IIS-WebServer,IIS-ManagementScriptingTools -All";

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
}
