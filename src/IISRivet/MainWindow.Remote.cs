using System.Security.Cryptography;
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
    private event Action? RemoteReadFinished;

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
                var result = demo ? new RemoteIisInventory(true, [new("Sample site", "Started", "http/*:80:sample.example.test")],
                    [new("Sample pool", "Started")]) : await RemoteIis.Read(endpoint, user, secret, token);
                if (token.IsCancellationRequested) return;
                if (!result.Iis) throw new InvalidOperationException(T("Ligação autenticada. Ferramentas de gestão do IIS em falta."));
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
        if (profile is null || remoteRequest == profile.Id || (change is not null && !remoteVerified)) return null;
        var token = remoteLifetime.Token;
        remoteRequest = profile.Id;
        RenderRows();
        try
        {
            if (remoteStore is not null && remoteStore.Load()?.Id != profile.Id)
                throw new InvalidOperationException(T("A ligação guardada foi alterada noutra instância."));
            using var password = profile.OpenPassword();
            var result = demo ? Simulate(profile.Inventory, change) : await RemoteIis.Read(profile.Endpoint, profile.Account, password, token, change);
            if (token.IsCancellationRequested || remoteProfile?.Id != profile.Id) return null;
            if (!result.Iis) throw new InvalidOperationException(T("Ligação autenticada. Ferramentas de gestão do IIS em falta."));
            var updated = profile with { Inventory = result with { Recycle = null } };
            remoteProfile = updated;
            remoteVerified = true;
            remoteError = null;
            if (!profile.Inventory.Sites.SequenceEqual(result.Sites) || !profile.Inventory.Pools.SequenceEqual(result.Pools))
            {
                try { remoteStore?.Save(updated, onlyIfCurrent: true); }
                catch (Exception error) { Toast(ErrorText(error), true); }
            }
            return result.Recycle switch
            {
                "idle" => T("O pool estava ativo, sem processos para substituir."),
                "replaced" => T("O IIS confirmou um novo processo."),
                _ => null
            };
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            if (remoteProfile?.Id == profile.Id)
            {
                remoteVerified = false;
                remoteError = error is CryptographicException ? T("Volte a guardar as credenciais do IIS remoto.") : ErrorText(error);
            }
            return null;
        }
        catch (Exception) when (token.IsCancellationRequested) { return null; }
        finally
        {
            if (remoteRequest == profile.Id) remoteRequest = null;
            if (!token.IsCancellationRequested && remoteProfile?.Id == profile.Id)
            {
                RenderRows();
                RemoteReadFinished?.Invoke();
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
        var busy = remoteRequest == profile.Id;
        var connectionStatus = busy ? T("A atualizar o estado IIS…") : remoteVerified ? T("Ligação autenticada.") : T("IIS remoto indisponível");
        var heading = new DockPanel { Margin = new Thickness(13, 8, 13, 6), LastChildFill = true, ToolTip = remoteError };
        var connection = Txt(connectionStatus, 11, "Muted");
        DockPanel.SetDock(connection, Dock.Right);
        heading.Children.Add(connection);
        heading.Children.Add(Txt($"{T("IIS remoto")} · {host}", 11, "Muted", true));
        TableRows.Children.Add(heading);
        foreach (var item in items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var state = remoteVerified ? RemoteState(item.State) : ServerState.Unknown;
            AddResourceRow(item.Name, isSite ? item.Bindings ?? "–" : null, state, isSite ? "globe-alt" : "server-stack",
                () => ShowRemoteResource(profile.Id, resource, item.Name), null,
                displayedState: !remoteVerified ? T("Por confirmar") : null);
        }
        if (items.Length == 0)
        {
            var empty = Txt(T(!remoteVerified ? "Por confirmar" : query.Length > 0 ? "Sem resultados." :
                isSite ? "Sem sites configurados." : "Sem application pools."), 12, "Muted");
            empty.Margin = new Thickness(13, 4, 13, 9);
            TableRows.Children.Add(empty);
        }
    }

    private void ShowRemoteResource(Guid profileId, RemoteResource resource, string name)
    {
        if (remoteProfile is not { } profile || profile.Id != profileId) return;
        var form = new FormWindow(this, name, profile.Endpoint.Host, cancel: "Fechar", width: 510, drawer: true);
        var closed = false;
        string? operationMessage = null;
        Button refresh = null!;
        refresh = form.FooterButton("Atualizar", null, async _ => await Update(null), "arrow-path", leading: true);
        form.Closed += (_, _) => closed = true;
        void OnReadFinished() { if (!closed) Render(); }
        RemoteReadFinished += OnReadFinished;
        try { Render(); form.ShowDialog(); }
        finally { RemoteReadFinished -= OnReadFinished; }

        async Task Update(RemoteIisChange? change)
        {
            if (remoteRequest == profileId || remoteProfile?.Id != profileId) return;
            form.Body.IsEnabled = refresh.IsEnabled = false;
            operationMessage = await RefreshRemoteIis(change);
            if (!closed) { form.Body.IsEnabled = true; Render(); }
        }

        void Render()
        {
            var current = remoteProfile;
            form.Body.Children.Clear();
            refresh.IsEnabled = remoteRequest != profileId && current?.Id == profileId;
            if (current?.Id != profileId) return;
            var items = resource == RemoteResource.Site ? current.Inventory.Sites : current.Inventory.Pools;
            var item = items.FirstOrDefault(candidate => candidate.Name == name);
            if (item is null) { form.Body.Children.Add(Txt(T("Este recurso já não existe no servidor."), 12, "Muted")); return; }
            var state = RemoteState(item.State);
            form.Body.Children.Add(Txt(T(remoteVerified ? state.Label() : "Por confirmar"), 13, "Text", true));
            if (!string.IsNullOrWhiteSpace(item.Bindings)) form.Body.Children.Add(Txt(item.Bindings, 12, "Muted"));
            if (remoteError is not null) form.Body.Children.Add(Txt(remoteError, 12, "Danger"));
            if (operationMessage is not null) form.Body.Children.Add(Txt(operationMessage, 12, "Muted"));
            if (!remoteVerified || remoteRequest == profileId || state is not (ServerState.Running or ServerState.Stopped)) return;
            var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            Add(state.Running() ? RemoteAction.Stop : RemoteAction.Start, state.Running() ? "Desligar" : "Ligar", "power",
                state.Running() ? "Parar recurso remoto" : null);
            if (state.Running() && resource == RemoteResource.Pool) Add(RemoteAction.Recycle, "Reciclar", "arrow-path", "Reciclar application pool");
            form.Body.Children.Add(actions);

            void Add(RemoteAction operation, string label, string icon, string? confirm)
            {
                var button = ActionButton(T(label), icon, null, async clicked =>
                {
                    if (confirm is null || FormWindow.Confirm(form, confirm, Format("Aplicar a operação a «{0}» em {1}?", name, profile.Endpoint.Host)))
                    {
                        StartProgress(clicked);
                        await Update(new(resource, name, operation));
                    }
                });
                button.Margin = new Thickness(0, 0, 5, 0);
                actions.Children.Add(button);
            }
        }
    }

    private static ServerState RemoteState(string state) => state switch
    {
        "Started" => ServerState.Running, "Stopped" => ServerState.Stopped, "Starting" => ServerState.Starting,
        "Stopping" => ServerState.Stopping, _ => ServerState.Unknown
    };

    private static RemoteIisInventory Simulate(RemoteIisInventory result, RemoteIisChange? change)
    {
        if (change is null) return result with { Recycle = null };
        if (change.Action == RemoteAction.Recycle) return result with { Recycle = "replaced" };
        var state = change.Action == RemoteAction.Start ? "Started" : "Stopped";
        RemoteIisItem[] Update(RemoteIisItem[] items) => items.Select(item => item.Name == change.Name ? item with { State = state } : item).ToArray();
        return change.Resource == RemoteResource.Site ? result with { Sites = Update(result.Sites), Recycle = null }
            : result with { Pools = Update(result.Pools), Recycle = null };
    }
}
