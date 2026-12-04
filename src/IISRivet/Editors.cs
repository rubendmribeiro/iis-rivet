using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace IISRivet;

internal static class Editors
{
    private sealed record Choice<T>(T Value, string Label);

    public static bool Site(Window owner, IIisConfiguration iis, SiteInfo? site, IReadOnlyList<PoolInfo> pools, out string name,
        bool remote = false)
    {
        var creating = site is null;
        var form = new FormWindow(owner, creating ? "Novo site" : "Editar site",
            creating ? null : "Altere a aplicação raiz deste site.", width: 440, drawer: true);
        var siteName = form.TextField("Nome do site", site?.Name ?? "");
        var directory = remote ? form.TextField("Pasta física", site?.Directory ?? "") : BrowseFolder(form, "Pasta física", site?.Directory ?? "");
        var options = pools.Select(pool => new Choice<string>(pool.Name, pool.Name)).ToList();
        if (creating) options.Insert(0, new Choice<string>("", Lang.T("Criar pool dedicado com o nome do site")));
        else if (!options.Any(option => option.Value == site!.Pool))
            options.Insert(0, new Choice<string>(site!.Pool, site.Pool.Length == 0 ? Lang.T("(Pool atual)") : site.Pool));
        var selected = creating ? 0 : options.FindIndex(option => option.Value == site!.Pool);
        var poolChoice = form.Choice("Application pool", options, selected, "Label");
        var autoStart = form.Check("Iniciar automaticamente com o IIS", site?.AutoStart ?? true);
        var address = creating ? form.TextField("Endereço IP", "*") : null;
        var port = creating ? form.TextField("Porta HTTP", "80") : null;
        var host = creating ? form.TextField("Hostname (opcional)") : null;
        var savedName = "";
        form.Submit(creating ? "Criar site" : "Guardar", () =>
        {
            var choice = (Choice<string>?)poolChoice.SelectedItem ?? throw new InvalidOperationException("Selecione um application pool.");
            var binding = creating ? Rules.Binding("http", address!.Text, port!.Text, host!.Text) : null;
            var path = remote ? directory.Text.Trim().Trim('"') : Rules.DirectoryPath(directory.Text);
            var input = new SiteInput(Rules.Name(siteName.Text), path, choice.Value,
                autoStart.IsChecked == true, binding);
            savedName = input.Name;
            return () => iis.SaveSite(site?.Id, input);
        });
        var saved = form.ShowDialog() == true;
        name = savedName;
        return saved;
    }

    public static bool Pool(Window owner, IIisService iis, out string name)
    {
        var form = new FormWindow(owner, "Novo application pool", "O pool usa a identidade ApplicationPoolIdentity.");
        var poolName = form.TextField("Nome do application pool");
        var runtime = form.Choice("Runtime", new[] { Lang.T("Sem código gerido (ASP.NET Core e outros)"), ".NET CLR v4.0" }, 0);
        var savedName = "";
        form.Submit("Criar pool", () =>
        {
            savedName = Rules.Name(poolName.Text);
            var managed = runtime.SelectedIndex == 1;
            return () => iis.AddPool(savedName, managed);
        });
        var saved = form.ShowDialog() == true;
        name = savedName;
        return saved;
    }

