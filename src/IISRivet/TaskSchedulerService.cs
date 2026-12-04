using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;

namespace IISRivet;

internal sealed class TaskSchedulerService : IJobService
{
    private const string Folder = "IIS Rivet";
    private const string Source = "IIS Rivet";
    private const string LocalService = "S-1-5-19";
    private const int FileNotFound = unchecked((int)0x80070002);
    private const int PathNotFound = unchecked((int)0x80070003);
    private const int AlreadyExists = unchecked((int)0x800700B7);
    private static string PowerShellPath => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    public IReadOnlyList<JobInfo> List()
    {
        dynamic service = Connect();
        dynamic? folder = OpenFolder(service, false);
        if (folder is null)
            return [];
        dynamic tasks = folder.GetTasks(0);
        var jobs = new List<JobInfo>();
        for (var index = 1; index <= (int)tasks.Count; index++)
        {
            dynamic task = tasks[index];
            dynamic definition = task.Definition;
            if ((string)definition.RegistrationInfo.Source != Source)
                continue;
            string key = task.Name;
            HttpJobRegistration? http = HttpJobCommand.ReadRegistration((string?)definition.RegistrationInfo.Documentation);
            if (http is null) continue;
            JobInput? input = ReadInput(key, definition, (string)task.Xml, http);
            jobs.Add(new JobInfo(http.Name, http.Request.Url,
                input is null ? "Definições avançadas" : Rules.Schedule(input),
                (bool)task.Enabled, (int)task.State == 4, (bool)task.Enabled ? ReadDate(task.NextRunTime) : null, ReadDate(task.LastRunTime),
                (int)task.LastTaskResult, input, http.Request.SiteId, key));
        }
        return jobs.OrderBy(job => job.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public void Save(JobInput input, bool edit)
    {
        input = Rules.CheckJob(input);
        if (!edit)
            input = input with { TaskKey = $"HTTP-{input.Http.SiteId}-{Guid.NewGuid():N}" };

        dynamic service = Connect();
        dynamic folder = OpenFolder(service, !edit) ?? throw new InvalidOperationException("A pasta de tarefas deixou de existir.");
        dynamic definition;
        JobInput? previous = null;
        if (edit)
        {
            dynamic task = FindOwned(folder, input.Key);
            definition = task.Definition;
            HttpJobRegistration? http = HttpJobCommand.ReadRegistration((string?)definition.RegistrationInfo.Documentation);
            previous = http is null ? null : ReadInput(input.Key, definition, (string)task.Xml, http);
            if (previous is null)
                throw new InvalidOperationException("A tarefa foi alterada no Agendador. Abra-a lá para editar.");
            definition.Settings.Enabled = (bool)task.Enabled;
        }
        else
        {
            definition = service.NewTask(0);
            definition.RegistrationInfo.Source = Source;
            definition.RegistrationInfo.Author = Source;
            definition.Settings.MultipleInstances = 2;
            definition.Settings.DisallowStartIfOnBatteries = false;
            definition.Settings.StopIfGoingOnBatteries = false;
            definition.Settings.StartWhenAvailable = true;
        }
        definition.RegistrationInfo.Description = $"HTTP · {input.Name}";
        definition.RegistrationInfo.Documentation = HttpJobCommand.Describe(input);

        using var identity = WindowsIdentity.GetCurrent();
        var user = input.Account == JobAccount.LocalService ? LocalService
            : identity.User?.Value ?? throw new InvalidOperationException("Não foi possível identificar o utilizador.");
        var logon = input.Account == JobAccount.LocalService ? 5 : 3;
        definition.Principal.UserId = user;
        definition.Principal.LogonType = logon;
        definition.Principal.RunLevel = 0;

        if (previous is null || Rules.Schedule(previous) != Rules.Schedule(input))
        {
            definition.Triggers.Clear();
            ConfigureTrigger(definition, input);
        }
        // Always rewritten, so tasks saved by older versions get the current arguments.
        dynamic action = edit ? definition.Actions[1] : definition.Actions.Create(0);
        action.Path = PowerShellPath;
        action.Arguments = HttpJobCommand.Arguments(input.Http);
        folder.RegisterTaskDefinition(input.Key, definition, edit ? 4 : 2, user, null, logon, null);
    }

    private static void ConfigureTrigger(dynamic definition, JobInput input)
    {
        DateTime start;
        dynamic trigger;
        switch (input.Frequency)
        {
            case JobFrequency.Daily:
                trigger = definition.Triggers.Create(2);
                trigger.DaysInterval = 1;
                start = DateTime.Today.Add(input.Time.ToTimeSpan());
                if (start <= DateTime.Now) start = start.AddDays(1);
                break;
            case JobFrequency.Weekly:
                trigger = definition.Triggers.Create(3);
                trigger.WeeksInterval = 1;
                trigger.DaysOfWeek = (short)(1 << (int)input.Day);
                var days = ((int)input.Day - (int)DateTime.Today.DayOfWeek + 7) % 7;
                start = DateTime.Today.AddDays(days).Add(input.Time.ToTimeSpan());
                if (start <= DateTime.Now) start = start.AddDays(7);
                break;
            default:
                trigger = definition.Triggers.Create(1);
                trigger.Repetition.Interval = XmlConvert.ToString(TimeSpan.FromMinutes(input.Minutes));
                start = DateTime.Now.AddMinutes(input.Minutes);
                break;
        }
        trigger.StartBoundary = start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public void Execute(string name, JobOperation operation)
    {
        dynamic service = Connect();
        dynamic folder = OpenFolder(service, false) ?? throw new InvalidOperationException("A pasta de tarefas deixou de existir.");
        dynamic task = FindOwned(folder, name);
        switch (operation)
        {
            case JobOperation.Run:
                if (!(bool)task.Enabled) throw new InvalidOperationException("Ative a tarefa antes de a executar.");
                task.Run(null);
                break;
            case JobOperation.Enable:
                task.Enabled = true;
                break;
            case JobOperation.Disable:
                task.Enabled = false;
                break;
            case JobOperation.Delete:
                folder.DeleteTask(name, 0);
                break;
        }
    }

    public void SetMachineVariable(string name, string value) =>
        Environment.SetEnvironmentVariable(HttpJobCommand.MachineVariable(name), value, EnvironmentVariableTarget.Machine);

    private static dynamic Connect()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        return service;
    }

    private static dynamic? OpenFolder(dynamic service, bool create)
    {
        try { return service.GetFolder($@"\{Folder}"); }
        catch (Exception error) when (error.HResult is FileNotFound or PathNotFound)
        {
            if (!create) return null;
            dynamic root = service.GetFolder(@"\");
            try { return root.CreateFolder(Folder, null); }
            catch (Exception conflict) when (conflict.HResult == AlreadyExists)
            {
                return service.GetFolder($@"\{Folder}");
            }
        }
    }

    private static dynamic FindOwned(dynamic folder, string name)
    {
        dynamic task = folder.GetTask(Rules.Name(name));
        if ((string)task.Definition.RegistrationInfo.Source != Source)
            throw new InvalidOperationException("A tarefa não é gerida pelo IIS Rivet.");
        return task;
    }

    private static DateTime? ReadDate(DateTime date) => date.Year >= 2000 ? date : null;

    private static JobInput? ReadInput(string name, dynamic definition, string xml, HttpJobRegistration http)
    {
        if ((int)definition.Triggers.Count != 1 || (int)definition.Actions.Count != 1)
            return null;
        dynamic action = definition.Actions[1];
        dynamic trigger = definition.Triggers[1];
        if ((int)action.Type != 0 || !DateTime.TryParse((string)trigger.StartBoundary, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var start))
            return null;
        var file = (string)action.Path;
        var arguments = (string?)action.Arguments ?? "";
        var isPowerShell = string.Equals(file, PowerShellPath, StringComparison.OrdinalIgnoreCase);
        if (!isPowerShell || !HttpJobCommand.Matches(http.Request, arguments))
            return null;
        var logon = (int)definition.Principal.LogonType;
        var root = XDocument.Parse(xml).Root!;
        var ns = root.Name.Namespace;
        var user = (string?)root.Element(ns + "Principals")?.Element(ns + "Principal")?.Element(ns + "UserId") ?? "";
        var account = CalendarAccount(logon, user);
        if (account is null || (int)definition.Principal.RunLevel != 0)
            return null;
        var frequency = JobFrequency.Daily;
        var day = DayOfWeek.Monday;
        var minutes = 0;
        switch ((int)trigger.Type)
        {
            case 2 when (int)trigger.DaysInterval == 1 && string.IsNullOrEmpty((string?)trigger.Repetition.Interval):
                break;
            case 3 when (int)trigger.WeeksInterval == 1 && string.IsNullOrEmpty((string?)trigger.Repetition.Interval):
                frequency = JobFrequency.Weekly;
                var dayIndex = Array.IndexOf(new[] { 1, 2, 4, 8, 16, 32, 64 }, (int)trigger.DaysOfWeek);
                if (dayIndex < 0) return null;
                day = (DayOfWeek)dayIndex;
                break;
            case 1 when !string.IsNullOrEmpty((string?)trigger.Repetition.Interval)
                && string.IsNullOrEmpty((string?)trigger.Repetition.Duration):
                frequency = JobFrequency.Interval;
                var interval = XmlConvert.ToTimeSpan((string)trigger.Repetition.Interval).TotalMinutes;
                if (interval < 1 || interval > 1440 || interval != Math.Truncate(interval)) return null;
                minutes = (int)interval;
                break;
            default:
                return null;
        }
        if (!string.IsNullOrEmpty((string?)trigger.EndBoundary) || !(bool)trigger.Enabled)
            return null;
        return new JobInput(http.Name, http.Request, frequency, TimeOnly.FromDateTime(start), day, minutes, account.Value, name);
    }

    private static JobAccount? CalendarAccount(int logon, string user)
    {
        if (logon == 5 && (user == LocalService || user.EndsWith("\\LocalService", StringComparison.OrdinalIgnoreCase)
            || user.Equals("LocalService", StringComparison.OrdinalIgnoreCase)))
            return JobAccount.LocalService;
        using var identity = WindowsIdentity.GetCurrent();
        if (logon == 3 && (user == identity.User?.Value || user.Equals(identity.Name, StringComparison.OrdinalIgnoreCase)))
            return JobAccount.CurrentUser;
        return null;
    }
}
