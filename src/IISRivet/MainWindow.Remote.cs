using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace IISRivet;

public partial class MainWindow
{
    private void ShowRemoteIis()
    {
        using var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        var form = new FormWindow(this, "IIS remoto", "Gestão de sites e pools existentes", cancel: "Fechar", width: 540, drawer: true);
        form.Closed += (_, _) => lifetime.Cancel();
        var host = form.TextField("Nome DNS ou endereço IP");
        var account = form.TextField("Utilizador");
        var password = form.Field("Palavra-passe", new PasswordBox());
        var https = form.Check("Usar HTTPS (porta 5986)", false);
        var preferredHttps = false;
        https.Click += (_, _) => preferredHttps = https.IsChecked == true;
        host.TextChanged += (_, _) =>
        {
            var ip = RemoteIis.IsIp(host.Text);
            https.IsChecked = ip || preferredHttps;
            https.IsEnabled = !ip;
        };
        form.Hint("Para Kerberos, use o nome DNS completo e uma conta DOMÍNIO\\utilizador.");

        var fields = form.Body.Children.Cast<UIElement>().ToArray();
        var output = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
        form.Body.Children.Add(output);
        Uri? endpoint = null;
        string username = "";
        SecureString? sessionSecret = null;
        RemoteIisInventory? inventory = null;
        (RemoteResource Resource, string Name)? selection = null;
        var verified = false;
        Button connect = null!, refresh = null!, disconnect = null!;
        connect = form.FooterButton("Ligar ao servidor", "Primary", async button => await Connect(button));
        connect.IsDefault = true;
        refresh = form.FooterButton("Atualizar", null, async button => await Update(null, button), "arrow-path", leading: true);
        disconnect = form.FooterButton("Terminar ligação", "QuietButton", Disconnect);
        refresh.Visibility = disconnect.Visibility = Visibility.Collapsed;
        try { form.ShowDialog(); }
        finally { sessionSecret?.Dispose(); }

        async Task Connect(Button button)
        {
            output.Children.Clear();
            try
            {
                var target = RemoteIis.Endpoint(host.Text, https.IsChecked == true);
                var user = account.Text;
                using var secret = password.SecurePassword;
                if (string.IsNullOrWhiteSpace(user) || secret.Length == 0)
                    throw new InvalidOperationException(T("Indique o utilizador e a palavra-passe."));
                password.Clear();
                button.IsEnabled = form.Body.IsEnabled = false;
                Status(T("A ligar ao IIS remoto…"));
                var result = demo ? new RemoteIisInventory(true, [new("Sample site", "Started", "http/*:80:sample.example.test")],
                    [new("Sample pool", "Started")]) : await RemoteIis.Read(target, user, secret, token);
                if (token.IsCancellationRequested) return;
                if (!result.Iis)
                {
                    output.Children.Clear();
                    Status(T("Ligação autenticada. Ferramentas de gestão do IIS em falta."));
                    return;
                }
                endpoint = target;
                username = user;
                sessionSecret = secret.Copy();
                sessionSecret.MakeReadOnly();
                inventory = result;
                verified = true;
                form.Body.Children.Clear();
                form.Body.Children.Add(output);
                connect.Visibility = Visibility.Collapsed;
                refresh.Visibility = disconnect.Visibility = Visibility.Visible;
                Render();
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                output.Children.Clear();
                Status(ErrorText(error), true);
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            finally { if (!token.IsCancellationRequested) button.IsEnabled = form.Body.IsEnabled = true; }
        }

        void Disconnect()
        {
            sessionSecret?.Dispose();
            sessionSecret = null;
            inventory = null;
            selection = null;
            output.Children.Clear();
            form.Body.Children.Clear();
            foreach (var field in fields) form.Body.Children.Add(field);
            form.Body.Children.Add(output);
            connect.Visibility = Visibility.Visible;
            refresh.Visibility = disconnect.Visibility = Visibility.Collapsed;
            password.Focus();
        }

        async Task Update(RemoteIisChange? change, Button trigger)
        {
            if (sessionSecret is null || endpoint is null || inventory is null || !refresh.IsEnabled) return;
            form.Body.IsEnabled = refresh.IsEnabled = disconnect.IsEnabled = false;
            if (change is not null) StartProgress(trigger);
            var spin = change is null ? RefreshSpin.Start(trigger) : null;
            string? message = null;
            var failed = false;
            try
            {
                var result = demo ? Simulate(inventory, change) : await RemoteIis.Read(endpoint, username, sessionSecret, token, change);
                if (!result.Iis) throw new InvalidOperationException(T("Ligação autenticada. Ferramentas de gestão do IIS em falta."));
                inventory = result;
                verified = true;
                message = result.Recycle switch
                {
                    "idle" => T("O pool estava ativo, sem processos para substituir."),
                    "replaced" => T("O IIS confirmou um novo processo."),
                    _ => null
                };
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                verified = false;
                failed = true;
                message = ErrorText(error);
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            finally
            {
                if (spin is not null) await spin.Finish();
                if (!token.IsCancellationRequested)
                {
                    form.Body.IsEnabled = refresh.IsEnabled = disconnect.IsEnabled = true;
                    Render(message, failed);
                }
            }
        }

        void Render(string? message = null, bool failed = false)
        {
            output.Children.Clear();
            if (inventory is null || endpoint is null) return;
            output.Children.Add(Txt(endpoint.Host, 13, "Muted", true));
            if (message is not null) Status(message, failed);
            if (selection is { } selected)
            {
                var list = selected.Resource == RemoteResource.Site ? inventory.Sites : inventory.Pools;
                var item = list.FirstOrDefault(candidate => candidate.Name == selected.Name);
                if (item is not null) { Details(selected.Resource, item); return; }
                selection = null;
            }
            Items("Sites", RemoteResource.Site, inventory.Sites);
            Items("Application Pools", RemoteResource.Pool, inventory.Pools);
        }

        void Status(string text, bool error = false)
        {
            var status = Txt(text, 12, error ? "Danger" : "Muted");
            status.Margin = new Thickness(0, 5, 0, 0);
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            output.Children.Add(status);
        }

        void Items(string label, RemoteResource resource, RemoteIisItem[] items)
        {
            var heading = Txt($"{T(label)} ({items.Length})", 13, "Text", true);
            heading.Margin = new Thickness(0, 11, 0, 4);
            output.Children.Add(heading);
            foreach (var item in items.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var state = Txt(StateLabel(item.State), 11, "Muted");
                DockPanel.SetDock(state, Dock.Right);
                row.Children.Add(state);
                var open = ActionButton(item.Name, resource == RemoteResource.Site ? "globe-alt" : "server-stack", "RowTitle", () =>
                {
                    selection = (resource, item.Name);
                    Render();
                });
                open.HorizontalContentAlignment = HorizontalAlignment.Left;
                row.Children.Add(open);
                output.Children.Add(row);
            }
        }

        void Details(RemoteResource resource, RemoteIisItem item)
        {
            var heading = new DockPanel { Margin = new Thickness(0, 8, 0, 3) };
            var back = IconButton(T("Voltar"), "arrow-left", () => { selection = null; Render(); });
            DockPanel.SetDock(back, Dock.Left);
            heading.Children.Add(back);
            heading.Children.Add(Txt(item.Name, 17, "Text", true));
            output.Children.Add(heading);
            Status(StateLabel(item.State));
            if (!string.IsNullOrWhiteSpace(item.Bindings))
            {
                var bindings = Txt(item.Bindings, 12, "Muted");
                bindings.Margin = new Thickness(0, 8, 0, 0);
                output.Children.Add(bindings);
            }
            if (!verified || item.State is not ("Started" or "Stopped")) return;
            var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var running = item.State == "Started";
            Add(running ? RemoteAction.Stop : RemoteAction.Start, running ? "Desligar" : "Ligar", "power",
                running ? "Parar recurso remoto" : null);
            if (running && resource == RemoteResource.Pool) Add(RemoteAction.Recycle, "Reciclar", "arrow-path", "Reciclar application pool");
            output.Children.Add(actions);

            void Add(RemoteAction operation, string label, string icon, string? confirm)
            {
                var button = ActionButton(T(label), icon, null, async clicked =>
                {
                    if (confirm is null || FormWindow.Confirm(form, confirm,
                        Format("Aplicar a operação a «{0}» em {1}?", item.Name, endpoint!.Host)))
                        await Update(new(resource, item.Name, operation), clicked);
                });
                button.Margin = new Thickness(0, 0, 5, 0);
                actions.Children.Add(button);
            }
        }

        static string StateLabel(string state) => T(state switch { "Started" => "Em execução", "Stopped" => "Parado", _ => state });
    }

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
