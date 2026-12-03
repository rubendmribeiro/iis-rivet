using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace IISRivet;

public partial class MainWindow
{
    private readonly CancellationTokenSource remoteLifetime = new();
    private readonly RemoteIisProfileStore? remoteStore;
    private RemoteIisProfile? remoteProfile;
    private Guid? remoteRequest;
    private bool remoteVerified;
    private string? remoteError;
    private DemoService? remoteDemo;

    private void RestoreRemoteIis()
    {
        try { remoteProfile = remoteStore?.Load(); }
        catch (Exception error) { Toast(ErrorText(error), true); }
        if (remoteProfile is not null) _ = RefreshRemoteIis();
    }

    private void ShowRemoteIis()
    {
        using var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        var saved = remoteProfile;
        var form = new FormWindow(this, "IIS remoto", "Gestão de sites e pools existentes", cancel: "Fechar", width: 540, drawer: true);
        form.Closed += (_, _) => lifetime.Cancel();
        var host = form.TextField("Nome DNS ou endereço IP", saved?.Endpoint.Host ?? "");
        var account = form.TextField("Utilizador", saved?.Account ?? "");
        var password = form.Field("Palavra-passe", new PasswordBox());
        var https = form.Check("Usar HTTPS (porta 5986)", saved?.Endpoint.Scheme == "https");
        var preferredHttps = https.IsChecked == true;
        https.Click += (_, _) => preferredHttps = https.IsChecked == true;
        host.TextChanged += (_, _) => UpdateTransport();
        UpdateTransport();
        form.Hint("Para Kerberos, use o nome DNS completo e uma conta DOMÍNIO\\utilizador.");
        form.Hint("O Windows protege a palavra-passe guardada. A ligação é retomada ao abrir a app.");
        var status = Txt(remoteError ?? "", 12, "Danger");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        form.Body.Children.Add(status);
        var forget = form.FooterButton("Esquecer ligação", "DangerButton", () =>
        {
            if (saved is null || !FormWindow.Confirm(form, "Esquecer ligação", Format("Remover a ligação guardada a {0}?", saved.Endpoint.Host))) return;
            try
            {
                if (remoteStore is not null && !remoteStore.Remove(saved.Id))
                    throw new InvalidOperationException(T("A ligação guardada foi alterada noutra instância."));
                remoteProfile = null;
                remoteVerified = false;
                remoteError = null;
                RenderPage();
                form.Complete();
            }
            catch (Exception error) { status.Text = ErrorText(error); }
        }, "trash", leading: true);
        forget.Visibility = saved is null ? Visibility.Collapsed : Visibility.Visible;
        var connect = form.FooterButton("Guardar e ligar", "Primary", async button => await Connect(button));
        connect.IsDefault = true;
        form.ShowDialog();

        void UpdateTransport()
        {
            var ip = RemoteIis.IsIp(host.Text);
            https.IsChecked = ip || preferredHttps;
            https.IsEnabled = !ip;
        }

        async Task Connect(Button button)
        {
            status.Text = "";
            try
            {
                var endpoint = RemoteIis.Endpoint(host.Text, https.IsChecked == true);
                var user = account.Text.Trim();
                using var secret = password.SecurePassword;
                if (string.IsNullOrWhiteSpace(user) || user.Any(char.IsControl) || secret.Length == 0)
                    throw new InvalidOperationException(T("Indique o utilizador e a palavra-passe."));
                password.Clear();
                button.IsEnabled = form.Body.IsEnabled = forget.IsEnabled = false;
                status.Foreground = Brush("Muted");
                status.Text = T("A ligar ao IIS remoto…");
                var result = demo ? DemoInventory(remoteDemo = DemoService.RemoteExample()) :
                    await RemoteIis.Read(endpoint, user, secret, token);
                if (token.IsCancellationRequested) return;
                if (!result.Iis) throw new InvalidOperationException(T("Ferramentas de gestão do IIS em falta"));
                var profile = RemoteIisProfile.Create(endpoint, user, secret, result);
                remoteStore?.Save(profile);
                remoteProfile = profile;
                remoteVerified = true;
                remoteError = null;
                RenderPage();
                form.Complete();
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                status.Foreground = Brush("Danger");
                status.Text = ErrorText(error);
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            finally { if (!token.IsCancellationRequested) button.IsEnabled = form.Body.IsEnabled = forget.IsEnabled = true; }
        }
    }

    private async Task<string?> RefreshRemoteIis(RemoteIisChange? change = null)
    {
        var profile = remoteProfile;
        if (!ready || profile is null || remoteRequest == profile.Id || (change is not null && !remoteVerified)) return null;
        var token = remoteLifetime.Token;
        remoteRequest = profile.Id;
        var inventoryChanged = false;
        try
        {
            using var password = profile.OpenPassword(remoteStore);
            var result = demo ? RefreshDemo(profile.Inventory, change)
                : await RemoteIis.Read(profile.Endpoint, profile.Account, password, token, change);
            if (token.IsCancellationRequested || remoteProfile?.Id != profile.Id) return null;
            if (!result.Iis) throw new InvalidOperationException(T("Ferramentas de gestão do IIS em falta"));
            var updated = profile with { Inventory = result with { Recycle = null, OperationError = null } };
            remoteProfile = updated;
            remoteVerified = true;
            remoteError = null;
            inventoryChanged = !profile.Inventory.Sites.SequenceEqual(result.Sites) || !profile.Inventory.Pools.SequenceEqual(result.Pools);
            if (inventoryChanged)
            {
                try { remoteStore?.Save(updated, onlyIfCurrent: true); }
                catch (Exception error) { Toast(ErrorText(error), true); }
            }
            return string.IsNullOrWhiteSpace(result.OperationError) ? null : ErrorText(new InvalidOperationException(result.OperationError));
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            if (remoteProfile?.Id == profile.Id)
            {
                remoteVerified = false;
                remoteError = error is CryptographicException ? T("Volte a guardar as credenciais do IIS remoto.") : ErrorText(error);
                return remoteError;
            }
            return null;
        }
        catch (Exception) when (token.IsCancellationRequested) { return null; }
        finally
        {
            if (remoteRequest == profile.Id) remoteRequest = null;
            if (!token.IsCancellationRequested && remoteProfile?.Id == profile.Id)
            {
                if (!loading)
                {
                    if (page == Page.Logs)
                    {
                        if (inventoryChanged && RenderLogFilters()) _ = RefreshLogs();
                    }
                    else RenderRows();
                }
            }
        }
    }

    private void AddRemoteRows(string query)
    {
        if (remoteProfile is not { } profile) return;
        var isSite = page == Page.Sites;
        var resource = isSite ? RemoteResource.Site : RemoteResource.Pool;
        var host = profile.Endpoint.Host;
        var items = (isSite ? profile.Inventory.Sites : profile.Inventory.Pools)
            .Where(item => Matches(query, item.Name, item.Bindings ?? "", host)).ToArray();
        if (items.Length == 0 && query.Length != 0 && !Matches(query, host)) return;
        var heading = new DockPanel { Margin = new Thickness(13, 8, 13, 6), LastChildFill = true, ToolTip = remoteError };
        if (remoteError is not null)
        {
            var connection = Txt(T("IIS remoto indisponível"), 11, "Danger");
            DockPanel.SetDock(connection, Dock.Right);
            heading.Children.Add(connection);
        }
        var server = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = T("IIS remoto") };
        server.Children.Add(new Hero { NameOfIcon = "computer-desktop", Ink = Brush("Muted"),
            Width = 13, Height = 13, Margin = new Thickness(0, 0, 6, 0) });
        server.Children.Add(Txt(host, 11, "Muted", true));
        AutomationProperties.SetName(server, $"{T("IIS remoto")}: {host}");
        heading.Children.Add(server);
        TableRows.Children.Add(heading);
        foreach (var item in items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var state = remoteVerified ? RemoteState(item.State) : ServerState.Unknown;
            var url = isSite ? RemoteBrowserUrl(item.Bindings, host) : null;
            AddResourceRow(item.Name, isSite ? url?.GetLeftPart(UriPartial.Authority) ?? item.Bindings ?? "–" : null,
                state, isSite ? "globe-alt" : "server-stack", () => ShowRemoteResource(profile.Id, resource, item.Name),
                remoteVerified ? async button =>
                {
                    if (remoteRequest == profile.Id || profile.Id != remoteProfile?.Id) return;
                    if (state.Running() && !FormWindow.Confirm(this, "Parar recurso remoto",
                        Format("Aplicar a operação a «{0}» em {1}?", item.Name, host))) return;
                    StartProgress(button);
                    var error = await RefreshRemoteIis(new(resource, item.Name,
                        state.Running() ? RemoteAction.Stop : RemoteAction.Start, SiteId: isSite ? item.Id : null));
                    if (error is not null) Toast(error, true);
                } : null,
                url, displayedState: !remoteVerified ? T("Por confirmar") : null);
        }
        if (items.Length == 0)
        {
            var empty = Txt(T(!remoteVerified ? "Por confirmar" : query.Length > 0 ? "Sem resultados." :
                isSite ? "Sem sites configurados." : "Sem application pools."), 12, "Muted");
            empty.Margin = new Thickness(13, 4, 13, 9);
            TableRows.Children.Add(empty);
        }
    }

