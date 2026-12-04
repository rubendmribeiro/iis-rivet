using System.Globalization;
using System.IO;
using System.Net;

namespace IISRivet;

internal enum ServerState { Running, Stopped, Starting, Stopping, Unknown }
internal enum JobFrequency { Daily, Weekly, Interval }
internal enum JobAccount { LocalService, CurrentUser }
internal enum JobOperation { Run, Enable, Disable, Delete }
internal enum RecycleOutcome { Replaced, Idle, Skipped }
internal enum TlsState { Valid, Invalid, Unknown }
internal enum LogSource { Http, Events }
internal enum LogLevel { Info, Success, Warning, Error }

internal sealed record LogScope(long? SiteId = null, string? Pool = null, bool ProblemsOnly = false);
internal sealed record IisLogEntry(DateTimeOffset When, LogSource Source, LogLevel Level,
    string Code, string Origin, string Message, string Details, long? SiteId, string? Site, string? Pool);
internal sealed record IisLogResult(IReadOnlyList<IisLogEntry> Entries, IReadOnlyList<string> Notices);

internal sealed record SiteInfo(long Id, string Name, string Pool, string Directory, bool AutoStart,
    ServerState State, IReadOnlyList<BindingInfo> Bindings);
internal sealed record SiteInput(string Name, string Directory, string Pool, bool AutoStart, BindingInfo? InitialBinding);
internal sealed record PoolInfo(string Name, string Runtime, ServerState State, IReadOnlyList<string> AssociatedSites)
{
    public int Sites => AssociatedSites.Count;
}
internal sealed record VariableInfo(string Name, string Value);
internal sealed record VariableCopyTarget(long Id, string Site, string Pool, int PoolSites);
internal sealed record VariableCopyResult(int Added, int Replaced, int Kept)
{
    public bool Changed => Added + Replaced > 0;
}
internal sealed record RecycleSettings(TimeSpan Interval, IReadOnlyList<TimeSpan> Times);
internal sealed record CertificateInfo(string Store, byte[] Hash, string Label);
internal sealed record BindingInfo(string Protocol, string Address, int Port, string Host, int SslFlags = 0,
    CertificateInfo? Certificate = null, string? OriginalInformation = null, bool CertificateReadable = true)
{
    public string Information => OriginalInformation ?? $"{Address}:{Port}:{Host}";
    public string Label => $"{Protocol}  {Information}";
    public bool CanEdit => Protocol is "http" or "https" && SslFlags is 0 or 1;
    public Uri? BrowserUrl
    {
        get
        {
            if (Protocol is not ("http" or "https") || Port is < 1 or > 65535) return null;
            var host = Host.Length == 0 ? Address : Host;
            if (host is "*" or "0.0.0.0" or "::" or "[::]" or "") host = "localhost";
            if (host.Contains('*') || Uri.CheckHostName(host) == UriHostNameType.Unknown) return null;
            return new UriBuilder(Protocol, host, Port).Uri;
        }
    }
}

internal sealed record HttpJob(long SiteId, string Url, string Method, string Header, string EnvironmentVariable);
internal sealed record JobInput(string Name, HttpJob Http, JobFrequency Frequency,
    TimeOnly Time, DayOfWeek Day, int Minutes, JobAccount Account, string? TaskKey = null)
{
    public string Key => TaskKey ?? Name;
}
internal sealed record JobInfo(string Name, string Url, string Schedule, bool Enabled,
    bool Running, DateTime? Next, DateTime? Last, int Result, JobInput? Input, long SiteId, string Key);

internal interface IIisConfiguration
{
    void SaveSite(long? id, SiteInput input);
    void SetSiteRunning(long id, bool running);
    void SaveBinding(long id, BindingInfo? previous, BindingInfo? input);
    IReadOnlyList<CertificateInfo> Certificates();
    TlsState CheckTls(BindingInfo binding);
    IReadOnlyList<TlsState> CheckTls(IReadOnlyList<BindingInfo> bindings) => bindings.Select(CheckTls).ToArray();
    void SetPoolRunning(string name, bool running);
    RecycleOutcome RecyclePool(string name, bool skipInactive = false);
    IReadOnlyList<VariableInfo> Variables(string name);
    void SaveVariable(string pool, VariableInfo? previous, VariableInfo? input);
    VariableCopyTarget ReadVariableCopyTarget(long? id, string name);
    VariableCopyResult CopyVariables(VariableCopyTarget target, IReadOnlyList<VariableInfo> source, bool overwrite);
    RecycleSettings Recycling(string pool);
    void SaveRecycling(string pool, RecycleSettings settings);
}

internal interface IIisService : IIisConfiguration
{
    IisReadiness Readiness();
    Task<IisInstallOutcome> InstallIis();
    IReadOnlyList<SiteInfo> Sites();
    IReadOnlyList<PoolInfo> Pools();
    IisLogResult Logs(LogScope scope, CancellationToken cancellation);
    void DeleteSite(long id);
    void AddPool(string name, bool managed);
    void RemovePool(string name);
}

