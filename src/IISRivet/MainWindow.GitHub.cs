using System.Windows;
using System.Windows.Controls;

namespace IISRivet;

public partial class MainWindow
{
    private readonly GitHubProjects githubProjects;
    private readonly Dictionary<Guid, DemoDeploymentService> demoDeployments = new();

    internal GitHubProject[] ConnectedProjects() => githubProjects.List();

    internal IDeploymentService DeploymentFor(Guid? device)
    {
        if (demo)
        {
            var key = device ?? Guid.Empty;
            if (!demoDeployments.TryGetValue(key, out var service)) demoDeployments[key] = service = new();
            return service;
        }

        var profile = device is { } id
            ? remoteProfile is { } saved && saved.Id == id ? saved
                : throw new InvalidOperationException("A ligação guardada foi alterada noutra instância.")
            : null;
        return new DeploymentService(profile, remoteStore, remoteLifetime.Token);
    }

    private void RenderGitHubProjects()
    {
        var rows = new StackPanel();
        SettingsContent.Children.Add(new Border { Style = StyleFor("Card"), Margin = new Thickness(0, 11, 0, 0), Child = rows });
        var add = IconButton(T("Ligar repositório"), "plus", () => ConnectGitHub(null));
        rows.Children.Add(SettingRow("GitHub", "Repositórios ligados", add));
        try
        {
            foreach (var project in ConnectedProjects())
            {
                rows.Children.Add(Line());
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                actions.Children.Add(IconButton(T("Atualizar credencial"), "pencil", () => ConnectGitHub(project)));
                actions.Children.Add(IconButton(T("Esquecer ligação"), "trash", () =>
                {
                    if (!FormWindow.Confirm(this, "Esquecer ligação",
                        Format("Remover a ligação local a «{0}»? Para revogar o acesso das tarefas existentes, revogue o token no GitHub.", project.Repository))) return;
                    try { githubProjects.Forget(project); RenderSettings(); }
                    catch (Exception error) { Toast(ErrorText(error), true); }
                }));
                rows.Children.Add(SettingRow(project.Repository, "@" + project.Login, actions));
            }
        }
        catch (Exception error) { rows.Children.Add(Txt(ErrorText(error), 12, "Danger")); }
    }

    private void ConnectGitHub(GitHubProject? existing)
    {
        var form = new FormWindow(this, existing is null ? "Ligar repositório" : "Atualizar credencial");
        var repository = form.TextField("Repositório (proprietário/repositório)", existing?.Repository ?? "", existing is not null);
        var token = form.Field("Token GitHub", new PasswordBox());
        var link = ActionButton(T("Criar token no GitHub"), "arrow-up-right", "InlineLink", () =>
        {
            try { DesktopWindow.OpenBrowser(new Uri("https://github.com/settings/personal-access-tokens/new")); }
            catch (Exception error) { Toast(ErrorText(error), true); }
        });
        form.Body.Children.Add(link);
        form.Hint("Escolha o proprietário ou organização e o repositório. Dê acesso de leitura a Actions e Contents.");
        form.Submit("Ligar repositório", () =>
        {
            var name = repository.Text;
            var information = token.Password.Trim();
            token.Clear();
            return () => githubProjects.Connect(name, information).GetAwaiter().GetResult();
        });
        if (form.ShowDialog() == true) RenderSettings();
    }
}
