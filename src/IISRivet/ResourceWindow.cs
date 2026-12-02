using System.Windows;
using System.Windows.Controls;
using static IISRivet.MainWindow;

namespace IISRivet;

internal sealed class ResourceWindow
{
    private enum Section { General, Variables, Cron }
    private readonly MainWindow main;
    private readonly IIisService iis;
    private readonly IJobService? scheduler;
    private readonly FormWindow form;
    private readonly long? siteId;
    private readonly string? poolKey;
    private Section active;
    private bool closed;
    private int renderVersion;

    private ResourceWindow(MainWindow main, IIisService iis, IJobService? scheduler, SiteInfo? site, PoolInfo? pool)
    {
        this.main = main;
        this.iis = iis;
        this.scheduler = scheduler;
        siteId = site?.Id;
        poolKey = pool?.Name;
        form = new FormWindow(main, site?.Name ?? pool!.Name, cancel: "Fechar", width: 610) { MinHeight = 282 };
        form.Closed += (_, _) => closed = true;
        form.Loaded += async (_, _) => await Render();
    }

    public static void Site(MainWindow main, IIisService iis, IJobService scheduler, SiteInfo site) =>
        new ResourceWindow(main, iis, scheduler, site, null).form.ShowDialog();

    public static void Pool(MainWindow main, IIisService iis, PoolInfo pool) =>
        new ResourceWindow(main, iis, null, null, pool).form.ShowDialog();

    private async Task Render(string? message = null, bool isError = false)
    {
        if (closed) return;
        var render = ++renderVersion;
        var site = siteId is { } id ? main.Site(id) : null;
        var pool = poolKey is not null ? main.Pool(poolKey) : null;
        if (site is null && pool is null) { form.Close(); return; }
        form.Heading.Text = form.Title = site?.Name ?? pool!.Name;
        BuildTabs(site is not null);
        form.Body.Children.Clear();
        if (message is not null) Notice(message, isError);
        if (active == Section.General)
        {
            if (site is not null) SiteDetails(site);
            else PoolDetails(pool!);
        }
        else if (active == Section.Cron && site is not null)
            Cron(site);
        else
        {
            var name = site?.Pool ?? pool!.Name;
            if (string.IsNullOrEmpty(name)) { Notice(T("Sem application pool associado.")); return; }
            var data = await main.LoadData(() => iis.Variables(name));
            if (closed || render != renderVersion) return;
            if (data.Error is not null) Notice(data.Error, true);
            else Variables(name, site?.Name, data.Value!);
        }

        void Variables(string name, string? siteName, IReadOnlyList<VariableInfo> entries)
        {
            var count = main.Pool(name)?.Sites;
            var title = siteName is null ? T("Variáveis") : name;
            AddSection(title, Button("Nova variável", "plus", async () =>
            {
                if (Editors.Variable(form, iis, name, null)) await Render();
            }, "Primary"));
            if (siteName is not null && count > 1)
                Notice(Format("Pool partilhado por {0} sites.", count.Value));
            if (entries.Count == 0) Notice(T("Sem variáveis."));
            foreach (var variable in entries)
                AddRow(variable.Name, "••••••••", Icon("Editar variável", "pencil-square", async () =>
                {
                    if (Editors.Variable(form, iis, name, variable)) await Render();
                }));
            Notice(T("Recicle o pool para aplicar as variáveis aos processos ativos."));
        }
    }

