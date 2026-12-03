using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace IISRivet;

public partial class MainWindow
{
    private sealed record LogDevice(Guid? Id, string Host, string Description, bool ShowSeparator = false)
    {
        public bool IsRemote => Id is not null;
    }

    private sealed record LogChoice<T>(LogDevice Device, T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly Brush LogText = new SolidColorBrush(Color.FromRgb(201, 209, 217));
    private static readonly Brush LogMuted = new SolidColorBrush(Color.FromRgb(156, 163, 175));
    private static readonly Brush LogLine = new SolidColorBrush(Color.FromRgb(38, 38, 38));
    private static readonly Brush LogHover = new SolidColorBrush(Color.FromRgb(28, 28, 28));
    private static readonly Brush LogRed = new SolidColorBrush(Color.FromRgb(248, 113, 113));
    private static readonly Brush LogAmber = new SolidColorBrush(Color.FromRgb(251, 191, 119));
    private static readonly Brush LogGreen = new SolidColorBrush(Color.FromRgb(52, 211, 153));

    private sealed record ConsoleRow(IisLogEntry Entry, string Time, string Summary, Brush Ink);
    private LogScope logScope = new();
    private LogSource? logSource;
    private Guid? logServer;
    private IisLogResult? logResult;
    private CancellationTokenSource? logRead;
    private ListBox? logList;
    private TextBlock? logStatus;
    private TextBlock? logNotice;

    private void LeaveLogsPage()
    {
        logRead?.Cancel();
        logRead = null;
        logResult = null;
        logList = null;
        logStatus = logNotice = null;
        LogFilters.Children.Clear();
        LogConsole.Content = null;
    }

    private void RenderLogsPage()
    {
        var refresh = IconButton(T("Atualizar"), "arrow-path", async button => await RefreshLogs(button));
        PageButtons.Children.Add(refresh);

        var filtersChanged = RenderLogFilters();

        var console = new DockPanel { LastChildFill = true };
        console.Resources["Text"] = LogText;
        console.Resources["Muted"] = LogMuted;
        console.Resources["Line"] = LogLine;
        console.Resources["Hover"] = LogHover;
        console.Resources["PrimaryFill"] = LogText;
        console.Resources["PrimaryInk"] = Brushes.Black;
        LogConsole.Content = new Border { Background = Brushes.Black, BorderBrush = LogLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Child = console };

        var header = new DockPanel { Margin = new Thickness(13, 0, 13, 0), LastChildFill = false };
        var heading = new Border { BorderBrush = LogLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
        DockPanel.SetDock(heading, Dock.Top);
        console.Children.Add(heading);
        var tabs = new TabControl { Style = StyleFor("DetailTabs") };
        AddLogTab("Todos", null);
        AddLogTab("HTTP", LogSource.Http);
        AddLogTab("Eventos", LogSource.Events);
        tabs.SelectedIndex = logSource switch { LogSource.Http => 1, LogSource.Events => 2, _ => 0 };
        tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != tabs) return;
            logSource = (tabs.SelectedItem as TabItem)?.Tag as LogSource?;
            RenderLogRows();
        };
        header.Children.Add(tabs);

        var problems = new CheckBox { Content = T("Problemas"), IsChecked = logScope.ProblemsOnly,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0), Foreground = LogMuted };
        problems.Click += async (_, _) =>
        {
            logScope = logScope with { ProblemsOnly = problems.IsChecked == true };
            await RefreshLogs();
        };
        DockPanel.SetDock(problems, Dock.Right);
        header.Children.Add(problems);

        logNotice = ConsoleText("");
        logNotice.Foreground = LogAmber;
        logNotice.Margin = new Thickness(14, 8, 14, 7);
        DockPanel.SetDock(logNotice, Dock.Bottom);
        console.Children.Add(logNotice);
        var listArea = new Grid { Margin = new Thickness(6, 8, 6, 8) };
        console.Children.Add(listArea);
        logList = new ListBox { Style = StyleFor("ConsoleLogList"), FontFamily = (FontFamily)FindResource("MonoFont"),
            ItemTemplate = (DataTemplate)FindResource("ConsoleLogRow") };
        logList.AddHandler(Button.ClickEvent, new RoutedEventHandler((_, args) =>
        {
            if (args.OriginalSource is Button { DataContext: ConsoleRow row }) ShowLog(row.Entry);
        }), handledEventsToo: true);
        listArea.Children.Add(logList);
        logStatus = ConsoleText("");
        logStatus.Margin = new Thickness(8, 5, 8, 0);
        logStatus.VerticalAlignment = VerticalAlignment.Top;
        logStatus.IsHitTestVisible = false;
        AutomationProperties.SetLiveSetting(logStatus, AutomationLiveSetting.Polite);
        listArea.Children.Add(logStatus);
        RenderLogRows();
        if (filtersChanged || (logResult is null && logRead is null)) _ = RefreshLogs();

