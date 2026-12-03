# IIS Rivet

A Windows desktop app for managing local and remote IIS servers.

[Website](https://rubendmribeiro.github.io/iis-rivet/) · [Download for Windows x64](https://github.com/rubendmribeiro/iis-rivet/releases/latest/download/IISRivet.exe)

- Manage sites, HTTP and HTTPS bindings, and application pools.
- Edit and copy environment variables between sites. Recycle pools manually or on a schedule.
- Schedule GET and POST requests per site through Windows Task Scheduler.
- Inspect recent W3C request logs and IIS events by site or application pool.
- Manage existing remote sites and pools over WinRM, including bindings, variables, recycling, HTTP jobs, and logs.

Requires administrator access and the [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The app can install missing IIS components from its setup screen.

## Build

With the .NET 10 SDK on Windows:

```powershell
dotnet build src/IISRivet/IISRivet.csproj -c Release
```

[MIT license](LICENSE).