    private void BuildTabs(bool hasSite)
    {
        form.HeaderBelow.Children.Clear();
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 6) };
        AddTab(Section.General, "Geral", "adjustments-horizontal");
        AddTab(Section.Variables, "Variáveis", "variable");
        if (hasSite) AddTab(Section.Cron, "Cron", "clock");
        form.HeaderBelow.Children.Add(tabs);

        void AddTab(Section section, string label, string icon)
        {
            var tab = Button(label, icon, async () => { if (active != section) { active = section; await Render(); } }, "QuietButton");
            if (active == section)
            {
                tab.Background = Brush("Hover");
                tab.Foreground = Brush("Text");
            }
            tabs.Children.Add(tab);
        }
    }

    private void SiteDetails(SiteInfo site)
    {
        AddSection("Configuração", Button("Editar site", "pencil-square", async () =>
        {
            if (Editors.Site(form, iis, site, main.Pools, out _)) { await main.Reload(); await Render(); }
        }));
        AddField("Pasta física", site.Directory);
        AddField("Application pool", site.Pool);
        AddField("Arranque automático", T(site.AutoStart ? "Sim" : "Não"));
        AddSection("Bindings", Button("Adicionar binding", "plus", async () => await Binding(site, null)), true);
        foreach (var binding in site.Bindings)
        {
            var edit = Icon("Editar binding", "pencil-square", async () => await Binding(site, binding));
            edit.IsEnabled = binding.CanEdit;
            var id = binding.Information;
            AddRow(binding.Protocol.ToUpperInvariant(), id, edit);
        }
        AddSection("Operações", null, true);
        var operations = new WrapPanel();
        if (site.State is ServerState.Running or ServerState.Stopped)
            operations.Children.Add(Button(site.State.Running() ? "Parar site" : "Iniciar site", "power", async () =>
            {
                if (!site.State.Running() || Confirm("Parar site", Format("Parar «{0}»?", site.Name)))
                    await Change(() => iis.SetSiteRunning(site.Id, !site.State.Running()));
            }));
        operations.Children.Add(Button("Remover site", "trash", async () =>
        {
            await main.Reload();
            if (main.JobsError is not null) { await Render(main.JobsError, true); return; }
            if (main.Jobs(site.Id).Count > 0) { await Render(T("Remova os crons do site antes de o remover."), true); return; }
            if (Confirm("Remover site", Format("Remover «{0}» do IIS? Os ficheiros e o application pool são mantidos.", site.Name)))
                await Change(() => iis.DeleteSite(site.Id));
        }, "DangerButton"));
        form.Body.Children.Add(operations);
    }

    private void PoolDetails(PoolInfo pool)
    {
        AddField("Runtime", pool.Runtime.Length == 0 ? T("Sem CLR") : $".NET CLR {pool.Runtime}");
        AddField("Sites", pool.Sites.ToString(Lang.Culture));
        AddSection("Operações", null, true);
        var operations = new WrapPanel();
        operations.Children.Add(Button("Reciclagem automática", "clock", async () =>
        {
            await Load(() => iis.Recycling(pool.Name), settings => Editors.Recycling(form, iis, pool, settings));
        }));
        if (pool.State.Running())
            operations.Children.Add(Button("Reciclar agora", "arrow-path", async () =>
            {
                if (Confirm("Reciclar application pool", Format("Reciclar «{0}»? As aplicações deste pool são afetadas.", pool.Name)))
                    await Change(() => iis.RecyclePool(pool.Name) == RecycleOutcome.Idle
                        ? T("O pool estava ativo, sem processos para substituir.")
                        : T("O IIS confirmou um novo processo."));
            }));
        if (pool.State is ServerState.Running or ServerState.Stopped)
            operations.Children.Add(Button(pool.State.Running() ? "Parar pool" : "Iniciar pool", "power", async () =>
            {
                if (!pool.State.Running() || Confirm("Parar pool", Format("Parar «{0}»? As aplicações deste pool são afetadas.", pool.Name)))
                    await Change(() => iis.SetPoolRunning(pool.Name, !pool.State.Running()));
            }));
        form.Body.Children.Add(operations);
    }

    private void Cron(SiteInfo site)
    {
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal };
        toolbar.Children.Add(Icon("Atualizar", "arrow-path", async () => { await main.Reload(); await Render(); }));
        var add = Button("Novo cron", "plus", async () =>
        {
            if (Editors.HttpJob(form, scheduler!, site, null)) { await main.Reload(); await Render(); }
        }, "Primary");
        add.IsEnabled = main.JobsError is null;
        toolbar.Children.Add(add);
        AddSection("Pedidos HTTP", toolbar);
        if (main.JobsError is not null) { Notice(main.JobsError, true); return; }
        var jobs = main.Jobs(site.Id);
        if (jobs.Count == 0) Notice(T("Sem crons neste site."));
        foreach (var job in jobs)
        {
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            controls.Children.Add(StatusDot(job.Running || job.Enabled ? ServerState.Running : ServerState.Stopped));
            var run = Icon("Executar agora", "play", async () => await Change(() => scheduler!.Execute(job.Key, JobOperation.Run)));
            run.IsEnabled = job.Enabled && !job.Running;
            controls.Children.Add(run);
            controls.Children.Add(Icon(job.Enabled ? "Desativar" : "Ativar", job.Enabled ? "pause" : "power", async () =>
                await Change(() => scheduler!.Execute(job.Key, job.Enabled ? JobOperation.Disable : JobOperation.Enable))));
            var edit = Icon("Editar cron", "pencil-square", async () =>
            {
                if (Editors.HttpJob(form, scheduler!, site, job)) { await main.Reload(); await Render(); }
            });
            edit.IsEnabled = job.Input is not null;
            controls.Children.Add(edit);
            controls.Children.Add(Icon("Remover cron", "trash", async () =>
            {
                if (Confirm("Remover cron", Format("Remover «{0}»?", job.Name)))
                    await Change(() => scheduler!.Execute(job.Key, JobOperation.Delete));
            }));
            var plan = job.Input is { } input ? Rules.Schedule(input) : T(job.Schedule);
            var method = job.Input?.Http?.Method;
            var title = $"{job.Name}  ·  {plan}";
            var desc = $"{(method is not null ? method + "  " : "")}{job.Url}";
            var next = job.Next is { } due ? Format("Próxima: {0:g}", due) : "";
            var last = job.Last is { } ran ? Format("Última: {0:g} · {1}", ran,
                job.Result == 0 ? T("OK") : $"0x{job.Result:X8}") : "";
            var timing = string.Join("    ", new[] { next, last }.Where(value => value.Length > 0));
            AddRow(title, timing.Length == 0 ? desc : desc + Environment.NewLine + timing, controls);
        }
    }

    private async Task Binding(SiteInfo site, BindingInfo? binding) =>
        await Load(iis.Certificates, list => Editors.Binding(form, iis, site, binding, list));

    private async Task Load<T>(Func<T> read, Func<T, bool> show)
    {
        form.Body.IsEnabled = false;
        var result = await main.LoadData(read);
        if (closed) return;
        form.Body.IsEnabled = true;
        if (result.Error is not null) { await Render(result.Error, true); return; }
        if (show(result.Value!)) { await main.Reload(); await Render(); }
    }

    private Task Change(Action action) => Change(() => { action(); return null; });

    private async Task Change(Func<string?> action)
    {
        form.Body.IsEnabled = false;
        var result = await main.LoadData(action);
        await main.Reload();
        if (closed) return;
        form.Body.IsEnabled = true;
        await Render(result.Error ?? result.Value, result.Error is not null);
    }

    private void AddSection(string title, FrameworkElement? action, bool divider = false)
    {
        if (divider)
        {
            var line = Line();
            line.Margin = new Thickness(0, 8, 0, 8);
            form.Body.Children.Add(line);
        }
        var row = new DockPanel { MinHeight = 28, LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };
        if (action is not null) { DockPanel.SetDock(action, Dock.Right); row.Children.Add(action); }
        row.Children.Add(Txt(T(title), 13, "Text", true));
        form.Body.Children.Add(row);
    }

    private void AddField(string label, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3), MinHeight = 22 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(133) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Put(grid, Txt(T(label), 12, "Muted"), 0);
        Put(grid, Txt(string.IsNullOrEmpty(value) ? "–" : value, 12), 1);
        form.Body.Children.Add(grid);
    }

    private void AddRow(string title, string detail, FrameworkElement action)
    {
        var border = new Border { Background = Brush("Inset"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5, 5, 5), Margin = new Thickness(0, 0, 0, 4) };
        var row = new DockPanel { LastChildFill = true };
        action.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        text.Children.Add(Txt(title, 12, "Text", true));
        text.Children.Add(Txt(detail, 11, "Muted"));
        row.Children.Add(text);
        border.Child = row;
        form.Body.Children.Add(border);
    }

    private void Notice(string text, bool error = false)
    {
        var block = Txt(text, 12, error ? "Danger" : "Muted");
        block.Margin = new Thickness(0, 4, 0, 5);
        form.Body.Children.Add(block);
    }

    private Button Button(string label, string icon, Action click, string? style = null)
    {
        var button = ActionButton(T(label), icon, style, click);
        button.Margin = new Thickness(0, 0, 5, 0);
        return button;
    }

    private static Button Icon(string label, string icon, Action click) => IconButton(T(label), icon, click, true);
    private bool Confirm(string title, string prompt) => FormWindow.Confirm(form, title, prompt);
}
