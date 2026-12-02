using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IISRivet;

public partial class MainWindow
{
    private void RenderIisSetup(IisReadiness readiness)
    {
        var content = new StackPanel { MaxWidth = 540, Margin = new Thickness(12, 45, 12, 18) };
        var card = new Border { Style = StyleFor("Card"), Padding = new Thickness(20) };
        content.Children.Add(card);
        IisSetupContent.Content = content;
        var rows = new StackPanel();
        card.Child = rows;

        rows.Children.Add(new Border
        {
            Width = 36, Height = 36, Background = Brush("Hover"),
            HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 12),
            Child = new Hero { NameOfIcon = "server-stack", Width = 19, Height = 19, Ink = Brush("Text") }
        });
        rows.Children.Add(Txt(T(readiness.HasWebService ? "Ferramentas de gestão do IIS em falta" : "IIS não detetado"), 19, "Text", true));
        var intro = Txt(T(readiness.HasWebService
            ? "Ative os scripts e ferramentas de gestão do IIS para continuar."
            : "Ative o servidor Web e as ferramentas de gestão para começar."), 12, "Muted");
        intro.Margin = new Thickness(0, 4, 0, 13);
        rows.Children.Add(intro);

        rows.Children.Add(Component("Servidor Web (IIS)", readiness.HasWebService));
        rows.Children.Add(Component("Scripts e ferramentas de gestão do IIS", readiness.HasManagementTools));

        var actions = new WrapPanel { Margin = new Thickness(0, 13, 0, 0) };
        var open = ActionButton(T(readiness.IsServer ? "Abrir Gestor de Servidores" : "Abrir Funcionalidades do Windows"),
            "arrow-top-right-on-square", "Primary", () =>
            {
                if (demo) return;
                try { readiness.OpenFeatureManager(); }
                catch (Exception error) { Toast(ErrorText(error), true); }
            });
        open.Margin = new Thickness(0, 0, 7, 5);
        actions.Children.Add(open);
        var retry = ActionButton(T("Verificar novamente"), "arrow-path", null, async () => await Refresh());
        retry.Margin = new Thickness(0, 0, 0, 5);
        actions.Children.Add(retry);
        rows.Children.Add(actions);

        var divider = Line();
        divider.Margin = new Thickness(0, 11, 0, 11);
        rows.Children.Add(divider);
        rows.Children.Add(Txt(T("PowerShell como administrador"), 12, "Muted", true));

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
        rows.Children.Add(command);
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
