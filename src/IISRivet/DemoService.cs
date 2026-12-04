namespace IISRivet;

internal sealed class DemoService(bool noIis = false) : IIisService, IJobService
{
    private bool iisInstalled = !noIis;
    private readonly List<SiteInfo> sites =
    [
        new(1, "Internal Portal", "PortalPool", @"C:\sites\portal", true, ServerState.Running,
            [new("https", "*", 443, "portal.example.test", 1, new("My", [21, 33, 54], "Demo certificate")),
             new("https", "*", 444, "legacy-portal.example.test", 1), new("http", "*", 80, "portal.example.test")]),
        new(2, "Catalog API", "ApiPool", @"C:\sites\api", true, ServerState.Running,
            [new("http", "*", 8080, "api.example.test")]),
        new(3, "Staging", "StagingPool", @"C:\sites\staging", false, ServerState.Stopped,
            [new("http", "*", 8081, "staging.example.test")]),
        new(4, "Documentation", "DocsPool", @"C:\sites\docs", true, ServerState.Running,
            [new("http", "*", 80, "docs.example.test")])
    ];
    private readonly List<PoolInfo> pools =
    [
        new("PortalPool", "", ServerState.Running, []),
        new("ApiPool", "", ServerState.Running, []),
        new("StagingPool", "v4.0", ServerState.Stopped, []),
        new("DocsPool", "", ServerState.Running, [])
    ];
    private readonly List<JobInfo> jobs =
    [
        NewJob(new("Sync alerts",
            new HttpJob(1, "https://portal.example.test/jobs/alerts/run", "POST", "X-Job-Token", "PORTAL_JOBS_TOKEN"),
            JobFrequency.Interval, default, DayOfWeek.Monday, 5, JobAccount.LocalService, "HTTP-1-demo"), true)
    ];
    private readonly Dictionary<string, List<VariableInfo>> variables = new()
    {
        ["PortalPool"] = [new("ASPNETCORE_ENVIRONMENT", "Production"), new("PORTAL_REGION", "pt")]
    };
    private readonly Dictionary<string, RecycleSettings> recycling = new()
    {
        ["PortalPool"] = new(TimeSpan.Zero, [TimeSpan.FromHours(3)])
    };
    private long nextId = 5;

    internal static DemoService RemoteExample()
    {
        var demo = new DemoService();
        demo.sites.Clear();
        demo.pools.Clear();
        demo.variables.Clear();
        demo.recycling.Clear();
        demo.jobs.Clear();
        demo.sites.Add(new SiteInfo(17, "Sample site", "Sample pool", @"C:inetpubsample", true, ServerState.Running,
            [new("http", "*", 80, "sample.example.test")]));
        demo.pools.Add(new PoolInfo("Sample pool", "", ServerState.Running, []));
        demo.variables["Sample pool"] = [new("ASPNETCORE_ENVIRONMENT", "Production")];
        return demo;
    }

    public IisReadiness Readiness() => new(iisInstalled, iisInstalled, false);