internal interface IJobService
{
    IReadOnlyList<JobInfo> List();
    void Save(JobInput input, bool edit);
    void Execute(string name, JobOperation operation);
    void SetMachineVariable(string name, string value);
}

internal static class Rules
{
    public static bool Running(this ServerState state) => state == ServerState.Running;

    public static string Label(this ServerState state) => state switch
    {
        ServerState.Running => "Em execução",
        ServerState.Stopped => "Parado",
        ServerState.Starting => "A iniciar",
        ServerState.Stopping => "A parar",
        _ => "Indisponível"
    };

    public static string Name(string value)
    {
        value = value.Trim();
        if (value.Length is < 1 or > 100 || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || value.EndsWith('.'))
            throw new InvalidOperationException("Indique um nome válido com 1 a 100 caracteres.");
        return value;
    }

    public static string DirectoryPath(string value)
    {
        value = value.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(Environment.ExpandEnvironmentVariables(value)))
            throw new InvalidOperationException("Indique o caminho completo da pasta do site.");
        return value;
    }

    public static BindingInfo Binding(string protocol, string address, string port, string host,
        bool sni = false, CertificateInfo? certificate = null)
    {
        address = address.Trim();
        if (address != "*")
        {
            if (!IPAddress.TryParse(address.Trim('[', ']'), out var ip))
                throw new InvalidOperationException("Indique um endereço IP válido ou *.");
            address = ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                ? $"[{ip}]" : ip.ToString();
        }
        if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var portNumber)
            || portNumber is < 1 or > 65535)
            throw new InvalidOperationException("A porta tem de estar entre 1 e 65535.");
        host = host.Trim();
        if (host.Length > 0)
        {
            var wildcard = host.StartsWith("*.", StringComparison.Ordinal);
            var domain = wildcard ? host[2..] : host;
            if (Uri.CheckHostName(domain) != UriHostNameType.Dns)
                throw new InvalidOperationException("Indique um hostname válido, sem protocolo nem porta.");
            host = (wildcard ? "*." : "") + new IdnMapping().GetAscii(domain).ToLowerInvariant();
        }
        if (protocol == "https" && (certificate is null || (sni && host.Length == 0)))
            throw new InvalidOperationException("Selecione um certificado. SNI exige um hostname.");
        return new BindingInfo(protocol, address, portNumber, host, sni ? 1 : 0, certificate);
    }

    public static VariableInfo Variable(string key, string value)
    {
        key = key.Trim();
        if (key.Length == 0 || key.Contains('=') || key.Any(char.IsControl) || value.Contains('\0'))
            throw new InvalidOperationException("Indique um nome sem sinal de igual e um valor válido.");
        if (value.Length == 0)
            throw new InvalidOperationException("É obrigatório preencher o valor da variável.");
        return new VariableInfo(key, value);
    }

    public static void CheckVariableCopy(IReadOnlyList<VariableInfo> source)
    {
        if (source.Count == 0)
            throw new InvalidOperationException("Selecione pelo menos uma variável.");
        if (source.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != source.Count)
            throw new InvalidOperationException("A seleção contém nomes de variáveis duplicados.");
    }

    public static (VariableCopyResult Result, List<VariableInfo> Writes) PlanVariableCopy(
        IReadOnlyList<VariableInfo> source, IReadOnlyDictionary<string, VariableInfo> destination, bool overwrite)
    {
        CheckVariableCopy(source);
        var added = 0;
        var replaced = 0;
        var writes = new List<VariableInfo>();
        foreach (var item in source)
        {
            if (!destination.TryGetValue(item.Name, out var current))
            {
                writes.Add(item);
                added++;
            }
            else if (overwrite && current.Value != item.Value)
            {
                writes.Add(current with { Value = item.Value });
                replaced++;
            }
        }
        return (new VariableCopyResult(added, replaced, source.Count - writes.Count), writes);
    }

    public static TimeOnly Clock(string value)
    {
        if (!TimeOnly.TryParseExact(value.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time))
            throw new InvalidOperationException("Indique a hora no formato HH:mm, por exemplo 03:00.");
        return time;
    }

    public static string Day(DayOfWeek day) => Lang.Culture.DateTimeFormat.GetDayName(day);

    public static string Schedule(JobInput job) => job.Frequency switch
    {
        JobFrequency.Daily => $"{Lang.T("Todos os dias")} · {job.Time:HH:mm}",
        JobFrequency.Weekly => $"{Day(job.Day)} · {job.Time:HH:mm}",
        _ => string.Format(Lang.Culture, Lang.T("A cada {0} min"), job.Minutes)
    };

    public static JobInput CheckJob(JobInput job)
    {
        if (job.Frequency == JobFrequency.Interval && job.Minutes is < 1 or > 1440)
            throw new InvalidOperationException("Indique um intervalo entre 1 e 1440 minutos.");
        return job with { Name = Name(job.Name), Http = HttpJobCommand.Validate(job.Http) };
    }
}
