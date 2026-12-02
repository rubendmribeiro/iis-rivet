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
        var form = new FormWindow(this, "IIS remoto", "Teste de ligação e inventário", cancel: "Fechar", width: 515, drawer: true);
        form.Closed += (_, _) => lifetime.Cancel();
        var host = form.TextField("Nome DNS ou endereço IP");
        var account = form.TextField("Utilizador", "");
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

        var output = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
        form.Body.Children.Add(output);
        var button = form.FooterButton("Testar ligação", "Primary", async clicked => await Test(clicked));
        button.IsDefault = true;
        form.ShowDialog();

        async Task Test(Button testButton)
        {
            output.Children.Clear();
            try
            {
                var endpoint = RemoteIis.Endpoint(host.Text, https.IsChecked == true);
                var username = account.Text;
                using var secret = password.SecurePassword;
                if (string.IsNullOrWhiteSpace(username) || secret.Length == 0)
                    throw new InvalidOperationException(T("Indique o utilizador e a palavra-passe."));
                password.Clear();
                testButton.IsEnabled = form.Body.IsEnabled = false;
                Status(T("A ligar ao IIS remoto…"));
                var result = demo ? new RemoteIisInventory(true, [new("Sample site", "Started")], [new("Sample pool", "Started")])
                    : await RemoteIis.Read(endpoint, username, secret, token);
                if (token.IsCancellationRequested) return;
                output.Children.Clear();
                Status(T(result.Iis ? "Ligação autenticada." : "Ligação autenticada. Ferramentas de gestão do IIS em falta."));
                if (!result.Iis) return;
                Inventory("Sites", result.Sites);
                Inventory("Application Pools", result.Pools);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                output.Children.Clear();
                Status(ErrorText(error), true);
            }
            finally { if (!token.IsCancellationRequested) testButton.IsEnabled = form.Body.IsEnabled = true; }
        }

        void Status(string text, bool error = false)
        {
            var status = Txt(text, 12, error ? "Danger" : "Muted");
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            output.Children.Add(status);
        }

        void Inventory(string label, RemoteIisItem[] items)
        {
            var heading = Txt($"{T(label)} ({items.Length})", 13, "Text", true);
            heading.Margin = new Thickness(0, 9, 0, 4);
            output.Children.Add(heading);
            foreach (var item in items)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var state = Txt(T(item.State switch { "Started" => "Em execução", "Stopped" => "Parado", _ => item.State }), 11, "Muted");
                DockPanel.SetDock(state, Dock.Right);
                row.Children.Add(state);
                row.Children.Add(Txt(item.Name, 12));
                output.Children.Add(row);
            }
        }
    }
}
