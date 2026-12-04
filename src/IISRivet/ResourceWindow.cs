using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using static IISRivet.MainWindow;

namespace IISRivet;

internal sealed partial class ResourceWindow
{
    private enum Section { General, Variables, Cron, Deployment, Sites }
    private readonly MainWindow main;
    private readonly IIisConfiguration iis;
    private readonly IIisService? local;
    private readonly Func<long?, RemoteIisDetails>? describe;
    private readonly Func<Task>? refreshInventory;
    private readonly Guid? deviceId;
    private RemoteIisDetails? remoteDetails;
    private long? remoteSiteId;
    private Viewbox? loadingRing;
    private bool readingDetails;
    private string? detailsError;
    private readonly IJobService? scheduler;
    private readonly FormWindow form;
    private readonly long? siteId;
    private readonly string? poolKey;
    private readonly Button? removeSiteButton;
    private readonly Button? refreshButton;
    private readonly TabControl tabs = new();
    private readonly HashSet<string> changedPools = new(StringComparer.OrdinalIgnoreCase);
    private Section active;
    private bool closed;
    private bool variableSearchOpen;
    private string variableQuery = "";
    private Action<MouseButtonEventArgs>? dismissVariableSearch;
    private int renderVersion;

    private ResourceWindow(MainWindow main, IIisConfiguration iis, IJobService? scheduler, SiteInfo? site, PoolInfo? pool,
        RemoteResource? resource = null, string? name = null, string? host = null,
        Func<long?, RemoteIisDetails>? describe = null, Func<Task>? refreshInventory = null, Guid? deviceId = null)
    {
        this.main = main;
        this.iis = iis;
        local = resource is null ? (IIisService)iis : null;
        this.describe = describe;
        this.refreshInventory = refreshInventory;
        this.deviceId = deviceId;
        this.scheduler = scheduler;
        siteId = site?.Id;
        poolKey = pool?.Name;
        var hasSite = site is not null || resource == RemoteResource.Site;
        form = new FormWindow(main, name ?? site?.Name ?? pool!.Name, host, cancel: "Fechar",
            width: hasSite ? 580 : 520, drawer: true) { MinHeight = 282 };
        if (site is not null)
            removeSiteButton = form.FooterButton("Remover site", "DangerButton", async () => await RemoveSite(site.Id), "trash", leading: true);
        if (describe is not null)
            refreshButton = form.FooterButton("Atualizar", null, async button =>
            {
                await RefreshFromButton(button);
            }, "arrow-path", leading: true);
        BuildTabs(hasSite);
        form.PreviewMouseDown += (_, args) => dismissVariableSearch?.Invoke(args);
        form.Closed += (_, _) => closed = true;
        form.Loaded += async (_, _) =>
        {
            if (describe is null) await Render();
            else await Refresh();
        };
    }

    public static Task Site(MainWindow main, IIisService iis, IJobService scheduler, SiteInfo site) =>
        new ResourceWindow(main, iis, scheduler, site, null).Show();

    public static Task Pool(MainWindow main, IIisService iis, PoolInfo pool) =>
        new ResourceWindow(main, iis, null, null, pool).Show();

    public static Task Remote(MainWindow main, IIisConfiguration iis, IJobService scheduler, RemoteResource resource,
        string name, string host, Func<long?, RemoteIisDetails> describe, Func<Task> refreshInventory, Guid? deviceId) =>
        new ResourceWindow(main, iis, resource == RemoteResource.Site ? scheduler : null, null, null,
            resource, name, host, describe, refreshInventory, deviceId).Show();

    private IReadOnlyList<PoolInfo> Pools => describe is null ? main.Pools : remoteDetails?.Pools ?? [];
    private PoolInfo? FindPool(string name) =>
        Pools.FirstOrDefault(pool => string.Equals(pool.Name, name, StringComparison.OrdinalIgnoreCase));

    private async Task Show()
    {
        form.ShowDialog();
        if (changedPools.Count == 0) return;
        if (describe is null) { await main.RecycleChangedPools(changedPools); return; }
        foreach (var name in changedPools)
        {
            var result = await main.LoadData(() => iis.RecyclePool(name, skipInactive: true));
            if (result.Error is not null) main.Toast(result.Error, true);
        }
        await refreshInventory!();
    }

    private async Task RefreshFromButton(Button button, bool inventory = true)
    {
        if (describe is null) { await main.Reload(button); await Render(); return; }
        var spin = RefreshSpin.Start(button);
        button.IsEnabled = false;
        try { await Refresh(inventory: inventory); }
        finally
        {
            if (spin is not null) await spin.Finish();
            button.IsEnabled = true;
        }
    }

