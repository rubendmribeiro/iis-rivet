using System.Globalization;
using System.Xml;

namespace IISRivet;

internal sealed class RemoteJobService(RemoteIisService iis) : IJobService
{
    private sealed record TaskInfo(string Name, string? Documentation, string Xml, bool Enabled, bool Running,
        DateTime? Next, DateTime? Last, int Result, bool Managed, int Frequency, string? Start, int DayMask, string? Interval);

    private TaskInfo[] Read() => iis.Request<TaskInfo[]>("List", script: RemoteIis.TaskScript);

    public IReadOnlyList<JobInfo> List() => Read().Select(task => (Task: task, Job: HttpJobCommand.ReadRegistration(task.Documentation)))
        .Where(item => item.Job is not null).Select(item =>
        {
            var task = item.Task;
            var job = item.Job!;
            var input = ReadInput(task, job);
            return new JobInfo(job.Name, job.Request.Url, input is null ? "Definições avançadas" : Rules.Schedule(input),
                task.Enabled, task.Running, task.Next, task.Last, task.Result, input, job.Request.SiteId, task.Name);
        }).OrderBy(job => job.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    public void Save(JobInput input, bool edit)
    {
        input = Rules.CheckJob(input);
        TaskInfo? task = null;
        JobInput? before = null;
        if (edit)
        {
            task = Read().SingleOrDefault(item => item.Name == input.Key);
            if (task is not null && HttpJobCommand.ReadRegistration(task.Documentation) is { } job) before = ReadInput(task, job);
            if (before is null || before.Http.SiteId != input.Http.SiteId)
                throw new InvalidOperationException("A tarefa foi alterada no Agendador. Abra-a lá para editar.");
        }
        else input = input with { TaskKey = $"HTTP-{input.Http.SiteId}-{Guid.NewGuid():N}" };

        iis.Request<bool>("Save", input.Key, input.Http.SiteId, new
        {
            Job = input,
            Documentation = HttpJobCommand.Describe(input),
            Arguments = HttpJobCommand.Arguments(input.Http),
            ReplaceTrigger = before is null || Rules.Schedule(before) != Rules.Schedule(input),
            Interval = input.Frequency == JobFrequency.Interval ? XmlConvert.ToString(TimeSpan.FromMinutes(input.Minutes)) : "",
            Clock = input.Time.ToString("HH:mm", CultureInfo.InvariantCulture)
        }, task?.Xml, RemoteIis.TaskScript);
    }

    public void Execute(string name, JobOperation operation) =>
        iis.Request<bool>(operation.ToString(), Rules.Name(name), script: RemoteIis.TaskScript);

    // The value travels in the request on standard input, never on a command line.
    public void SetMachineVariable(string name, string value) =>
        iis.Request<bool>("SetMachineVariable", HttpJobCommand.MachineVariable(name), input: new { Value = value },
            script: RemoteIis.TaskScript);

    private static JobInput? ReadInput(TaskInfo task, HttpJobRegistration job)
    {
        if (!task.Managed || !DateTime.TryParse(task.Start, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            return null;
        var day = DayOfWeek.Monday;
        var minutes = 0;
        var frequency = JobFrequency.Daily;
        if (task.Frequency == 3)
        {
            frequency = JobFrequency.Weekly;
            var index = Array.IndexOf(new[] { 1, 2, 4, 8, 16, 32, 64 }, task.DayMask);
            if (index < 0) return null;
            day = (DayOfWeek)index;
        }
        else if (task.Frequency == 1)
        {
            frequency = JobFrequency.Interval;
            double interval;
            try { interval = XmlConvert.ToTimeSpan(task.Interval!).TotalMinutes; }
            catch (FormatException) { return null; }
            if (interval is < 1 or > 1440 || interval != Math.Truncate(interval)) return null;
            minutes = (int)interval;
        }
        else if (task.Frequency != 2) return null;

        var definition = System.Xml.Linq.XElement.Parse(task.Xml);
        var ns = definition.Name.Namespace;
        var action = definition.Element(ns + "Actions")?.Element(ns + "Exec");
        if (!HttpJobCommand.Matches(job.Request, (string?)action?.Element(ns + "Arguments"))) return null;
        var user = (string?)definition.Element(ns + "Principals")?.Element(ns + "Principal")?.Element(ns + "UserId") ?? "";
        var account = user.Equals("S-1-5-19", StringComparison.OrdinalIgnoreCase) ||
            user.Equals("LocalService", StringComparison.OrdinalIgnoreCase) ||
            user.EndsWith(@"\LocalService", StringComparison.OrdinalIgnoreCase) ? JobAccount.LocalService : JobAccount.CurrentUser;
        return new JobInput(job.Name, job.Request, frequency, TimeOnly.FromDateTime(start), day, minutes, account, task.Name);
    }
}