    private static Uri? RemoteBrowserUrl(string? bindings, string endpoint)
    {
        foreach (var binding in (bindings ?? "").Split(',').OrderByDescending(binding => binding.StartsWith("https/", StringComparison.OrdinalIgnoreCase)))
        {
            var parts = Regex.Match(binding, @"^(https?)/(.*):(\d+):([^:]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!parts.Success || !int.TryParse(parts.Groups[3].Value, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
                continue;
            var host = parts.Groups[4].Value;
            if (host.Length == 0)
            {
                var address = parts.Groups[2].Value;
                host = address is "*" or "0.0.0.0" or "::" or "[::]" or "" ? endpoint : address;
            }
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Contains('*') ||
                (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip)) ||
                Uri.CheckHostName(host) == UriHostNameType.Unknown) continue;
            return new UriBuilder(parts.Groups[1].Value, host, port).Uri;
        }
        return null;
    }

    internal IReadOnlyList<VariableDestination> VariableDestinations(Guid? sourceDevice, string? sourceSite, string sourcePool)
    {
        var destinations = new List<VariableDestination>();
        if (iisReadiness?.Ready != false)
        {
            destinations.AddRange(sites.Where(site => site.Pool.Length > 0 && (sourceDevice is not null ||
                !string.Equals(site.Pool, sourcePool, StringComparison.OrdinalIgnoreCase)))
                .Select(site => new VariableDestination(null, Environment.MachineName, site.Id, site.Name, iis)));
        }
        if (remoteProfile is { } profile)
        {
            IIisConfiguration? service = demo ? remoteDemo : new RemoteIisService(profile, remoteLifetime.Token, remoteStore);
            if (service is not null)
            {
                destinations.AddRange(profile.Inventory.Sites.Where(site => profile.Id != sourceDevice ||
                    !string.Equals(site.Name, sourceSite, StringComparison.OrdinalIgnoreCase))
                    .Select(site => new VariableDestination(profile.Id, profile.Endpoint.Host,
                        site.Id is > 0 ? site.Id : null, site.Name, service)));
            }
        }
        return destinations.OrderBy(destination => destination.DeviceId is not null)
            .ThenBy(destination => destination.Site, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private async void ShowRemoteResource(Guid profileId, RemoteResource resource, string name)
    {
        if (remoteProfile is not { } profile || profile.Id != profileId) return;
        try
        {
            if (demo)
            {
                var sample = remoteDemo ?? DemoService.RemoteExample();
                await ResourceWindow.Remote(this, sample, sample, resource, name, profile.Endpoint.Host,
                    id => remoteDemo is null ? throw new InvalidOperationException(remoteError ?? T("IIS remoto indisponível"))
                        : resource == RemoteResource.Site
                            ? new(sample.Sites().Single(site => id is null ? site.Name == name : site.Id == id), sample.Pools().ToArray())
                            : new(null, [sample.Pools().Single(pool => pool.Name == name)]),
                    () => RefreshRemoteIis(), profile.Id);
                return;
            }
            var service = new RemoteIisService(profile, remoteLifetime.Token, remoteStore);
            await ResourceWindow.Remote(this, service, new RemoteJobService(service), resource, name, service.Host,
                id => service.Describe(resource, name, id), () => RefreshRemoteIis(), profile.Id);
        }
        catch (Exception error) { Toast(ErrorText(error), true); }
    }

    private static ServerState RemoteState(string state) => state switch
    {
        "Started" => ServerState.Running, "Stopped" => ServerState.Stopped, "Starting" => ServerState.Starting,
        "Stopping" => ServerState.Stopping, _ => ServerState.Unknown
    };

    private RemoteIisInventory RefreshDemo(RemoteIisInventory inventory, RemoteIisChange? change)
    {
        if (remoteDemo is not { } sample) return inventory;
        if (change?.Resource == RemoteResource.Site)
        {
            var site = sample.Sites().Single(item => item.Id == change.SiteId || item.Name == change.Name);
            sample.SetSiteRunning(site.Id, change.Action == RemoteAction.Start);
        }
        else if (change is not null) sample.SetPoolRunning(change.Name, change.Action == RemoteAction.Start);
        return DemoInventory(sample);
    }

    private static RemoteIisInventory DemoInventory(DemoService sample)
    {
        static string State(ServerState state) => state.Running() ? "Started" : "Stopped";
        return new RemoteIisInventory(true, sample.Sites().Select(site => new RemoteIisItem(site.Name, State(site.State),
            string.Join(",", site.Bindings.Select(binding => binding.Protocol + "/" + binding.Information)), site.Id)).ToArray(),
            sample.Pools().Select(pool => new RemoteIisItem(pool.Name, State(pool.State))).ToArray());
    }
}
