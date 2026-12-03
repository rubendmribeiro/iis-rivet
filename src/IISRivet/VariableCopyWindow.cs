using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace IISRivet;

internal sealed record VariableDestination(Guid? DeviceId, string Device, long? SiteId, string Site, IIisConfiguration Service)
{
    public string Label => $"{Site} · {Device}";
    public override string ToString() => Label;
}

internal sealed record VariableCopyFeedback(string Message, bool IsError = false);

internal static class VariableCopyWindow
{
    internal static VariableCopyFeedback? Show(MainWindow main, Window owner, Guid? sourceDevice, string sourcePool,
        IReadOnlyList<VariableInfo> entries, IReadOnlyList<VariableDestination> destinations)
    {
        var form = new FormWindow(owner, "Copiar variáveis", sourcePool, width: 478);
        var selector = form.Choice("Site de destino", destinations, -1, nameof(VariableDestination.Label));
        var targetLine = MainWindow.Txt("", 12, "Muted");
        targetLine.Margin = new Thickness(0, 0, 0, 8);
        targetLine.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(targetLine, AutomationLiveSetting.Polite);
        var busy = MainWindow.ProgressRing("A carregar…", "Muted");
        busy.Visibility = Visibility.Collapsed;
        busy.HorizontalAlignment = HorizontalAlignment.Left;
        busy.Margin = new Thickness(0, 0, 0, 8);
        form.Body.Children.Add(busy);
        form.Body.Children.Add(targetLine);

        var rows = new StackPanel();
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var checks = new List<CheckBox>();
        var caption = new DockPanel { Margin = new Thickness(0, 3, 0, 5), LastChildFill = true };
        var selectAll = MainWindow.ActionButton(Lang.T("Selecionar todas"), null, "QuietButton", ToggleAll);
        DockPanel.SetDock(selectAll, Dock.Right);
        caption.Children.Add(selectAll);
        var heading = MainWindow.Txt(Lang.T("Variáveis a copiar"), 12, "Text", true);
        heading.VerticalAlignment = VerticalAlignment.Center;
        caption.Children.Add(heading);
        form.Body.Children.Add(caption);
        form.Body.Children.Add(new Border
        {
            Background = MainWindow.Brush("Inset"), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 6, 4),
            Child = new ScrollViewer { MaxHeight = 208, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = rows }
        });
        var overwrite = form.Check("Substituir variáveis com o mesmo nome", false);
        form.Hint("O pool de destino é reciclado após a cópia, se houver alterações e estiver em execução.");

        VariableCopyTarget? target = null;
        VariableCopyFeedback? feedback = null;
        var readVersion = 0;
        var closed = false;
        form.Closed += (_, _) => closed = true;
        var copy = form.FooterButton("Copiar", "Primary", async () =>
        {
            busy.Visibility = Visibility.Visible;
            await form.Execute(Prepare);
            if (!closed) busy.Visibility = Visibility.Collapsed;
        });
        copy.IsDefault = true;
        copy.IsEnabled = false;
        foreach (var item in entries)
        {
            var label = MainWindow.Txt(item.Name, 12, "Text", false, false);
            var check = new CheckBox { Content = label, MinHeight = 29 };
            AutomationProperties.SetName(check, item.Name);
            check.Checked += (_, _) => { selected.Add(item.Name); UpdateSelection(); };
            check.Unchecked += (_, _) => { selected.Remove(item.Name); UpdateSelection(); };
            rows.Children.Add(check);
            checks.Add(check);
        }

        selector.SelectionChanged += async (_, _) =>
        {
            var version = ++readVersion;
            target = null;
            busy.Visibility = Visibility.Collapsed;
            targetLine.Visibility = Visibility.Collapsed;
            UpdateSelection();
            if (selector.SelectedItem is not VariableDestination destination) return;
            busy.Visibility = Visibility.Visible;
            var result = await main.LoadData(() => destination.Service.ReadVariableCopyTarget(destination.SiteId, destination.Site));
            if (closed || version != readVersion) return;
            busy.Visibility = Visibility.Collapsed;
            targetLine.Visibility = Visibility.Visible;
            if (result.Error is not null)
            {
                targetLine.Text = result.Error;
                targetLine.Foreground = MainWindow.Brush("Danger");
                return;
            }
            var resolved = result.Value!;
            if (sourceDevice == destination.DeviceId && string.Equals(sourcePool, resolved.Pool, StringComparison.OrdinalIgnoreCase))
            {
                targetLine.Text = Lang.T("O site selecionado usa o mesmo pool de origem.");
                targetLine.Foreground = MainWindow.Brush("Alert");
                return;
            }

            target = resolved;
            targetLine.Foreground = MainWindow.Brush("Muted");
            targetLine.Text = MainWindow.Format("Pool de destino · {0}", target.Pool);
            if (target.PoolSites > 1)
                targetLine.Text += Environment.NewLine + MainWindow.Format("Pool partilhado por {0} sites.", target.PoolSites);
            UpdateSelection();
        };

        return form.ShowDialog() == true ? feedback : null;

        void ToggleAll()
        {
            var select = selected.Count != checks.Count;
            foreach (var check in checks) check.IsChecked = select;
        }

        void UpdateSelection()
        {
            copy.IsEnabled = target is not null && selected.Count > 0;
            var label = Lang.T(selected.Count == checks.Count ? "Limpar seleção" : "Selecionar todas");
            AutomationProperties.SetName(selectAll, label);
            ((TextBlock)selectAll.Content).Text = label;
        }

        Action Prepare()
        {
            if (target is not { } chosen || selector.SelectedItem is not VariableDestination destination)
                throw new InvalidOperationException("Selecione um site de destino.");
            var variables = entries.Where(item => selected.Contains(item.Name)).ToArray();
            var replace = overwrite.IsChecked == true;
            return () =>
            {
                var result = destination.Service.CopyVariables(chosen, variables, replace);
                var message = MainWindow.Format("{0} adicionadas, {1} substituídas e {2} mantidas em «{3}».",
                    result.Added, result.Replaced, result.Kept, chosen.Pool);
                if (result.Changed)
                {
                    try
                    {
                        var recycled = destination.Service.RecyclePool(chosen.Pool, skipInactive: true);
                        if (recycled == RecycleOutcome.Replaced)
                            message += " " + Lang.T("Pool de destino reciclado.");
                        else if (recycled == RecycleOutcome.Idle)
                            message += " " + Lang.T("O pool estava ativo, sem processos para substituir.");
                    }
                    catch (Exception error)
                    {
                        feedback = new VariableCopyFeedback(message + Environment.NewLine +
                            MainWindow.Format("Variáveis guardadas em «{0}». Falha ao reciclar: {1}", chosen.Pool, MainWindow.ErrorText(error)), true);
                        return;
                    }
                }
                feedback = new VariableCopyFeedback(message);
            };
        }
    }
}
