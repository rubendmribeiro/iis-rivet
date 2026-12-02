using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

namespace IISRivet;

public partial class MainWindow
{
    private bool installingIis;
    private string? installNotice;
    private bool installError;

    private void RenderIisSetup(IisReadiness readiness)
    {
        var content = new StackPanel { MaxWidth = 520, Margin = new Thickness(22, 46, 22, 22) };
        var card = new Border { Style = StyleFor("Card"), Padding = new Thickness(20) };
        content.Children.Add(card);
        IisSetupContent.Content = content;
        var rows = new StackPanel();
        card.Child = rows;

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var settings = IconButton(T("Definições"), "settings-gear", () => Navigate(Page.Settings));
        DockPanel.SetDock(settings, Dock.Right);
        top.Children.Add(settings);
        top.Children.Add(new Border
        {
            Width = 36, Height = 36, Background = Brush("Hover"),
            HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8),
            Child = new Hero { NameOfIcon = "server-stack", Width = 19, Height = 19, Ink = Brush("Text") }
        });
        rows.Children.Add(top);
        rows.Children.Add(Txt(T(readiness.HasWebService ? "Ferramentas de gestão do IIS em falta" : "IIS não detetado"), 19, "Text", true));
        var intro = Txt(T(readiness.HasWebService
            ? "Ative os scripts e ferramentas de gestão do IIS para continuar."
            : "Ative o servidor Web e as ferramentas de gestão para começar."), 12, "Muted");
        intro.Margin = new Thickness(0, 4, 0, 13);
        rows.Children.Add(intro);

        rows.Children.Add(Component("Servidor Web (IIS)", readiness.HasWebService));
        rows.Children.Add(Component("Scripts e ferramentas de gestão do IIS", readiness.HasManagementTools));

        var actions = new WrapPanel { Margin = new Thickness(0, 13, 0, 0) };
        var install = ActionButton(T(readiness.HasWebService ? "Instalar ferramentas" : "Instalar"),
            "arrow-down-tray", "Primary", async () => await InstallIis());
        install.IsEnabled = !installingIis && !loading;
        install.Margin = new Thickness(0, 0, 7, 5);
        actions.Children.Add(install);
        var retry = ActionButton(T("Verificar novamente"), "arrow-path", null, async button => await Refresh(button));
        retry.IsEnabled = !installingIis && !loading;
        retry.Margin = new Thickness(0, 0, 0, 5);
        actions.Children.Add(retry);
        var remote = ActionButton(T("IIS remoto"), "computer-desktop", "QuietButton", ShowRemoteIis);
        remote.Margin = new Thickness(6, 0, 0, 5);
        actions.Children.Add(remote);
        rows.Children.Add(actions);
        if (installingIis)
        {
            rows.Children.Add(Txt(T("A instalar os componentes do IIS…"), 12, "Muted"));
            rows.Children.Add(new ProgressBar
            {
                Height = 3, IsIndeterminate = true, Margin = new Thickness(0, 6, 0, 0),
                Foreground = Brush("Accent"), Background = Brush("Line")
            });
        }
        else if (installNotice is not null)
        {
            var status = Txt(installNotice, 12, installError ? "Danger" : "Alert");
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            rows.Children.Add(status);
        }

        var divider = Line();
        divider.Margin = new Thickness(0, 11, 0, 11);
        rows.Children.Add(divider);
        var advanced = new Expander { Header = T("Instalação manual"), Style = StyleFor("SetupDisclosure") };
        rows.Children.Add(advanced);
        var manual = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        advanced.Content = manual;
        manual.Children.Add(Txt(T("PowerShell como administrador"), 12, "Muted", true));

        var command = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 6, 0, 0) };
        var copy = IconButton(T("Copiar comando"), "clipboard", () =>
        {
            try { Clipboard.SetText(readiness.InstallCommand); Toast(T("Comando copiado.")); }
            catch (Exception error) { Toast(ErrorText(error), true); }
        });
        copy.Margin = new Thickness(5, 0, 0, 0);
        DockPanel.SetDock(copy, Dock.Right);
        command.Children.Add(copy);
        command.Children.Add(new TextBox
        {
            Text = readiness.InstallCommand, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = (FontFamily)FindResource("MonoFont"), FontSize = 11
        });
        manual.Children.Add(command);
        var open = ActionButton(T(readiness.IsServer ? "Abrir Gestor de Servidores" : "Abrir Funcionalidades do Windows"),
            "arrow-up-right", "QuietButton", () =>
            {
                if (demo) return;
                try { readiness.OpenFeatureManager(); }
                catch (Exception error) { Toast(ErrorText(error), true); }
            });
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.IsEnabled = !installingIis;
        manual.Children.Add(open);
    }

    private async Task InstallIis()
    {
        if (installingIis || loading || iisReadiness is not { Ready: false } readiness) return;
        var title = readiness.HasWebService ? "Instalar ferramentas" : "Instalar IIS";
        if (!FormWindow.Confirm(this, title, T(readiness.HasWebService
                ? "O Windows vai instalar as ferramentas de gestão do IIS. Pode ser necessário reiniciar."
                : "O Windows vai ativar o servidor Web e as ferramentas de gestão neste computador. Pode ser necessário reiniciar."),
                readiness.HasWebService ? "Instalar ferramentas" : "Instalar"))
            return;

        installingIis = true;
        installNotice = null;
        installError = false;
        var restartRequired = false;
        RenderPage();
        try
        {
            var outcome = await iis.InstallIis();
            restartRequired = outcome == IisInstallOutcome.RestartRequired;
            installNotice = T(restartRequired
                ? "Reinicie o Windows para concluir a instalação."
                : "O IIS ainda não está disponível. Volte a verificar após a instalação.");
        }
        catch (Exception error)
        {
            installError = true;
            installNotice = ErrorText(error);
        }
        finally
        {
            installingIis = false;
            await Refresh();
            if (iisReadiness?.Ready == true)
            {
                if (installError && installNotice is not null) Toast(installNotice, true);
                else Toast(T(restartRequired ? "Reinicie o Windows para concluir a instalação." : "O IIS está pronto."));
                installNotice = null;
            }
        }
    }

    private static FrameworkElement Component(string name, bool installed)
    {
        var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3), LastChildFill = true };
        var label = Txt(T(installed ? "Instalado" : "Em falta"), 11, installed ? "Accent" : "Alert");
        DockPanel.SetDock(label, Dock.Right);
        line.Children.Add(label);
        line.Children.Add(Txt(T(name), 12));
        return line;
    }
}