    public static bool Binding(Window owner, IIisConfiguration iis, SiteInfo site, BindingInfo? previous,
        IReadOnlyList<CertificateInfo> certificates, bool remote = false)
    {
        var form = new FormWindow(owner, previous is null ? "Adicionar binding" : "Editar binding", site.Name);
        var protocol = form.Choice("Protocolo", new[] { "HTTP", "HTTPS" }, previous?.Protocol == "https" ? 1 : 0);
        var address = form.TextField("Endereço IP (* para todos)", previous?.Address ?? "*");
        var port = form.TextField("Porta", previous?.Port.ToString(CultureInfo.InvariantCulture) ?? "80");
        var host = form.TextField("Hostname (obrigatório com SNI)", previous?.Host ?? "");
        var selection = certificates.ToList();
        var current = previous?.Certificate;
        var certificateIndex = current is null ? -1 : selection.FindIndex(item => item.Store == current.Store
            && item.Hash.SequenceEqual(current.Hash));
        if (current is not null && certificateIndex < 0)
        {
            selection.Insert(0, current);
            certificateIndex = 0;
        }
        var certificate = form.Choice(remote ? "Certificado do servidor remoto" : "Certificado do computador local", selection, certificateIndex, "Label");
        var certificateGroup = (FrameworkElement)certificate.Parent;
        var sni = form.Check("Usar SNI (Server Name Indication)", previous?.SslFlags == 1);
        var noCertificates = MainWindow.Txt(Lang.T("Nenhum certificado com chave privada disponível nos repositórios Personal ou Web Hosting."), 12, "Alert");
        form.Body.Children.Add(noCertificates);
        void SetTlsVisibility()
        {
            var https = protocol.SelectedIndex == 1;
            certificateGroup.Visibility = sni.Visibility = https ? Visibility.Visible : Visibility.Collapsed;
            noCertificates.Visibility = https && selection.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        protocol.SelectionChanged += (_, _) =>
        {
            if (protocol.SelectedIndex == 1 && port.Text == "80") port.Text = "443";
            else if (protocol.SelectedIndex == 0 && port.Text == "443") port.Text = "80";
            SetTlsVisibility();
        };
        SetTlsVisibility();
        if (previous is not null && site.Bindings.Count > 1)
            form.FooterButton("Remover binding", "DangerButton", async () =>
            {
                if (FormWindow.Confirm(form, "Remover binding", MainWindow.Format("Remover «{0}» de «{1}»?", previous.Label, site.Name)))
                    await form.Execute(() => () => iis.SaveBinding(site.Id, previous, null));
            });
        form.Submit("Guardar binding", () =>
        {
            var https = protocol.SelectedIndex == 1;
            var input = Rules.Binding(https ? "https" : "http", address.Text, port.Text, host.Text,
                https && sni.IsChecked == true, https ? (CertificateInfo?)certificate.SelectedItem : null);
            return () => iis.SaveBinding(site.Id, previous, input);
        });
        return form.ShowDialog() == true;
    }

    public static bool Variable(Window owner, IIisConfiguration iis, string pool, VariableInfo? previous)
    {
        var changed = false;
        var editor = new FormWindow(owner, previous is null ? "Nova variável" : "Editar variável", pool);
        var key = editor.TextField("Nome", previous?.Name ?? "");
        var value = new PasswordBox { Password = previous?.Value ?? "" };
        var clear = new TextBox { Visibility = Visibility.Collapsed };
        var values = new Grid { Children = { value, clear } };
        editor.FieldGroup("Valor", values, value);
        var reveal = editor.Check("Mostrar valor", false);
        reveal.Checked += (_, _) =>
        {
            clear.Text = value.Password;
            value.Visibility = Visibility.Collapsed;
            clear.Visibility = Visibility.Visible;
        };
        reveal.Unchecked += (_, _) =>
        {
            value.Password = clear.Text;
            clear.Clear();
            clear.Visibility = Visibility.Collapsed;
            value.Visibility = Visibility.Visible;
        };
        if (previous is not null)
            editor.FooterButton("Remover variável", "DangerButton", async () =>
            {
                if (FormWindow.Confirm(editor, "Remover variável", MainWindow.Format("Remover «{0}» de «{1}»?", previous.Name, pool)))
                    await editor.Execute(() => () => Save(null));
            });
        editor.Submit("Guardar variável", () =>
        {
            var input = Rules.Variable(key.Text, reveal.IsChecked == true ? clear.Text : value.Password);
            return () => Save(input);
        });
        return editor.ShowDialog() == true && changed;

        void Save(VariableInfo? input)
        {
            if (input == previous) return;
            iis.SaveVariable(pool, previous, input);
            changed = true;
        }
    }

    public static bool Recycling(Window owner, IIisConfiguration iis, PoolInfo pool, RecycleSettings current)
    {
        var form = new FormWindow(owner, "Reciclagem automática", pool.Name, width: 470, drawer: true);
        var originalMinutes = current.Interval.TotalMinutes.ToString("0.########", CultureInfo.InvariantCulture);
        var interval = form.TextField("Intervalo em minutos (0 desativa a reciclagem por intervalo)", originalMinutes);
        var originalTimes = string.Join(", ", current.Times.Select(time => time.ToString(@"hh\:mm\:ss")));
        var hours = form.TextField("Horas fixas diárias, separadas por vírgula", originalTimes);
        form.Hint("Exemplo: 03:00, 15:30. Deixe vazio para desativar as horas fixas. Os limites de memória e pedidos mantêm-se.");
        form.Submit("Guardar reciclagem", () =>
        {
            var duration = current.Interval;
            if (interval.Text.Trim() != originalMinutes)
            {
                if (!int.TryParse(interval.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
                    || minutes is < 0 or > 432000)
                    throw new InvalidOperationException("Indique um número inteiro de 0 a 432000 minutos.");
                duration = TimeSpan.FromMinutes(minutes);
            }
            var times = hours.Text == originalTimes ? current.Times : hours.Text
                .Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(value =>
                {
                    if (!TimeOnly.TryParseExact(value, ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"], CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out var time))
                        throw new InvalidOperationException("Use HH:mm para as horas fixas, por exemplo 03:00, 15:30.");
                    return time.ToTimeSpan();
                }).Distinct().Order().ToArray();
            return () => iis.SaveRecycling(pool.Name, new RecycleSettings(duration, times));
        });
        return form.ShowDialog() == true;
    }

    public static bool HttpJob(Window owner, IJobService scheduler, IIisConfiguration iis, SiteInfo site, JobInfo? job)
    {
        var input = job?.Input;
        var form = new FormWindow(owner, input is null ? "Novo cron" : "Editar cron", site.Name);
        var name = form.TextField("Nome", input?.Name ?? "");
        var url = form.TextField("URL", input?.Http?.Url ?? DefaultJobUrl(site));
        var method = form.Choice("Método", new[] { "GET", "POST" }, input?.Http?.Method == "POST" ? 1 : 0);
        var frequency = form.Choice("Frequência", new[] { Lang.T("Todos os dias"), Lang.T("Todas as semanas"), Lang.T("Intervalo em minutos") },
            (int)(input?.Frequency ?? JobFrequency.Interval));
        var time = form.TextField("Hora local (HH:mm)", input is null ? "03:00" : $"{input.Time:HH:mm}");
        var days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
            DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
        var day = form.Choice("Dia da semana", days.Select(Rules.Day).ToArray(), Array.IndexOf(days, input?.Day ?? DayOfWeek.Monday));
        var minutes = form.TextField("Intervalo (1 a 1440 minutos)", input?.Minutes > 0
            ? input.Minutes.ToString(CultureInfo.InvariantCulture) : "5");
        var account = form.Choice("Executar como", new[] { Lang.T("Serviço Local (sem sessão)"), Lang.T("Utilizador atual (com sessão iniciada)") },
            (int)(input?.Account ?? JobAccount.LocalService));
        var authentication = form.Check("Usar token de variável de máquina", input?.Http?.Header.Length > 0);
        var header = form.TextField("Cabeçalho HTTP", input?.Http?.Header ?? "");
        var variable = form.TextField("Variável de ambiente de máquina", input?.Http?.EnvironmentVariable ?? "");
        var generate = form.Check("Gerar um token novo ao guardar", false);
        var poolVariable = form.TextField("Copiar para a variável do pool (opcional)", "");

        void FrequencyChanged()
        {
            ((FrameworkElement)time.Parent).Visibility = frequency.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)day.Parent).Visibility = frequency.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            ((FrameworkElement)minutes.Parent).Visibility = frequency.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        }

        void AuthenticationChanged()
        {
            var visible = authentication.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ((FrameworkElement)header.Parent).Visibility = ((FrameworkElement)variable.Parent).Visibility = visible;
            generate.Visibility = visible;
            ((FrameworkElement)poolVariable.Parent).Visibility = authentication.IsChecked == true && generate.IsChecked == true
                ? Visibility.Visible : Visibility.Collapsed;
        }

        frequency.SelectionChanged += (_, _) => FrequencyChanged();
        authentication.Checked += (_, _) => AuthenticationChanged();
        authentication.Unchecked += (_, _) => AuthenticationChanged();
        generate.Checked += (_, _) => AuthenticationChanged();
        generate.Unchecked += (_, _) => AuthenticationChanged();
        FrequencyChanged();
        AuthenticationChanged();

        form.Submit(input is null ? "Criar cron" : "Guardar cron", () =>
        {
            var mode = (JobFrequency)frequency.SelectedIndex;
            var interval = 0;
            if (mode == JobFrequency.Interval && !int.TryParse(minutes.Text.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out interval))
                throw new InvalidOperationException("Indique um intervalo entre 1 e 1440 minutos.");
            var useToken = authentication.IsChecked == true;
            if (useToken && (string.IsNullOrWhiteSpace(header.Text) || string.IsNullOrWhiteSpace(variable.Text)))
                throw new InvalidOperationException("Indique um cabeçalho HTTP e o nome da variável de ambiente de máquina.");
            var request = new HttpJob(site.Id, url.Text, (string)method.SelectedItem,
                useToken ? header.Text : "", useToken ? variable.Text : "");
            var specification = Rules.CheckJob(new JobInput(name.Text, request, mode,
                mode == JobFrequency.Interval ? default : Rules.Clock(time.Text), days[day.SelectedIndex], interval,
                (JobAccount)account.SelectedIndex, input?.TaskKey));
            var renew = useToken && generate.IsChecked == true;
            var copyTo = renew ? poolVariable.Text.Trim() : "";
            if (copyTo.Length > 0)
            {
                Rules.Variable(copyTo, "-");
                if (string.IsNullOrWhiteSpace(site.Pool)) throw new InvalidOperationException("Sem application pool associado.");
            }
            return () =>
            {
                // The task is saved first: if it fails, the current token stays in place. The pool is recycled so
                // the application reads the new value straight away.
                scheduler.Save(specification, input is not null);
                if (!renew) return;
                var secret = HttpJobCommand.NewToken();
                scheduler.SetMachineVariable(specification.Http.EnvironmentVariable, secret);
                if (copyTo.Length == 0) return;
                var current = iis.Variables(site.Pool)
                    .FirstOrDefault(item => string.Equals(item.Name, copyTo, StringComparison.OrdinalIgnoreCase));
                iis.SaveVariable(site.Pool, current, new VariableInfo(current?.Name ?? copyTo, secret));
                iis.RecyclePool(site.Pool, skipInactive: true);
            };
        });
        return form.ShowDialog() == true;
    }

    private static string DefaultJobUrl(SiteInfo site)
    {
        var binding = site.Bindings.FirstOrDefault(item => item.Protocol is "http" or "https");
        if (binding is null) return "";
        var host = binding.Host.Length > 0 && !binding.Host.StartsWith("*.", StringComparison.Ordinal)
            ? binding.Host : binding.Address is "*" or "0.0.0.0" or "[::]" ? "localhost" : binding.Address;
        return $"{binding.Protocol}://{host}:{binding.Port}/";
    }

    private static TextBox BrowseFolder(FormWindow form, string label, string value)
    {
        var input = new TextBox { Text = value };
        var panel = new DockPanel { LastChildFill = true };
        var browse = MainWindow.IconButton(Lang.T("Procurar"), "folder-open", () =>
        {
            var dialog = new OpenFolderDialog { Title = Lang.T("Selecionar a pasta física") };
            var current = Environment.ExpandEnvironmentVariables(input.Text);
            if (Directory.Exists(current)) dialog.InitialDirectory = current;
            if (dialog.ShowDialog(form) == true) input.Text = dialog.FolderName;
        });
        browse.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        panel.Children.Add(browse);
        panel.Children.Add(input);
        form.FieldGroup(label, panel, input);
        return input;
    }
}
