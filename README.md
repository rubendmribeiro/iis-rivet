# IIS Rivet

A Windows desktop app for managing a local IIS server.

[Download for Windows x64](https://github.com/rubendmribeiro/iis-rivet/releases/latest)

- Manage sites, HTTP and HTTPS bindings, and application pools.
- Edit pool environment variables and recycle pools manually or on a schedule.
- Schedule GET and POST requests per site through Windows Task Scheduler.

Requires administrator access and the [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The app checks for IIS and guides you to Windows setup when components are missing.

## Build

With the .NET 10 SDK on Windows:

```powershell
dotnet build src/IISRivet/IISRivet.csproj -c Release
```

[MIT license](LICENSE).