    private async Task Refresh(string? message = null, bool isError = false, bool inventory = true)
    {
        if (describe is null)
        {
            await main.Reload();
        }
        else
        {
            if (readingDetails) return;
            readingDetails = true;
            ++renderVersion;
            dismissVariableSearch = null;
            form.Body.Children.Clear();
            SetLoading(true);
            var result = await main.LoadData(() => describe(remoteSiteId));
            if (closed) return;
            readingDetails = false;
            remoteDetails = result.Value;
            detailsError = result.Error;
            remoteSiteId ??= remoteDetails?.Site?.Id;
            message ??= result.Error;
            isError |= result.Error is not null;
            if (inventory) _ = refreshInventory!();
        }
        await Render(message, isError);
    }

    private async Task Render(string? message = null, bool isError = false)
    {
        if (closed || readingDetails) return;
        var render = ++renderVersion;
        dismissVariableSearch = null;
        SetLoading(false);
        var site = describe is not null ? remoteDetails?.Site : siteId is { } id ? main.Site(id) : null;
        var pool = describe is not null && site is null ? remoteDetails?.Pools.SingleOrDefault() :
            poolKey is not null ? main.Pool(poolKey) : null;
        form.Body.Children.Clear();
        if (message is not null) Notice(message, isError);
        if (site is null && pool is null)
        {
            if (describe is null) form.Close();
            else if (detailsError is not null && detailsError != message) Notice(detailsError, true);
            return;
        }
        form.Heading.Text = form.Title = site?.Name ?? pool!.Name;
        if (active == Section.General)
        {
            if (site is not null) await SiteDetails(site, render);
            else PoolDetails(pool!);
        }
        else if (active == Section.Cron && site is not null)
        {
            var jobs = describe is null ? (main.Jobs(site.Id), main.JobsError) :
                await ReadSection(() => (IReadOnlyList<JobInfo>)scheduler!.List().Where(job => job.SiteId == site.Id).ToArray(), render);
            if (!closed && render == renderVersion) Cron(site, jobs.Item1 ?? [], jobs.Item2);
        }
        else if (active == Section.Deployment && site is not null)
            await RenderDeployment(site, render);
        else if (active == Section.Sites && pool is not null)
            PoolSites(pool);
        else
        {
            var name = site?.Pool ?? pool!.Name;
            if (string.IsNullOrEmpty(name)) { Notice(T("Sem application pool associado.")); return; }
            var data = await ReadSection(() => iis.Variables(name), render);
            if (closed || render != renderVersion) return;
            if (data.Error is not null) Notice(data.Error, true);
            else Variables(name, site?.Name, data.Value!);
        }

        void Variables(string name, string? siteName, IReadOnlyList<VariableInfo> entries)
        {
            var count = FindPool(name)?.Sites;
            var title = siteName is null ? T("Variáveis") : name;
            var search = new TextBox { Style = StyleFor("SearchField"), Width = 165, Height = 30,
                Padding = new Thickness(10, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center, Text = variableQuery,
                Visibility = variableSearchOpen ? Visibility.Visible : Visibility.Collapsed };
            AutomationProperties.SetName(search, T("Pesquisar variáveis"));
            var clear = Icon("Pesquisar variáveis", "magnifying-glass", () =>
            {
                variableSearchOpen = !variableSearchOpen;
                search.Visibility = variableSearchOpen ? Visibility.Visible : Visibility.Collapsed;
                if (variableSearchOpen) search.Focus();
                else search.Clear();
            });
            var searchArea = new StackPanel { Orientation = Orientation.Horizontal, Children = { search, clear } };
            searchArea.IsKeyboardFocusWithinChanged += (_, _) =>
            {
                if (!searchArea.IsKeyboardFocusWithin) HideEmptySearch();
            };
            dismissVariableSearch = args =>
            {
                if (args.OriginalSource is DependencyObject source && source != searchArea && !searchArea.IsAncestorOf(source))
                    HideEmptySearch();
            };
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Children = { searchArea } };
            var destinations = main.VariableDestinations(deviceId, siteName, name);
            if (entries.Count > 0 && destinations.Count > 0)
            {
                tools.Children.Add(Icon("Copiar variáveis", "square-2-stack", async () =>
                {
                    var feedback = VariableCopyWindow.Show(main, form, deviceId, name, entries, destinations);
                    if (feedback is not null) await Render(feedback.Message, feedback.IsError);
                }));
            }
            tools.Children.Add(Icon("Nova variável", "plus", async () => await Edit(null)));
            AddSection(title, tools);
            if (siteName is not null && count > 1)
                Notice(Format("Pool partilhado por {0} sites.", count.Value));
            var list = new StackPanel();
            form.Body.Children.Add(list);
            search.TextChanged += (_, _) => { variableQuery = search.Text; Filter(); };
            Filter();

            void HideEmptySearch()
            {
                if (!search.IsVisible || !string.IsNullOrWhiteSpace(search.Text)) return;
                variableSearchOpen = false;
                search.Clear();
                search.Visibility = Visibility.Collapsed;
            }

            void Filter()
            {
                list.Children.Clear();
                var query = variableQuery.Trim();
                foreach (var variable in entries.Where(item => Matches(query, item.Name)))
                    AddRow(variable.Name, "••••••••", Icon("Editar variável", "pencil", async () => await Edit(variable)), list);
                if (list.Children.Count == 0)
                    list.Children.Add(Txt(T(query.Length == 0 ? "Sem variáveis." : "Sem resultados."), 12, "Muted"));
            }

            async Task Edit(VariableInfo? variable)
            {
                if (!Editors.Variable(form, iis, name, variable)) return;
                changedPools.Add(name);
                await Render();
            }
        }
    }

