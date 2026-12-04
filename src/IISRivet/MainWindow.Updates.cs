using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace IISRivet;

public partial class MainWindow
{
    private readonly StackPanel updatePanel = new() { Margin = new Thickness(0, 0, 0, 0) };
    private ReleaseUpdate? availableUpdate;
    private bool checkingUpdates;
    private bool downloading;
    private bool checkedUpdates;
    private string? updateError;

    private void OpenUpdates(object sender, RoutedEventArgs e) => Navigate(Page.Settings);

    private void RenderUpdates()
    {
        if (page != Page.Settings) return;
        if (!SettingsContent.Children.Contains(updatePanel)) SettingsContent.Children.Add(updatePanel);
        updatePanel.Children.Clear();
        var card = new Border { Style = StyleFor("Card"), Margin = new Thickness(0, 11, 0, 0) };
        var rows = new StackPanel();
        card.Child = rows;
        updatePanel.Children.Add(card);
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        var check = IconButton(T("Verificar atualizações"), "arrow-path", async button => await CheckUpdates(button));
        check.IsEnabled = !checkingUpdates && !downloading;
        controls.Children.Add(check);
        if (availableUpdate is not null)
        {
            var download = ActionButton(T("Descarregar"), "arrow-down-tray", "Primary", async () => await DownloadUpdate());
            download.Margin = new Thickness(5, 0, 0, 0);
            download.IsEnabled = !checkingUpdates && !downloading;
            controls.Children.Add(download);
        }
        var version = $"{T("Versão instalada")}  {ReleaseUpdates.Installed}";
        rows.Children.Add(SettingRow("Atualizações", version, controls));
        var status = downloading ? T("A descarregar…") : checkingUpdates ? T("A verificar…") :
            updateError ?? (availableUpdate is { } update ? Format("Versão {0} disponível", update.Version)
                : checkedUpdates ? T("Sem atualizações disponíveis.") : null);
        if (status is null) return;
        var text = Txt(status, 12, updateError is not null ? "Danger" : availableUpdate is null ? "Muted" : "Accent");
        text.Margin = new Thickness(13, 0, 13, 10);
        rows.Children.Add(text);
    }

    private async Task CheckUpdates(Button? trigger = null)
    {
        if (checkingUpdates || downloading || demo) return;
        checkingUpdates = true;
        updateError = null;
        var spin = RefreshSpin.Start(trigger);
        if (trigger is not null) trigger.IsEnabled = false;
        else RenderUpdates();
        try
        {
            availableUpdate = await ReleaseUpdates.CheckAsync();
            checkedUpdates = true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.IO.IOException
            or System.IO.InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { updateError = T("Não foi possível verificar as atualizações.") + " " + ErrorText(exception); }
        finally
        {
            if (spin is not null) await spin.Finish();
            checkingUpdates = false;
            CaptionUpdate.Visibility = availableUpdate is null ? Visibility.Collapsed : Visibility.Visible;
            RenderUpdates();
        }
    }

    private async Task DownloadUpdate()
    {
        if (checkingUpdates || downloading || availableUpdate is not { } latest) return;
        var save = new SaveFileDialog { Title = T("Guardar atualização"), FileName = $"IISRivet-{latest.Version}.exe",
            Filter = "IIS Rivet (*.exe)|*.exe", AddExtension = true };
        if (save.ShowDialog(this) != true) return;
        downloading = true;
        updateError = null;
        RenderUpdates();
        try
        {
            await ReleaseUpdates.DownloadAsync(latest, save.FileName);
            Toast(T("Atualização descarregada e verificada."));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
        { updateError = ErrorText(exception); }
        finally { downloading = false; RenderUpdates(); }
    }
}
