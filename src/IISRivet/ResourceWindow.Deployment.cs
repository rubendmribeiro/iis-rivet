using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using static IISRivet.MainWindow;

namespace IISRivet;

internal sealed partial class ResourceWindow
{
    private async Task RenderDeployment(SiteInfo site, int render)
    {
        var serviceResult = await main.LoadData(() => main.DeploymentFor(deviceId));
        if (closed || render != renderVersion) return;
        if (serviceResult.Error is not null) { Notice(serviceResult.Error, true); return; }
        var service = serviceResult.Value!;
        var data = await ReadSection(() => service.Status(site).GetAwaiter().GetResult(), render, allowLocal: true);
        if (closed || render != renderVersion) return;

        var status = data.Value;
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(Icon("Atualizar", "arrow-path", async () => await Render()));
        if (data.Error is not null)
        {
            AddSection("Automatic deploy", tools);
            Notice(data.Error, true);
            return;
        }
        var edit = Icon(status?.Plan is null ? "Configurar publicação" : "Editar publicação", status?.Plan is null ? "plus" : "pencil",
            async () => { if (ConfigureDeployment(service, site, status?.Plan)) await Render(); });
        tools.Children.Add(edit);
        if (status?.Plan is not null)
        {
            var publish = Icon("Publicar agora", "play", async () => await ChangeDeployment(() => service.Execute(site, false)));
            publish.IsEnabled = status.TaskInstalled && !status.Running;
            tools.Children.Add(publish);
            if (status.CanRollback)
            {
                var rollback = Icon("Reverter publicação", "arrow-path-rounded-square", async () =>
                {
                    if (Confirm("Reverter publicação", "Repor a versão anterior deste site?"))
                        await ChangeDeployment(() => service.Execute(site, true));
                });
                rollback.IsEnabled = status.TaskInstalled && !status.Running;
                tools.Children.Add(rollback);
            }
            var remove = Icon("Remover publicação automática", "trash", async () =>
            {
                if (Confirm("Remover publicação automática", "Remover a configuração, o histórico e a tarefa do Windows deste site?"))
                    await ChangeDeployment(() => service.Remove(site));
            });
            remove.IsEnabled = !status.Running;
            tools.Children.Add(remove);
        }

        AddSection(status?.Plan?.Repository ?? "Automatic deploy", tools);
        if (status?.Plan is not { } plan)
        {
            Notice(T("Sem publicação configurada."));
            return;
        }
        var interval = plan.Automatic ? Format("A cada {0} min", plan.Minutes) : T("Pausado");
        Notice($"{plan.Branch} · {interval}");
        if (!status.TaskInstalled) Notice(T("A tarefa de publicação não existe. Guarde novamente a configuração."), true);
        if (status.Running) Notice(T("Publicação em curso…"));
        if (status.Current is { Length: > 0 } commit) Notice(Format("Versão ativa · {0}", DisplayCommit(commit)));
        if (status.History.Length == 0) return;
        AddSection("Histórico", null, true);
        foreach (var entry in status.History)
        {
            var label = entry.State switch
            {
                "published" => T("Publicado"),
                "waiting" => T("A aguardar build"),
                "buildfailed" => T("Falha na build"),
                "rolledback" or "reverted" => T("Revertido"),
                _ => T("Falha na publicação")
            };
            var detail = entry.When.ToLocalTime().ToString("g", Lang.Culture);
            if (entry.Commit is { Length: > 0 } sha) detail += " · " + DisplayCommit(sha);
            if (!string.IsNullOrWhiteSpace(entry.Detail)) detail += Environment.NewLine + T(entry.Detail);
            AddRow(label, detail, new StackPanel());
        }

        async Task ChangeDeployment(Func<Task> action)
        {
            SetActionsEnabled(false);
            SetLoading(true, allowLocal: true);
            var outcome = await main.LoadData(() => { action().GetAwaiter().GetResult(); return true; });
            if (closed) return;
            SetActionsEnabled(true);
            await Render(outcome.Error, outcome.Error is not null);
        }
    }

    private bool ConfigureDeployment(IDeploymentService service, SiteInfo site, DeploymentPlan? previous)
    {
        var projects = main.ConnectedProjects();
        if (projects.Length == 0)
        {
            Notice(T("Ligue primeiro um repositório GitHub em Definições."), true);
            return false;
        }
        var editor = new FormWindow(form, "Automatic deploy", site.Name, width: 470, drawer: true);
        var index = Array.FindIndex(projects, project => string.Equals(project.Repository, previous?.Repository, StringComparison.OrdinalIgnoreCase));
        var projectChoice = editor.Choice("Repositório", projects, previous is null && projects.Length == 1 ? 0 : index);
        var branch = editor.TextField("Branch", previous?.Branch ?? "main");
        var minutes = editor.TextField("Intervalo (minutos)", (previous?.Minutes ?? 5).ToString(CultureInfo.InvariantCulture));
        var automatic = editor.Check("Publicação automática", previous?.Automatic ?? true);
        var workflow = editor.TextField("Workflow", previous?.Workflow ?? "deploy.yml");
        var artifact = editor.TextField("Artefacto", previous?.Artifact ?? "iis-package");
        var health = editor.TextField("URL de verificação (opcional)", previous?.HealthUrl ?? "");
        var advancedFields = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var field in new[] { workflow, artifact, health })
        {
            var group = (FrameworkElement)field.Parent;
            editor.Body.Children.Remove(group);
            advancedFields.Children.Add(group);
        }
        var copyExample = ActionButton(T("Copiar workflow .NET"), "square-2-stack", "InlineLink", () =>
        {
            try { Clipboard.SetText(DeploymentService.WorkflowExample(branch.Text.Trim(), artifact.Text.Trim())); }
            catch (Exception error) { main.Toast(ErrorText(error), true); }
        });
        advancedFields.Children.Add(copyExample);
        editor.Body.Children.Add(new Expander { Header = T("Opções avançadas"), Style = StyleFor("SetupDisclosure"), Content = advancedFields });
        editor.Submit("Guardar", () =>
        {
            if (projectChoice.SelectedItem is not GitHubProject project)
                throw new InvalidOperationException("Selecione um repositório GitHub.");
            if (!int.TryParse(minutes.Text, out var interval) || interval is < 1 or > 1440)
                throw new InvalidOperationException("Indique um intervalo entre 1 e 1440 minutos.");
            var plan = new DeploymentPlan(project.Repository, branch.Text.Trim(), workflow.Text.Trim(), artifact.Text.Trim(),
                interval, automatic.IsChecked == true, health.Text.Trim());
            return () => service.Save(site, plan, project).GetAwaiter().GetResult();
        });
        return editor.ShowDialog() == true;
    }

    private static string DisplayCommit(string value) => value[..Math.Min(value.Length, 8)];
}