    private async Task<(T? Value, string? Error)> ReadSection<T>(Func<T> read, int render, bool allowLocal = false)
    {
        SetLoading(true, allowLocal);
        try { return await main.LoadData(read); }
        finally { if (!closed && render == renderVersion) SetLoading(false); }
    }

    private void SetLoading(bool visible, bool allowLocal = false)
    {
        if (visible && describe is null && !allowLocal) return;
        if (!visible)
        {
            if (loadingRing is null) return;
            form.BodyViewport.Children.Remove(loadingRing);
            loadingRing = null;
        }
        else if (loadingRing is null)
        {
            loadingRing = new Viewbox
            {
                Width = 22,
                Height = 22,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = ProgressRing("A carregar…", "Muted")
            };
            form.BodyViewport.Children.Add(loadingRing);
        }
    }

    private void BuildTabs(bool hasSite)
    {
        tabs.Style = StyleFor("DetailTabs");
        tabs.Margin = new Thickness(9, 3, 12, 0);
        AddTab(Section.General, "Geral", "adjustments-horizontal");
        AddTab(Section.Variables, "Variáveis", "variable");
        if (hasSite)
        {
            AddTab(Section.Cron, "Cron", "clock");
            AddTab(Section.Deployment, "Publicação automática", "arrow-up-tray");
        }
        else AddTab(Section.Sites, "Sites", "globe-alt");
        tabs.SelectedIndex = 0;
        tabs.SelectionChanged += async (_, e) =>
        {
            if (ReferenceEquals(e.Source, tabs) && tabs.SelectedItem is TabItem { Tag: Section section } && section != active)
            {
                active = section;
                await Render();
                AnimatePage(form.Body);
            }
        };
        form.HeaderBelow.Children.Add(tabs);

        void AddTab(Section section, string label, string icon)
        {
            var tab = new TabItem { Style = StyleFor("DetailTab"), Tag = section };
            var mark = new Hero { NameOfIcon = icon, Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0) };
            var title = Txt(T(label), 12, "Text", true, false);
            mark.SetBinding(Hero.InkProperty, new Binding(nameof(Control.Foreground)) { Source = tab });
            title.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = tab });
            tab.Header = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, title } };
            AutomationProperties.SetName(tab, T(label));
            tabs.Items.Add(tab);
        }
    }

    private async Task SiteDetails(SiteInfo site, int render)
    {
        AddSection("Configuração", Icon("Editar site", "pencil", async () =>
        {
            if (Editors.Site(form, iis, site, Pools, out _, remote: describe is not null)) await Refresh();
        }));
        var folder = ActionButton(site.Directory, null, "InlineLink", async () =>
        {
            var result = await main.LoadData(() => DesktopWindow.PhysicalDirectory(site.Directory));
            if (closed) return;
            if (result.Error is not null) { await Render(result.Error, true); return; }
            try { DesktopWindow.OpenDirectory(result.Value!); }
            catch (Exception error) { await Render(ErrorText(error), true); }
        });
        folder.ToolTip = site.Directory;
        if (site.Directory.Length != 0) AutomationProperties.SetName(folder, Format("Abrir pasta física: {0}", site.Directory));
        AddField("Pasta física", site.Directory, site.Directory.Length == 0 || describe is not null ? null : folder);
        AddField("Application pool", site.Pool);
        AddField("Arranque automático", T(site.AutoStart ? "Sim" : "Não"));
        AddSection("Bindings", Icon("Adicionar binding", "plus", async () => await Binding(site, null)), true);
        var certificates = new List<(BindingInfo Binding, Hero Badge)>();
        foreach (var binding in site.Bindings)
        {
            var edit = Icon("Editar binding", "pencil", async () => await Binding(site, binding));
            edit.IsEnabled = binding.CanEdit;
            var id = binding.Information;
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            if (binding.Protocol == "https")
            {
                var lockIcon = new Hero { NameOfIcon = "lock-closed", Ink = Brush("Muted") };
                var hit = new Border { Child = lockIcon, Width = 28, Background = System.Windows.Media.Brushes.Transparent,
                    ToolTip = T("Certificado HTTPS não verificado") };
                actions.Children.Add(hit);
                certificates.Add((binding, lockIcon));
            }
            actions.Children.Add(edit);
            AddRow(binding.Protocol.ToUpperInvariant(), id, actions);
        }
        AddSection("Operações", null, true);
        var operations = new WrapPanel();
        if (site.State is ServerState.Running or ServerState.Stopped)
            operations.Children.Add(PowerAction(site.State, async button =>
            {
                if (!site.State.Running() || Confirm("Parar site", Format("Parar «{0}»?", site.Name)))
                    await Change(() => iis.SetSiteRunning(site.Id, !site.State.Running()), button);
            }));
        if (FindPool(site.Pool) is { State: ServerState.Running } associatedPool)
            operations.Children.Add(RecycleButton(associatedPool));
        form.Body.Children.Add(operations);
        if (certificates.Count == 0) return;
        var checkedTls = await main.LoadData(() => iis.CheckTls(certificates.Select(item => item.Binding).ToArray()));
        if (closed || render != renderVersion || checkedTls.Value is null) return;
        for (var index = 0; index < certificates.Count; index++)
        {
            var icon = certificates[index].Badge;
            var state = checkedTls.Value[index];
            icon.NameOfIcon = state == TlsState.Invalid ? "lock-open" : "lock-closed";
            icon.Ink = Brush(state == TlsState.Valid ? "Accent" : state == TlsState.Invalid ? "Danger" : "Muted");
            var label = T(state == TlsState.Valid ? "Certificado HTTPS válido neste computador"
                : state == TlsState.Invalid ? "Certificado HTTPS inválido ou em falta" : "Certificado HTTPS não verificado");
            var hit = (Border)icon.Parent;
            hit.ToolTip = label;
            AutomationProperties.SetName(hit, label);
        }
    }

    private async Task RemoveSite(long id)
    {
        SetActionsEnabled(false);
        try
        {
            await main.Reload();
            if (closed) return;
            if (main.Site(id) is not { } site) { await Render(); return; }
            if (main.JobsError is not null) { await Render(main.JobsError, true); return; }
            if (main.Jobs(id).Count > 0) { await Render(T("Remova os crons do site antes de o remover."), true); return; }
            var deployment = await main.LoadData(() => main.DeploymentFor(null).Status(site).GetAwaiter().GetResult());
            if (closed) return;
            if (deployment.Error is not null) { await Render(deployment.Error, true); return; }
            if (deployment.Value?.Plan is not null)
            {
                await Render(T("Remova a publicação automática antes de remover o site."), true);
                return;
            }
            if (Confirm("Remover site", Format("Remover «{0}» do IIS? Os ficheiros e o application pool são mantidos.", site.Name)))
                await Change(() => local!.DeleteSite(id));
        }
        finally { if (!closed) SetActionsEnabled(true); }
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
            operations.Children.Add(RecycleButton(pool));
        if (pool.State is ServerState.Running or ServerState.Stopped)
            operations.Children.Add(PowerAction(pool.State, async button =>
            {
                if (!pool.State.Running() || Confirm("Parar pool", Format("Parar «{0}»? As aplicações deste pool são afetadas.", pool.Name)))
                    await Change(() => iis.SetPoolRunning(pool.Name, !pool.State.Running()), button);
            }));
        if (local is not null)
        {
            var remove = Button("Remover pool", "trash", async () =>
            {
                if (Confirm("Remover pool", Format("Remover «{0}»?", pool.Name)))
                    await Change(() => local.RemovePool(pool.Name));
            }, "DangerButton");
            remove.IsEnabled = pool.Sites == 0;
            if (!remove.IsEnabled)
            {
                remove.ToolTip = T("Este pool tem sites associados.");
                ToolTipService.SetShowOnDisabled(remove, true);
            }
            operations.Children.Add(remove);
        }
        form.Body.Children.Add(operations);
    }

    private void PoolSites(PoolInfo pool)
    {
        AddSection("Sites associados", null);
        if (pool.Sites == 0) Notice(T("Sem sites associados."));
        foreach (var name in pool.AssociatedSites)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(3, 5, 0, 5) };
            row.Children.Add(new Hero { NameOfIcon = "globe-alt", Ink = Brush("Muted"), Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(Txt(name, 12));
            form.Body.Children.Add(row);
        }
    }

    private static Button PowerAction(ServerState state, Action<Button> action)
    {
        var button = ActionButton(T(state.Running() ? "Desligar" : "Ligar"), "power", null, action);
        button.Margin = new Thickness(0, 0, 5, 0);
        return button;
    }

    private Button RecycleButton(PoolInfo pool) => Button("Reciclar", "arrow-path", async () =>
    {
        if (Confirm("Reciclar application pool", Format("Reciclar «{0}»? As aplicações deste pool são afetadas.", pool.Name)))
            await Change(() => iis.RecyclePool(pool.Name) == RecycleOutcome.Idle
                ? T("O pool estava ativo, sem processos para substituir.")
                : T("O IIS confirmou um novo processo."));
    });

    private void Cron(SiteInfo site, IReadOnlyList<JobInfo> jobs, string? error)
    {
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal };
        toolbar.Children.Add(IconButton(T("Atualizar"), "arrow-path", async button =>
        {
            await RefreshFromButton(button, inventory: false);
        }));
        var add = Icon("Novo cron", "plus", async () =>
        {
            if (Editors.HttpJob(form, scheduler!, iis, site, null)) await Refresh(inventory: false);
        });
        add.IsEnabled = error is null;
        toolbar.Children.Add(add);
        AddSection("Pedidos HTTP", toolbar);
        if (error is not null) { Notice(error, true); return; }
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
            var edit = Icon("Editar cron", "pencil", async () =>
            {
                if (Editors.HttpJob(form, scheduler!, iis, site, job)) await Refresh(inventory: false);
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
        await Load(iis.Certificates, list => Editors.Binding(form, iis, site, binding, list, remote: describe is not null));

    private async Task Load<T>(Func<T> read, Func<T, bool> show)
    {
        SetActionsEnabled(false);
        var result = await ReadSection(read, renderVersion);
        if (closed) return;
        SetActionsEnabled(true);
        if (result.Error is not null) { await Render(result.Error, true); return; }
        if (show(result.Value!)) await Refresh();
    }

    private Task Change(Action action, Button? progress = null) => Change(() => { action(); return null; }, progress);

    private async Task Change(Func<string?> action, Button? progress = null)
    {
        SetActionsEnabled(false);
        if (progress is not null) StartProgress(progress);
        else SetLoading(true);
        var operation = main.LoadData(action);
        if (progress is not null) await Task.WhenAll(operation, Task.Delay(320));
        var result = await operation;
        if (closed)
        {
            if (describe is null) await main.Reload();
            else await refreshInventory!();
            if (result.Error is not null && main.IsLoaded) main.Toast(result.Error, true);
            return;
        }
        SetActionsEnabled(true);
        await Refresh(result.Error ?? result.Value, result.Error is not null);
    }

    private void SetActionsEnabled(bool enabled)
    {
        form.Body.IsEnabled = tabs.IsEnabled = enabled;
        if (removeSiteButton is not null) removeSiteButton.IsEnabled = enabled;
        if (refreshButton is not null) refreshButton.IsEnabled = enabled;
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

    private void AddField(string label, string value, FrameworkElement? control = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3), MinHeight = 22 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(133) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Put(grid, Txt(T(label), 12, "Muted"), 0);
        Put(grid, control ?? Txt(string.IsNullOrEmpty(value) ? "–" : value, 12), 1);
        form.Body.Children.Add(grid);
    }

    private void AddRow(string title, string detail, FrameworkElement action, Panel? target = null)
    {
        var border = new Border { Background = Brush("Inset"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 7, 8), Margin = new Thickness(0, 0, 0, 5) };
        var row = new DockPanel { LastChildFill = true };
        action.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        text.Children.Add(Txt(title, 12, "Text", true));
        text.Children.Add(Txt(detail, 11, "Muted"));
        row.Children.Add(text);
        border.Child = row;
        (target ?? form.Body).Children.Add(border);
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

    private static Button Icon(string label, string icon, Action click) => IconButton(T(label), icon, click);
    private bool Confirm(string title, string prompt) => FormWindow.Confirm(form, title, prompt);
}
