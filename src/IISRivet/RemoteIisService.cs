using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace IISRivet;

internal sealed record RemoteIisDetails(SiteInfo? Site, PoolInfo[] Pools);

internal sealed class RemoteIisService(RemoteIisProfile profile, CancellationToken cancellation) : IIisConfiguration
{
    private sealed record PublicCertificateInfo(byte[]? PublicCertificate, bool HasPrivateKey);

    private sealed record LogFile(string Path, long? SiteId, string? Head, string Tail, bool Truncated);
    private sealed record LogEvent(DateTimeOffset When, string Provider, int Id, byte? Level, string? Description, string Xml);
    private sealed record LogData(IisLogs.SiteRoute[] Sites, LogFile[] Files, LogEvent[] Events, string[] Notices);

    public string Host => profile.Endpoint.Host;

    public IisLogResult Logs(LogScope scope)
    {
        var data = Request<LogData>("ReadLogs", input: new
        {
            Scope = scope,
            EventSources = IisLogs.EventSources.Select(source => new { source.Channel, source.Providers })
        }, script: RemoteIis.LogScript);
        var sites = data.Sites.ToDictionary(site => site.Id);
        var http = new PriorityQueue<IisLogEntry, DateTimeOffset>();
        var events = new PriorityQueue<IisLogEntry, DateTimeOffset>();
        foreach (var file in data.Files)
        {
            cancellation.ThrowIfCancellationRequested();
            var site = file.SiteId is { } id ? sites.GetValueOrDefault(id) : null;
            foreach (var entry in IisLogs.ParseW3C(file.Path, site, data.Sites, file.Head, file.Tail, file.Truncated))
                IisLogs.Add(http, entry, scope, data.Sites);
        }
        foreach (var item in data.Events)
        {
            cancellation.ThrowIfCancellationRequested();
            IisLogs.Add(events, IisLogs.ParseEvent(item.When, item.Provider, item.Id, item.Level,
                item.Description, item.Xml, data.Sites), scope, data.Sites);
        }
        return new IisLogResult(http.UnorderedItems.Concat(events.UnorderedItems).Select(item => item.Element)
            .OrderByDescending(entry => entry.When).ToArray(), data.Notices.Distinct().Take(5).Select(Lang.T).ToArray());
    }

    public RemoteIisDetails Describe(RemoteResource resource, string name, long? id) =>
        Request<RemoteIisDetails>(resource == RemoteResource.Site ? "DescribeSite" : "DescribePool", name, id);

    public T Request<T>(string operation, string? name = null, long? id = null, object? input = null,
        object? previous = null, string script = RemoteIis.ConfigurationScript)
    {
        cancellation.ThrowIfCancellationRequested();
        using var password = profile.OpenPassword();
        var request = JsonSerializer.Serialize(new { Operation = operation, Name = name, Id = id, Input = input, Previous = previous });
        return RemoteIis.Execute<T>(profile.Endpoint, profile.Account, password, cancellation, script, request)
            .GetAwaiter().GetResult();
    }

    public void SaveSite(long? id, SiteInput input)
    {
        if (id is null || input.InitialBinding is not null)
            throw new InvalidOperationException("Remote sites cannot be created.");
        Request<bool>("SaveSite", id: id, input: input with { Name = Rules.Name(input.Name) });
    }

    public void SetSiteRunning(long id, bool running) =>
        Change(new(RemoteResource.Site, "", running ? RemoteAction.Start : RemoteAction.Stop, SiteId: id));

    public void SetPoolRunning(string name, bool running) =>
        Change(new(RemoteResource.Pool, name, running ? RemoteAction.Start : RemoteAction.Stop));

    public RecycleOutcome RecyclePool(string name, bool skipInactive = false) =>
        Change(new(RemoteResource.Pool, name, RemoteAction.Recycle, skipInactive)).Recycle switch
        {
            "idle" => RecycleOutcome.Idle,
            "replaced" => RecycleOutcome.Replaced,
            "skipped" => RecycleOutcome.Skipped,
            _ => throw new InvalidOperationException("The remote IIS server did not confirm the recycle.")
        };

    private RemoteIisInventory Change(RemoteIisChange change)
    {
        using var password = profile.OpenPassword();
        return RemoteIis.Read(profile.Endpoint, profile.Account, password, cancellation, change).GetAwaiter().GetResult();
    }

    public void SaveBinding(long id, BindingInfo? previous, BindingInfo? input) =>
        Request<bool>("SaveBinding", id: id, input: input, previous: previous);

    public IReadOnlyList<CertificateInfo> Certificates() => Request<CertificateInfo[]>("Certificates")
        .OrderBy(item => item.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();

    public TlsState CheckTls(BindingInfo binding)
    {
        if (binding.Protocol != "https" || (binding.SslFlags & 2) != 0 || !binding.CertificateReadable)
            return TlsState.Unknown;
        if (binding.Certificate is not { } identity) return TlsState.Invalid;
        if (binding.BrowserUrl is not { } url) return TlsState.Unknown;
        var certificate = Request<PublicCertificateInfo>("Certificate", identity.Store, input: identity.Hash);
        if (!certificate.HasPrivateKey || certificate.PublicCertificate is null) return TlsState.Invalid;
        using var publicCertificate = X509CertificateLoader.LoadCertificate(certificate.PublicCertificate);
        return IisService.CheckCertificate(publicCertificate, url);
    }

    public IReadOnlyList<VariableInfo> Variables(string name) => Request<VariableInfo[]>("Variables", name);

    public void SaveVariable(string pool, VariableInfo? previous, VariableInfo? input) =>
        Request<bool>("SaveVariable", pool, input: input is null ? null : Rules.Variable(input.Name, input.Value), previous: previous);

    public VariableCopyTarget ReadVariableCopyTarget(long? id, string name) =>
        Request<VariableCopyTarget>("VariableCopyTarget", name, id);

    public VariableCopyResult CopyVariables(VariableCopyTarget target, IReadOnlyList<VariableInfo> source, bool overwrite)
    {
        Rules.CheckVariableCopy(source);
        return Request<VariableCopyResult>("CopyVariables", target.Site, target.Id, new { target.Pool, target.PoolSites, Source = source, Overwrite = overwrite });
    }

    public RecycleSettings Recycling(string pool) => Request<RecycleSettings>("Recycling", pool);

    public void SaveRecycling(string pool, RecycleSettings settings) =>
        Request<bool>("SaveRecycling", pool, input: settings);
}
