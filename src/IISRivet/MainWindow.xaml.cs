using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace IISRivet;

public partial class MainWindow : Window
{
    private enum Page { Sites, Pools, Logs, Settings }
    private readonly IIisService iis;
    private readonly IJobService scheduler;
    private readonly bool demo;
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private UiPreferences preferences;
    private Page page;
    private bool ready;
    private TrayIcon? tray;
    private bool exitRequested;
    private bool loading;
    private bool searchOpen;
    private IisReadiness? iisReadiness;
    private IReadOnlyList<SiteInfo> sites = [];
    private IReadOnlyList<PoolInfo> pools = [];
    private IReadOnlyList<JobInfo> jobs = [];
    private string? sitesError;
    private string? poolsError;
    private string? jobsError;

    internal MainWindow(IIisService iis, IJobService scheduler, bool demo, UiPreferences? initial = null, RemoteIisProfileStore? profileStore = null)
    {
        this.iis = iis;
        this.scheduler = scheduler;
        this.demo = demo;
        githubProjects = new GitHubProjects(demo);
        remoteStore = profileStore ?? (demo ? null : new RemoteIisProfileStore());
        preferences = initial ?? (demo ? new UiPreferences() : UiPreferences.Load());
        preferences.Apply();
        InitializeComponent();
        SourceInitialized += (_, _) => DesktopWindow.RoundMainWindow(this, Frame);
        PreviewMouseDown += (_, args) =>
        {
            if (searchOpen && (args.OriginalSource is not Visual source ||
                (source != SearchBox && !SearchBox.IsAncestorOf(source)))) SetSearch(false);
        };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); Feedback.Visibility = Visibility.Collapsed; };
        if (!demo)
        {
            Application.Current.SessionEnding += OnSessionEnding;
            Closing += (_, args) =>
            {
                if (exitRequested || tray is null) return;
                args.Cancel = true;
                Hide();
            };
        }
        Closed += (_, _) =>
        {
            ready = false;
            Application.Current.SessionEnding -= OnSessionEnding;
            tray?.Dispose();
            toastTimer.Stop();
            logRead?.Cancel();
            remoteLifetime.Cancel();
            remoteLifetime.Dispose();
        };
        DemoBadge.Visibility = demo ? Visibility.Visible : Visibility.Collapsed;
        StateChanged += (_, _) =>
        {
            MaximizeIcon.NameOfIcon = WindowState == WindowState.Maximized ? "square-2-stack" : "stop";
        };
        PreviewKeyDown += (_, key) =>
        {
            if (key.Key == Key.F5 && page != Page.Settings)
            {
                key.Handled = true;
                var button = PageButtons.Children.OfType<Button>().FirstOrDefault();
                if (page == Page.Logs && !IisSetup.IsVisible) _ = RefreshLogs(button);
                else _ = RefreshDashboard(button);
            }
            if (key.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && page != Page.Settings
                && !IisSetup.IsVisible)
            {
                key.Handled = true;
                SetSearch(true);
            }
            if (key.Key == Key.Escape && (searchOpen || FilterText.Text.Length != 0))
            { key.Handled = true; SetSearch(false, clear: true); }
        };
        ready = true;
        RenderPage();
        Loaded += async (_, _) =>
        {
            if (!demo && tray is null)
            {
                try { tray = new TrayIcon(ShowFromTray, ExitFromTray); }
                catch (Exception error) { Toast(ErrorText(error), true); }
            }
            RestoreRemoteIis();
            if (!demo) _ = CheckUpdates();
            await Refresh();
        };
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs args) => exitRequested = true;

    private void ShowFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        var dialog = OwnedWindows.OfType<Window>().LastOrDefault(window => window.IsVisible);
        (dialog ?? this).Activate();
    }

    private void ExitFromTray()
    {
        exitRequested = true;
        Close();
    }

    private Task RefreshDashboard(Button? trigger) => Refresh(trigger, refreshRemote: true);

    private async Task Refresh(Button? trigger = null, bool refreshRemote = false)
    {
        if (!ready || loading || installingIis) return;
        loading = true;
        var spin = RefreshSpin.Start(trigger);
        if (trigger is not null) trigger.IsEnabled = false;
        PageButtons.IsEnabled = false;
        Table.IsEnabled = false;
        var remote = refreshRemote ? RefreshRemoteIis() : Task.CompletedTask;
        try
        {
            var detected = await Read(iis.Readiness);
            iisReadiness = detected.Value;
            if (iisReadiness?.Ready == false)
            {
                sites = [];
                pools = [];
                jobs = [];
                sitesError = poolsError = jobsError = null;
                return;
            }
            var a = Read(iis.Sites);
            var b = Read(iis.Pools);
            var c = Read(scheduler.List);
            await Task.WhenAll(a, b, c);
            (sites, sitesError) = (a.Result.Value ?? [], a.Result.Error);
            (pools, poolsError) = (b.Result.Value ?? [], b.Result.Error);
            (jobs, jobsError) = (c.Result.Value ?? [], c.Result.Error);
        }
        finally
        {
            await remote;
            if (spin is not null) await spin.Finish();
            if (trigger is not null) trigger.IsEnabled = true;
            loading = false;
            PageButtons.IsEnabled = true;
            Table.IsEnabled = true;
            RenderPage();
        }
    }

    private Task<(T? Value, string? Error)> Read<T>(Func<T> read) =>
        demo ? Task.FromResult(TryRead(read)) : Task.Run(() => TryRead(read));

    private static (T? Value, string? Error) TryRead<T>(Func<T> read)
    {
        try { return (read(), null); }
        catch (Exception error) { return (default, ErrorText(error)); }
    }

    private async Task Change(Action action, Button power)
    {
        if (loading) return;
        loading = true;
        StartProgress(power);
        Feedback.Visibility = Visibility.Collapsed;
        PageButtons.IsEnabled = false;
        Table.IsEnabled = false;
        var operation = Read(() => { action(); return true; });
        await Task.WhenAll(operation, Task.Delay(320));
        var result = await operation;
        loading = false;
        PageButtons.IsEnabled = true;
        Table.IsEnabled = true;
        await Refresh();
        if (result.Error is not null) Toast(result.Error, true);
    }

    private void Navigate(Page destination)
    {
        if (page == destination) return;
        if (page == Page.Logs) LeaveLogsPage();
        page = destination;
        Feedback.Visibility = Visibility.Collapsed;
        SetSearch(false, clear: true);
        RenderPage();
        AnimatePage(IisSetup.IsVisible ? IisSetup : PageContent);
    }

    private void RenderPage()
    {
        if (!ready) return;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(preferences.Language);
        DemoLabel.Text = T("Demonstração");
        Label(MinimizeButton, T("Minimizar"));
        Label(MaximizeButton, T("Maximizar ou restaurar"));
        Label(CloseButton, T("Fechar"));
        Label(CaptionUpdate, T("Atualização disponível"));
        Navigation.Children.Clear();
        NavigationBottom.Children.Clear();
        AddNavigation(Navigation, Page.Sites, "Sites", "globe-alt");
        AddNavigation(Navigation, Page.Pools, "Application Pools", "server-stack");
        AddNavigation(Navigation, Page.Logs, "Logs", "command-line");
        AddNavigation(NavigationBottom, Page.Settings, "Definições", "settings-gear");
        PageTitle.Text = page switch
        {
            Page.Sites => T("Sites"), Page.Pools => T("Application Pools"), Page.Logs => T("Logs"), _ => T("Definições")
        };
        var settings = page == Page.Settings;
        var setup = !settings && iisReadiness?.Ready == false && remoteProfile is null;
        var logs = !setup && page == Page.Logs;
        SetupBrand.Visibility = IisSetup.Visibility = setup ? Visibility.Visible : Visibility.Collapsed;
        Sidebar.Visibility = PageContent.Visibility = setup ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Visibility = setup ? Visibility.Collapsed : Visibility.Visible;
        PageToolbar.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        SearchBox.Visibility = settings || setup ? Visibility.Collapsed : Visibility.Visible;
        Table.Visibility = settings || setup || logs ? Visibility.Collapsed : Visibility.Visible;
        Settings.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        LogConsole.Visibility = LogFilters.Visibility = logs ? Visibility.Visible : Visibility.Collapsed;
        PageButtons.Children.Clear();
        if (settings) { RenderSettings(); return; }
        if (setup) { RenderIisSetup(iisReadiness!); return; }

        FilterHint.Text = page switch { Page.Sites => T("Pesquisar sites"), Page.Logs => T("Pesquisar registos"), _ => T("Pesquisar pools") };
        AutomationProperties.SetName(FilterText, FilterHint.Text);
        UpdateSearchIndicator();
        if (logs) { RenderLogsPage(); return; }
        PageButtons.Children.Add(IconButton(T("Atualizar"), "arrow-path", async button => await RefreshDashboard(button)));
        var create = page == Page.Sites
            ? SiteActions()
            : ToolbarIcon(T("Novo pool"), "plus", async () =>
            {
                if (Editors.Pool(this, iis, out _)) await Refresh();
            });
        create.IsEnabled = page == Page.Sites || (iisReadiness?.Ready != false && poolsError is null);
        PageButtons.Children.Add(create);
        RenderRows();
    }

    private Button SiteActions()
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            Style = StyleFor("SiteActionMenu"), Foreground = Brush("Text") };
        var button = IconButton(T("Adicionar"), "plus", _ => menu.IsOpen = true);
        button.Margin = new Thickness(0, 0, 2, 0);
        menu.PlacementTarget = button;
        button.ContextMenu = menu;
        var site = Item("Novo site", "plus", async () =>
        {
            if (Editors.Site(this, iis, null, pools, out _)) await Refresh();
        });
        site.IsEnabled = iisReadiness?.Ready != false && sitesError is null && poolsError is null;
        Item("IIS remoto", "computer-desktop", ShowRemoteIis);
        return button;

        MenuItem Item(string title, string icon, Action action)
        {
            var item = new MenuItem { Header = T(title), Foreground = Brush("Text"),
                Icon = new Hero { NameOfIcon = icon, Ink = Brush("Muted") } };
            AutomationProperties.SetName(item, T(title));
            item.Click += (_, _) => { menu.IsOpen = false; action(); };
            menu.Items.Add(item);
            return item;
        }
    }

    private void AddNavigation(Panel panel, Page destination, string title, string icon)
    {
        var active = destination == page;
        var button = ActionButton(T(title), icon, "Navigation", () => Navigate(destination));
        if (active)
        {
            button.Background = Brush("Hover");
            button.Foreground = Brush("Text");
            AutomationProperties.SetHelpText(button, T("Página atual"));
        }
        panel.Children.Add(button);
    }

    private void RenderRows()
    {
        if (!ready || page is not (Page.Sites or Page.Pools)) return;
        TableRows.Children.Clear();
        var filter = FilterText.Text.Trim();
        var header = RowGrid(page == Page.Sites);
        header.Margin = new Thickness(12, 8, 12, 8);
        var name = Txt(T("Nome"), 11, "Muted", true);
        name.Margin = new Thickness(3, 0, 0, 0);
        Put(header, name, 0);
        if (page == Page.Sites) Put(header, Txt(T("Binding"), 11, "Muted", true), 1);
        Put(header, Txt(T("Estado"), 11, "Muted", true), 2);
        ColumnHead.Content = header;
        if (page == Page.Sites)
        {
            foreach (var site in sites.Where(site => Matches(filter, site.Name, site.Pool)
                         || site.Bindings.Any(binding => Matches(filter, binding.Information))))
            {
                var binding = site.Bindings.FirstOrDefault(item => item.BrowserUrl is not null) ?? site.Bindings.FirstOrDefault();
                var url = binding?.BrowserUrl;
                var endpoint = url?.GetLeftPart(UriPartial.Authority) ?? binding?.Label ?? "–";
                AddRow(site.Name, endpoint, site.State, "globe-alt", async () => await ResourceWindow.Site(this, iis, scheduler, site),
                    () => iis.SetSiteRunning(site.Id, !site.State.Running()),
                    () => Ask(T("Parar site"), Format("Parar «{0}»?", site.Name)), url);
            }
        }
        else
        {
            foreach (var pool in pools.Where(pool => Matches(filter, pool.Name)))
            {
                AddRow(pool.Name, null, pool.State, "server-stack",
                    async () => await ResourceWindow.Pool(this, iis, pool), () => iis.SetPoolRunning(pool.Name, !pool.State.Running()),
                    () => Ask(T("Parar pool"), Format("Parar «{0}»? As aplicações deste pool são afetadas.", pool.Name)));
            }
        }
        AddRemoteRows(filter);
        if (TableRows.Children.Count == 0)
        {
            var text = (page == Page.Sites ? sitesError : poolsError)
                ?? T(filter.Length > 0 ? "Sem resultados." : page == Page.Sites ? "Sem sites configurados." : "Sem application pools.");
            var empty = Txt(text, 13, "Muted");
            empty.Margin = new Thickness(13, 16, 13, 16);
            TableRows.Children.Add(empty);
        }
    }

    private void AddRow(string title, string? value, ServerState state, string icon, Action details, Action power,
        Func<bool> confirmStop, Uri? url = null) => AddResourceRow(title, value, state, icon, details, async button =>
        {
            if (!state.Running() || confirmStop()) await Change(power, button);
        }, url);

    private void AddResourceRow(string title, string? value, ServerState state, string icon, Action details,
        Action<Button>? power, Uri? url = null, string? displayedState = null)
    {
        if (TableRows.Children.Count > 0)
        {
            var divider = Line();
            divider.Margin = new Thickness(10, 0, 10, 0);
            TableRows.Children.Add(divider);
        }
        var grid = RowGrid(value is not null);
        grid.Margin = new Thickness(10, 2, 10, 2);
        var rowName = ActionButton(title, icon, "RowTitle", details);
        rowName.HorizontalContentAlignment = HorizontalAlignment.Left;
        rowName.Foreground = Brush("Text");
        rowName.Padding = new Thickness(5, 0, 7, 0);
        Put(grid, rowName, 0);
        if (value is not null)
        {
            var address = Txt(value, 12, "Muted", false, false);
            address.FontFamily = (FontFamily)FindResource("MonoFont");
            address.Margin = new Thickness(0, 0, 8, 0);
            Put(grid, address, 1);
        }
        var status = new StackPanel { Orientation = Orientation.Horizontal };
        status.Children.Add(StatusDot(state));
        status.Children.Add(Txt(displayedState ?? T(state.Label()), 11, "Muted", false, false));
        Put(grid, status, 2);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (url is not null)
        {
            var open = IconButton(T("Abrir no navegador"), "arrow-up-right", () =>
            {
                try { DesktopWindow.OpenBrowser(url); }
                catch (Exception error) { Toast(ErrorText(error), true); }
            });
            open.ToolTip = url.AbsoluteUri;
            actions.Children.Add(open);
        }
        if (power is not null)
        {
            var toggle = PowerButton(state.Running() ? "Parar" : "Iniciar", power);
            toggle.IsEnabled = state is ServerState.Running or ServerState.Stopped;
            actions.Children.Add(toggle);
        }
        actions.Children.Add(IconButton(T("Gerir"), "ellipsis-horizontal", details));
        Put(grid, actions, 3);
        TableRows.Children.Add(new Border { Style = StyleFor("RowSurface"), Child = grid });
    }

    private void RenderSettings()
    {
        SettingsContent.Children.Clear();
        var card = new Border { Style = StyleFor("Card") };
        var rows = new StackPanel();
        card.Child = rows;
        SettingsContent.Children.Add(card);

        var themes = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (theme, name, icon) in new[] {
                     (Appearance.Dark, "Escuro", "moon"), (Appearance.Oled, "OLED", "circle-stack"), (Appearance.Light, "Claro", "sun") })
        {
            var b = ActionButton(T(name), icon, theme == preferences.Theme ? "Primary" : "QuietButton",
                () => ApplyPreferences(preferences with { Theme = theme }));
            b.Margin = new Thickness(2, 0, 0, 0);
            themes.Children.Add(b);
        }
        rows.Children.Add(SettingRow("Tema", "Aparência da interface", themes));
        var divider = Line();
        divider.Margin = new Thickness(13, 0, 13, 0);
        rows.Children.Add(divider);

        var choices = Lang.Languages.OrderBy(language => language.Name, StringComparer.InvariantCultureIgnoreCase).ToArray();
        var languages = new ComboBox { Width = 166, ItemsSource = choices.Select(language => language.Name),
            SelectedIndex = Array.FindIndex(choices, language => language.Code == preferences.Language) };
        AutomationProperties.SetName(languages, T("Idioma"));
        languages.SelectionChanged += (_, _) =>
        {
            if (languages.SelectedIndex >= 0)
                ApplyPreferences(preferences with { Language = choices[languages.SelectedIndex].Code });
        };
        rows.Children.Add(SettingRow("Idioma", "Idioma da interface", languages));
        RenderGitHubProjects();
        RenderUpdates();
        var repository = new Uri($"https://github.com/{ReleaseUpdates.Repository}");
        var github = ActionButton(T("Repositório no GitHub"), null, "InlineLink", () =>
        {
            try { DesktopWindow.OpenBrowser(repository); }
            catch (Exception error) { Toast(ErrorText(error), true); }
        });
        github.Margin = new Thickness(13, 14, 0, 0);
        github.ToolTip = repository.AbsoluteUri;
        SettingsContent.Children.Add(github);
    }

    private void ApplyPreferences(UiPreferences updated)
    {
        if (preferences == updated) return;
        try { if (!demo) updated.Save(); }
        catch (Exception error) { Toast(ErrorText(error), true); return; }
        preferences = updated;
        preferences.Apply();
        tray?.UpdateLanguage();
        RenderPage();
    }

    private static FrameworkElement SettingRow(string title, string detail, FrameworkElement control)
    {
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(13, 8, 13, 8), MinHeight = 38 };
        DockPanel.SetDock(control, Dock.Right);
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(control);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        text.Children.Add(Txt(T(title), 13, "Text", true));
        text.Children.Add(Txt(T(detail), 11, "Muted"));
        row.Children.Add(text);
        return row;
    }

    internal SiteInfo? Site(long id) => sites.FirstOrDefault(site => site.Id == id);
    internal PoolInfo? Pool(string name) => pools.FirstOrDefault(pool => string.Equals(pool.Name, name, StringComparison.OrdinalIgnoreCase));
    internal IReadOnlyList<PoolInfo> Pools => pools;
    internal IReadOnlyList<JobInfo> Jobs(long site) => jobs.Where(job => job.SiteId == site).ToArray();
    internal string? JobsError => jobsError;
    internal Task Reload(Button? trigger = null) => Refresh(trigger);
    internal Task<(T? Value, string? Error)> LoadData<T>(Func<T> read) => Read(read);

    internal async Task RecycleChangedPools(IEnumerable<string> names)
    {
        PageContent.IsEnabled = false;
        try
        {
            var errors = new List<string>();
            foreach (var name in names)
            {
                var result = await Read(() => iis.RecyclePool(name, skipInactive: true));
                if (result.Error is not null)
                    errors.Add(Format("Variáveis guardadas em «{0}». Falha ao reciclar: {1}", name, result.Error));
            }
            if (errors.Count != 0 && IsLoaded) Toast(string.Join(Environment.NewLine, errors), true);
        }
        finally { PageContent.IsEnabled = true; }
    }

    internal static Button ActionButton(string label, string? icon, string? style, Action action) =>
        ActionButton(label, icon, style, _ => action());

    internal static Button ActionButton(string label, string? icon, string? style, Action<Button> action)
    {
        var button = new Button();
        if (style is not null) button.Style = StyleFor(style);
        AutomationProperties.SetName(button, label);
        if (icon is null)
        {
            var text = Txt(label, 12, "Text", false, false);
            text.ToolTip = null;
            text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = button });
            button.Content = text;
        }
        else
        {
            var content = new DockPanel { LastChildFill = true };
            var glyph = new Hero { NameOfIcon = icon, Margin = new Thickness(0, 0, 7, 0) };
            glyph.SetBinding(Hero.InkProperty, new Binding(nameof(Control.Foreground)) { Source = button });
            DockPanel.SetDock(glyph, Dock.Left);
            content.Children.Add(glyph);
            var text = Txt(label, 12, "Text", false, false);
            text.ToolTip = null;
            text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = button });
            content.Children.Add(text);
            button.Content = content;
        }
        button.Click += (_, _) => action(button);
        return button;
    }

    internal static Button IconButton(string label, string icon, Action action) =>
        IconButton(label, icon, _ => action());

    internal static Button IconButton(string label, string icon, Action<Button> action)
    {
        var button = new Button { Style = StyleFor("IconOnly") };
        Label(button, label);
        button.Click += (_, _) => action(button);
        var glyph = new Hero { NameOfIcon = icon };
        glyph.SetBinding(Hero.InkProperty, new Binding(nameof(Control.Foreground)) { Source = button });
        button.Content = glyph;
        return button;
    }

    private static Button ToolbarIcon(string label, string icon, Action action)
    {
        var button = IconButton(label, icon, action);
        button.Margin = new Thickness(0, 0, 2, 0);
        return button;
    }

    internal static Button PowerButton(string label, Action<Button> action) => IconButton(T(label), "power", action);

    internal static void StartProgress(Button button)
    {
        var content = ProgressRing("A atualizar o estado IIS…", "Text");
        if (button.Content is DockPanel row && row.Children.Count > 0)
        {
            content.Margin = new Thickness(0, 0, 7, 0);
            DockPanel.SetDock(content, Dock.Left);
            row.Children.RemoveAt(0);
            row.Children.Insert(0, content);
        }
        else button.Content = content;
    }

    internal static Grid ProgressRing(string label, string ink)
    {
        var rotation = new RotateTransform();
        var ring = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 7,1 A 6,6 0 1 1 1.8,4"),
            Stroke = Brush(ink), StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = rotation
        };
        var content = new Grid { Width = 14, Height = 14, Children = { ring } };
        AutomationProperties.SetName(content, T(label));
        if (SystemParameters.ClientAreaAnimation)
            rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(680))
            { RepeatBehavior = RepeatBehavior.Forever });
        return content;
    }

    internal static void AnimatePage(FrameworkElement content)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform();
        content.RenderTransform = shift;
        var duration = TimeSpan.FromMilliseconds(170);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5, 0, duration) { EasingFunction = easing });
        content.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, duration) { EasingFunction = easing });
    }

    private void ToggleSearch(object sender, RoutedEventArgs e) => SetSearch(!searchOpen);

    private void SetSearch(bool show, bool clear = false)
    {
        if (clear) FilterText.Clear();
        if (show == searchOpen && !show) return;
        searchOpen = show;
        FilterText.IsTabStop = show;
        FilterText.IsHitTestVisible = show;
        FilterText.Visibility = Visibility.Visible;
        UpdateSearchIndicator();
        var from = SearchBox.ActualWidth;
        SearchBox.BeginAnimation(WidthProperty, null);
        var width = show ? 190 : 30;
        SearchBox.Width = width;
        if (SystemParameters.ClientAreaAnimation)
        {
            var motion = new DoubleAnimation(from, width, TimeSpan.FromMilliseconds(190))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            motion.Completed += (_, _) => { if (!searchOpen) FilterText.Visibility = Visibility.Hidden; };
            SearchBox.BeginAnimation(WidthProperty, motion);
        }
        else if (!show) FilterText.Visibility = Visibility.Hidden;
        if (show)
        {
            FilterText.Focus();
            FilterText.SelectAll();
        }
        else if (clear && FilterText.IsKeyboardFocused) SearchToggle.Focus();
    }

    private void UpdateSearchIndicator()
    {
        var hasFilter = !string.IsNullOrWhiteSpace(FilterText.Text);
        FilterHint.Visibility = searchOpen && FilterText.Text.Length == 0 && !FilterText.IsKeyboardFocusWithin
            ? Visibility.Visible : Visibility.Collapsed;
        ActiveSearchDot.Visibility = !searchOpen && hasFilter ? Visibility.Visible : Visibility.Collapsed;
        Label(SearchToggle, T("Pesquisar"));
        if (hasFilter) SearchToggle.ToolTip = Format("Filtro ativo: {0}", FilterText.Text.Trim());
    }

    private void SearchFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (ready) UpdateSearchIndicator();
    }

    internal static TextBlock Txt(string text, double size = 13, string color = "Text", bool strong = false, bool wrap = true)
    {
        var block = new TextBlock { Text = text, FontSize = size, Foreground = Brush(color),
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        if (strong) block.FontWeight = FontWeights.SemiBold;
        if (!wrap) block.ToolTip = text;
        return block;
    }

    internal static Border Line() => new() { Height = 1, Background = Brush("Line") };
    internal static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);
    internal static Style StyleFor(string name) => (Style)Application.Current.FindResource(name);
    internal static string T(string text) => Lang.T(text);
    internal static string Format(string text, params object[] args) => string.Format(Lang.Culture, T(text), args);
    internal static bool Matches(string query, params string[] strings) => query.Length == 0 ||
        strings.Any(value => Lang.Culture.CompareInfo.IndexOf(value, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    internal static string ErrorText(Exception error)
    {
        if (error is UnauthorizedAccessException)
            return T("O Windows recusou o acesso. Verifique as permissões e a configuração do servidor.");
        return T(string.Join(" ", error.Message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4)));
    }

    private static Grid RowGrid(bool showBinding)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = showBinding ? new GridLength(1, GridUnitType.Star) : new GridLength(0) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(89) });
        return grid;
    }

    internal static void Put(Grid grid, UIElement element, int col)
    {
        Grid.SetColumn(element, col);
        grid.Children.Add(element);
    }

    internal static FrameworkElement StatusDot(ServerState state)
    {
        var color = state switch { ServerState.Running => "Accent", ServerState.Stopped => "Danger",
            ServerState.Unknown => "Muted", _ => "Alert" };
        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Brush(color) };
        var marker = new Border { Width = 21, Height = 21, Background = Brushes.Transparent,
            Child = dot, HorizontalAlignment = HorizontalAlignment.Left };
        var label = T(state.Label());
        marker.ToolTip = label;
        AutomationProperties.SetName(marker, label);
        return marker;
    }

    internal void Toast(string text, bool error = false)
    {
        FeedbackText.Text = text;
        FeedbackText.Foreground = Brush(error ? "Danger" : "Text");
        Feedback.Visibility = Visibility.Visible;
        toastTimer.Stop();
        toastTimer.Start();
    }

    private static void Label(Button button, string name)
    {
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
    }

    private bool Ask(string title, string prompt) => FormWindow.Confirm(this, title, prompt);
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        UpdateSearchIndicator();
        if (page == Page.Logs) RenderLogRows();
        else RenderRows();
    }
    private void MinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void MaximizeWindow(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