    public async Task<IisInstallOutcome> InstallIis()
    {
        await Task.Delay(750);
        iisInstalled = true;
        return IisInstallOutcome.Complete;
    }
    public IReadOnlyList<SiteInfo> Sites() => sites.ToArray();
    public IReadOnlyList<PoolInfo> Pools() => pools.Select(pool =>
        pool with { AssociatedSites = sites.Where(site => string.Equals(site.Pool, pool.Name, StringComparison.OrdinalIgnoreCase))
            .Select(site => site.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToArray() }).ToArray();
    public IReadOnlyList<JobInfo> List() => jobs.ToArray();
    public IisLogResult Logs(LogScope scope, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        IisLogEntry[] entries =
        [
            new(now, LogSource.Http, LogLevel.Error, "500.30", @"C:\inetpub\logs\LogFiles\W3SVC2\u_ex.log",
                "GET /api/health", "cs-method: GET\ncs-uri-stem: /api/health\nsc-status: 500\nsc-substatus: 30", 2, "Catalog API", "ApiPool"),
            new(now.AddSeconds(-4), LogSource.Events, LogLevel.Error, "1018", "IIS AspNetCore Module V2",
                "The application failed to start.", "The application failed to start.\nApplication: /LM/W3SVC/2/ROOT", 2, "Catalog API", "ApiPool"),
            new(now.AddMinutes(-1), LogSource.Events, LogLevel.Warning, "5011", "Microsoft-Windows-WAS",
                "The worker process reported a communication error.", "AppPoolID: PortalPool\nProcessID: 4892", null, null, "PortalPool"),
            new(now.AddMinutes(-2), LogSource.Http, LogLevel.Warning, "404", @"C:\inetpub\logs\LogFiles\W3SVC1\u_ex.log",
                "GET /assets/logo.svg", "cs-method: GET\ncs-uri-stem: /assets/logo.svg\nsc-status: 404", 1, "Internal Portal", "PortalPool"),
            new(now.AddMinutes(-3), LogSource.Http, LogLevel.Success, "200", @"C:\inetpub\logs\LogFiles\W3SVC1\u_ex.log",
                "GET /", "cs-method: GET\ncs-uri-stem: /\nsc-status: 200", 1, "Internal Portal", "PortalPool"),
            new(now.AddMinutes(-4), LogSource.Http, LogLevel.Success, "204", @"C:\inetpub\logs\LogFiles\W3SVC4\u_ex.log",
                "GET /status", "cs-method: GET\ncs-uri-stem: /status\nsc-status: 204", 4, "Documentation", "DocsPool"),
            new(now.AddMinutes(-5), LogSource.Events, LogLevel.Info, "5186", "Microsoft-Windows-WAS",
                "The worker process stopped after reaching its idle timeout.", "AppPoolID: StagingPool", null, null, "StagingPool")
        ];
        var relatedPool = sites.FirstOrDefault(site => site.Id == scope.SiteId)?.Pool;
        return new(entries.Where(entry => (scope.SiteId is null || entry.SiteId == scope.SiteId ||
                (entry.SiteId is null && relatedPool is not null && entry.Pool == relatedPool)) &&
            (scope.Pool is null || entry.Pool == scope.Pool) &&
            (!scope.ProblemsOnly || entry.Level is LogLevel.Warning or LogLevel.Error)).ToArray(), []);
    }
    public IReadOnlyList<CertificateInfo> Certificates() => [new("My", [21, 33, 54], "Demo certificate")];
    public TlsState CheckTls(BindingInfo binding) => (binding.SslFlags & 2) != 0 ? TlsState.Unknown
        : binding.Certificate is null ? TlsState.Invalid : TlsState.Valid;

    public void SaveSite(long? id, SiteInput input)
    {
        var index = id is null ? -1 : SiteIndex(id.Value);
        if (sites.Any(site => site.Id != id && string.Equals(site.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Já existe um site com esse nome.");
        if (index >= 0)
        {
            sites[index] = sites[index] with { Name = input.Name, Directory = input.Directory,
                Pool = input.Pool, AutoStart = input.AutoStart };
            return;
        }
        var pool = input.Pool;
        var binding = input.InitialBinding ?? throw new InvalidOperationException("Indique o binding inicial.");
        CheckBinding(null, null, binding);
        if (pool.Length == 0)
        {
            AddPool(input.Name, false);
            pool = input.Name;
        }
        sites.Add(new SiteInfo(nextId++, input.Name, pool, input.Directory, input.AutoStart,
            input.AutoStart ? ServerState.Running : ServerState.Stopped, [binding]));
    }

    public void DeleteSite(long id) => sites.RemoveAt(SiteIndex(id));

    public void SetSiteRunning(long id, bool running)
    {
        var index = SiteIndex(id);
        sites[index] = sites[index] with { State = running ? ServerState.Running : ServerState.Stopped };
    }

    public void SaveBinding(long id, BindingInfo? previous, BindingInfo? input)
    {
        var siteIndex = SiteIndex(id);
        var site = sites[siteIndex];
        var bindings = site.Bindings.ToList();
        if (previous is not null) bindings.Remove(previous);
        if (input is not null)
        {
            CheckBinding(id, previous, input);
            bindings.Add(input);
        }
        if (bindings.Count == 0) throw new InvalidOperationException("O site deve manter pelo menos um binding.");
        sites[siteIndex] = site with { Bindings = bindings };
    }

    public void AddPool(string name, bool managed)
    {
        if (pools.Any(pool => string.Equals(pool.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Já existe um pool com esse nome.");
        pools.Add(new PoolInfo(name, managed ? "v4.0" : "", ServerState.Running, []));
    }

    public void RemovePool(string name)
    {
        if (sites.Any(site => string.Equals(site.Pool, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Este pool tem sites associados.");
        pools.RemoveAt(PoolIndex(name));
        variables.Remove(name);
        recycling.Remove(name);
    }

    public void SetPoolRunning(string name, bool running)
    {
        var index = PoolIndex(name);
        pools[index] = pools[index] with { State = running ? ServerState.Running : ServerState.Stopped };
    }

    public RecycleOutcome RecyclePool(string name, bool skipInactive = false)
    {
        if (skipInactive && !pools.Any(pool => string.Equals(pool.Name, name, StringComparison.OrdinalIgnoreCase) && pool.State.Running()))
            return RecycleOutcome.Skipped;
        if (!pools[PoolIndex(name)].State.Running()) throw new InvalidOperationException("O pool está parado.");
        return RecycleOutcome.Replaced;
    }

    public IReadOnlyList<VariableInfo> Variables(string name) =>
        variables.TryGetValue(name, out var entries) ? entries.OrderBy(variable => variable.Name, StringComparer.OrdinalIgnoreCase).ToArray() : [];

    public void SaveVariable(string pool, VariableInfo? previous, VariableInfo? input)
    {
        var entries = Variables(pool).ToList();
        if (previous is not null) entries.Remove(previous);
        if (input is not null)
        {
            if (entries.Any(item => string.Equals(item.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Já existe uma variável com esse nome no pool.");
            entries.Add(input);
        }
        variables[pool] = entries;
    }

    public VariableCopyTarget ReadVariableCopyTarget(long? id, string name)
    {
        var site = sites.FirstOrDefault(item => (id is null || item.Id == id) &&
            string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("O destino mudou. Volte a selecionar o site.");
        var pool = Pools().FirstOrDefault(item => string.Equals(item.Name, site.Pool, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Sem application pool associado.");
        return new VariableCopyTarget(site.Id, site.Name, pool.Name, pool.Sites);
    }

    public VariableCopyResult CopyVariables(VariableCopyTarget target, IReadOnlyList<VariableInfo> source, bool overwrite)
    {
        if (target != ReadVariableCopyTarget(target.Id, target.Site))
            throw new InvalidOperationException("O destino mudou. Volte a selecionar o site.");
        var entries = Variables(target.Pool).ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        var (result, writes) = Rules.PlanVariableCopy(source, entries, overwrite);
        foreach (var item in writes) entries[item.Name] = item;
        if (result.Changed) variables[target.Pool] = entries.Values.ToList();
        return result;
    }

    public RecycleSettings Recycling(string pool) => recycling.TryGetValue(pool, out var value)
        ? value : new(TimeSpan.FromMinutes(1740), []);

    public void SaveRecycling(string pool, RecycleSettings settings) => recycling[pool] = settings;

    public void Save(JobInput input, bool edit)
    {
        if (edit)
        {
            var index = JobIndex(input.Key);
            jobs[index] = NewJob(input, jobs[index].Enabled);
            return;
        }
        input = input with { TaskKey = $"HTTP-{input.Http.SiteId}-{Guid.NewGuid():N}" };
        jobs.Add(NewJob(input, true));
    }

    public void Execute(string name, JobOperation operation)
    {
        var index = JobIndex(name);
        switch (operation)
        {
            case JobOperation.Delete: jobs.RemoveAt(index); break;
            case JobOperation.Run: jobs[index] = jobs[index] with { Last = DateTime.Now, Result = 0 }; break;
            case JobOperation.Disable: jobs[index] = jobs[index] with { Enabled = false, Next = null }; break;
            case JobOperation.Enable: jobs[index] = NewJob(jobs[index].Input!, true); break;
        }
    }

    public void SetMachineVariable(string name, string value) => HttpJobCommand.MachineVariable(name);

    private void CheckBinding(long? id, BindingInfo? previous, BindingInfo input)
    {
        if (sites.Any(site => site.Bindings.Any(binding => (site.Id != id || binding != previous)
            && binding.Protocol == input.Protocol && string.Equals(binding.Information, input.Information,
                StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("Este binding já está em uso.");
    }

    private static JobInfo NewJob(JobInput input, bool enabled) => new(input.Name, input.Http.Url, Rules.Schedule(input),
        enabled, false, enabled ? DateTime.Now.AddHours(10) : null, null, 0x41303, input,
        input.Http.SiteId, input.Key);
    private int SiteIndex(long id) => sites.FindIndex(site => site.Id == id);
    private int PoolIndex(string name) => pools.FindIndex(pool => pool.Name == name);
    private int JobIndex(string name) => jobs.FindIndex(job => job.Key == name);
}
