# IIS Rivet

A Windows desktop app for managing local and remote IIS servers.

[Website](https://rubendmribeiro.github.io/iis-rivet/) · [Download for Windows x64](https://github.com/rubendmribeiro/iis-rivet/releases/latest/download/IISRivet.exe)

- Manage sites, HTTP and HTTPS bindings, and application pools.
- Edit and copy environment variables between sites. Recycle pools manually or on a schedule.
- Schedule GET and POST requests per site through Windows Task Scheduler. A request can send a token from a machine environment variable in an HTTP header; the app can generate that token and copy it to a variable of the site's application pool. HTTPS requests to the server itself (`localhost`, `127.0.0.1`, `::1`) accept the IIS certificate, since it usually names the public site; other URLs keep full certificate validation. Redirects are not followed.
- Inspect recent W3C request logs and IIS events by site or application pool.
- Manage existing remote sites and pools over WinRM, including bindings, variables, recycling, HTTP jobs, and logs.

Requires administrator access and the [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The app can install missing IIS components from its setup screen.

## Automatic deploy

Under **GitHub** in Settings, connect a repository with a fine-grained personal access token. Choose the individual or organization that owns the repository and grant repository read access to **Actions** and **Contents**. Organization policies may require approval.

In the site's **Automatic deploy** tab, choose the repository and branch, then enter the workflow filename and artifact name. A workflow triggered by a push to that branch should build and test the project, then upload the published files. The [example workflow](docs/iis-deploy-example.yml) uses `dotnet publish`. Other stacks can upload their ready-to-serve output under the same artifact contract. Keep application data and writable directories separate from the deployed files.

IIS Rivet registers a Windows task on the target IIS server. The task runs as Local System and pulls artifacts over HTTPS. It keeps the configuration and the Windows-encrypted token on that server. Use a protected branch and a trusted build workflow. Revoking the token in GitHub also stops access for tasks already configured with that token.

The task prepares each release in a separate directory and switches the site's physical path after verifying the artifact. Configure a health check URL for automatic rollback when it does not return HTTP success. **Roll back deployment** restores the previous physical path and does not revert database changes. Use an existing site with a local physical path and the appropriate IIS runtime or modules.

## Build

With the .NET 10 SDK on Windows:

```powershell
dotnet build src/IISRivet/IISRivet.csproj -c Release
```

[MIT license](LICENSE).