        void AddLogTab(string label, LogSource? source)
        {
            var tab = new TabItem { Header = ConsoleText(T(label)), Tag = source, Style = StyleFor("DetailTab") };
            AutomationProperties.SetName(tab, T(label));
            tabs.Items.Add(tab);
        }
    }

    private bool RenderLogFilters()
    {
        LogFilters.Children.Clear();
        var localAvailable = iisReadiness?.Ready != false;
        var siteChoices = new List<LogChoice<long?>>();
        var poolChoices = new List<LogChoice<string?>>();
        if (localAvailable)
        {
            var local = new LogDevice(null, Environment.MachineName, T("Computador local"));
            AddChoices(local, sites.Select(site => (site.Id, site.Name)), pools.Select(pool => pool.Name));
        }
        if (remoteProfile is { } profile)
        {
            var remote = new LogDevice(profile.Id, profile.Endpoint.Host, T("IIS remoto"), ShowSeparator: localAvailable);
            AddChoices(remote, profile.Inventory.Sites.Where(site => site.Id is > 0).Select(site => (site.Id!.Value, site.Name)),
                profile.Inventory.Pools.Select(pool => pool.Name));
        }
        if (siteChoices.Count == 0) return false;

        var oldServer = logServer;
        var oldScope = logScope;
        if (!siteChoices.Any(choice => choice.Device.Id == logServer))
        {
            logServer = siteChoices[0].Device.Id;
            logScope = new LogScope(ProblemsOnly: logScope.ProblemsOnly);
        }

        var siteFilter = LogFilter(siteChoices, "Filtrar por site");
        var poolFilter = LogFilter(poolChoices, "Filtrar por pool");
        SelectFilters();
        LogFilters.Children.Add(siteFilter);
        LogFilters.Children.Add(poolFilter);

        var syncing = false;
        siteFilter.SelectionChanged += async (_, _) =>
        {
            if (!syncing && siteFilter.SelectedItem is LogChoice<long?> choice)
                await Apply(choice.Device.Id, scope => scope with { SiteId = choice.Value });
        };
        poolFilter.SelectionChanged += async (_, _) =>
        {
            if (!syncing && poolFilter.SelectedItem is LogChoice<string?> choice)
                await Apply(choice.Device.Id, scope => scope with { Pool = choice.Value });
        };
        return oldServer != logServer || oldScope != logScope;

        void AddChoices(LogDevice device, IEnumerable<(long Id, string Name)> deviceSites, IEnumerable<string> devicePools)
        {
            siteChoices.Add(new(device, null, T("Todos os sites")));
            siteChoices.AddRange(deviceSites.DistinctBy(site => site.Id).OrderBy(site => site.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(site => new LogChoice<long?>(device, site.Id, site.Name)));
            poolChoices.Add(new(device, null, T("Todos os pools")));
            poolChoices.AddRange(devicePools.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)
                .Select(pool => new LogChoice<string?>(device, pool, pool)));
        }

        void SelectFilters()
        {
            var selectedSite = FindChoice(siteChoices, logServer, logScope.SiteId);
            var selectedPool = FindChoice(poolChoices, logServer, logScope.Pool);
            logScope = logScope with { SiteId = selectedSite.Value, Pool = selectedPool.Value };
            siteFilter.SelectedItem = selectedSite;
            poolFilter.SelectedItem = selectedPool;
            foreach (var filter in new[] { siteFilter, poolFilter })
            {
                filter.ToolTip = $"{AutomationProperties.GetName(filter)} · {selectedSite.Device.Host}";
                AutomationProperties.SetHelpText(filter, selectedSite.Device.Host);
            }
        }

        async Task Apply(Guid? server, Func<LogScope, LogScope> update)
        {
            if (server != logServer)
            {
                logServer = server;
                logScope = new LogScope(ProblemsOnly: logScope.ProblemsOnly);
            }
            logScope = update(logScope);
            syncing = true;
            try { SelectFilters(); }
            finally { syncing = false; }
            await RefreshLogs();
        }
    }

    private static LogChoice<T> FindChoice<T>(IEnumerable<LogChoice<T>> choices, Guid? server, T value) =>
        choices.FirstOrDefault(choice => choice.Device.Id == server && EqualityComparer<T>.Default.Equals(choice.Value, value))
        ?? choices.First(choice => choice.Device.Id == server);

    private static ComboBox LogFilter<T>(List<LogChoice<T>> choices, string title)
    {
        var view = new ListCollectionView(choices);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LogChoice<T>.Device)));
        var filter = new ComboBox { Style = StyleFor("LogFilter"), ItemsSource = view };
        filter.GroupStyle.Add((GroupStyle)Application.Current.FindResource("LogDeviceGroup"));
        AutomationProperties.SetName(filter, Lang.T(title));
        return filter;
    }

    private async Task RefreshLogs(Button? trigger = null)
    {
        if (trigger is not null && logRead is not null) return;
        logRead?.Cancel();
        using var request = new CancellationTokenSource();
        logRead = request;
        logResult = null;
        RenderLogRows();
        var spin = RefreshSpin.Start(trigger);
        if (trigger is not null) trigger.IsEnabled = false;
        var scope = logScope;
        IisLogResult? result = null;
        var profile = remoteProfile?.Id == logServer ? remoteProfile : null;
        try
        {
            result = await Task.Run(() => profile is null ? iis.Logs(scope, request.Token) :
                demo ? remoteDemo?.Logs(scope, request.Token) ?? new IisLogResult([], [remoteError ?? T("IIS remoto indisponível")]) :
                new RemoteIisService(profile, request.Token, remoteStore).Logs(scope), request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) { result = new([], [ErrorText(error)]); }
        finally
        {
            if (spin is not null) await spin.Finish();
            if (trigger is not null) trigger.IsEnabled = true;
            if (ReferenceEquals(logRead, request))
            {
                logRead = null;
                if (!request.IsCancellationRequested && page == Page.Logs)
                {
                    logResult = result;
                    RenderLogRows();
                }
            }
        }
    }

    private void RenderLogRows()
    {
        if (logList is null || logStatus is null || logNotice is null) return;
        var query = FilterText.Text.Trim();
        var rows = logResult?.Entries.Where(entry => (logSource is null || logSource == entry.Source) &&
                Matches(query, entry.Message, entry.Details, entry.Site ?? "", entry.Pool ?? "", entry.Code, entry.Origin))
            .Select(entry => new ConsoleRow(entry, entry.When.ToLocalTime().ToString("HH:mm:ss", Lang.Culture),
                LogSummary(entry), entry.Level switch { LogLevel.Error => LogRed, LogLevel.Warning => LogAmber,
                    LogLevel.Success => LogGreen, _ => LogText })).ToArray() ?? [];
        logList.ItemsSource = rows;
        logStatus.Text = logRead is not null ? T("A ler registos…") : T("Sem registos para mostrar.");
        logStatus.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        logNotice.Text = logResult is null ? "" : string.Join(Environment.NewLine, logResult.Notices);
        logNotice.Visibility = logNotice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string LogSummary(IisLogEntry entry)
    {
        var context = entry.Source == LogSource.Events ? entry.Pool ?? entry.Site ?? entry.Origin : entry.Site ?? entry.Pool;
        var lineEnd = entry.Message.AsSpan().IndexOfAny('\r', '\n');
        var message = lineEnd < 0 ? entry.Message : entry.Message[..lineEnd];
        return string.IsNullOrEmpty(context) ? message : $"[{context}] {message}";
    }

    private TextBlock ConsoleText(string value) => new() { Text = value, FontSize = 12, Foreground = LogMuted,
        FontFamily = (FontFamily)FindResource("MonoFont"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    private void ShowLog(IisLogEntry entry)
    {
        var form = new FormWindow(this, "Detalhes do registo", cancel: "Fechar", width: 580, drawer: true);
        var metadata = new List<string>
        {
            $"{T("Data e hora")}: {entry.When.ToLocalTime().ToString("G", Lang.Culture)}",
            $"{T("Origem")}: {entry.Origin}",
            $"{T("Código")}: {entry.Code}"
        };
        if (entry.Site is not null) metadata.Add($"Site: {entry.Site}");
        if (entry.Pool is not null) metadata.Add($"{T("Application pool")}: {entry.Pool}");
        var text = string.Join(Environment.NewLine, metadata) + Environment.NewLine + Environment.NewLine
            + (string.IsNullOrEmpty(entry.Details) ? entry.Message : entry.Details);
        var feedback = Txt("", 12, "Muted");
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        form.Body.Children.Add(feedback);
        var details = new TextBox { IsReadOnly = true, Text = text, TextWrapping = TextWrapping.Wrap,
            FontFamily = (FontFamily)FindResource("MonoFont"), FontSize = 12, VerticalContentAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(details, T("Detalhes do registo"));
        form.Body.Children.Add(details);
        form.FooterButton("Copiar registo", "QuietButton", () =>
        {
            try { Clipboard.SetText(text); feedback.Text = T("Registo copiado."); }
            catch (Exception error) { feedback.Text = ErrorText(error); }
        }, "clipboard", leading: true);
        form.ShowDialog();
    }
}
