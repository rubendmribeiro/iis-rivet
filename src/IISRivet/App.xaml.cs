using System.Security.Principal;
using System.Windows;

namespace IISRivet;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var demoWithoutIis = e.Args.Contains("--demo-no-iis", StringComparer.Ordinal);
        var demo = demoWithoutIis || e.Args.Contains("--demo", StringComparer.Ordinal);
        if (demo)
        {
            var sample = new DemoService(demoWithoutIis);
            MainWindow = new MainWindow(sample, sample, true);
        }
        else
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                UiPreferences.Load().Apply();
                MessageBox.Show(Lang.T("Abra IISRivet.exe e aceite o pedido de administrador do Windows."),
                    "IIS Rivet", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(1);
                return;
            }
            MainWindow = new MainWindow(new IisService(), new TaskSchedulerService(), false);
        }
        MainWindow.Show();
    }
}
