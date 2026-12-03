using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace IISRivet;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ContextMenuStrip menu;
    private readonly Icon image;
    private readonly Forms.ToolStripMenuItem open;
    private readonly Forms.ToolStripMenuItem exit;

    internal TrayIcon(Action show, Action close)
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/IISRivet;component/Assets/IISRivet.ico"));
        using (var stream = resource!.Stream)
        using (var loaded = new Icon(stream, 16, 16))
            image = (Icon)loaded.Clone();

        menu = new Forms.ContextMenuStrip();
        open = new Forms.ToolStripMenuItem("", null, (_, _) => show());
        exit = new Forms.ToolStripMenuItem("", null, (_, _) => close());
        menu.Items.Add(open);
        menu.Items.Add(exit);
        UpdateLanguage();
        icon = new Forms.NotifyIcon { Icon = image, Text = "IIS Rivet", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => show();
    }

    internal void UpdateLanguage()
    {
        open.Text = Lang.T("Abrir IIS Rivet");
        exit.Text = Lang.T("Sair");
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
        image.Dispose();
    }
}
