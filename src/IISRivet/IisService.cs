using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.Web.Administration;

namespace IISRivet;

internal sealed class IisService(Func<ServerManager>? openConfiguration = null) : IIisService
{
    public IisReadiness Readiness() => IisReadiness.Detect();

    public IisLogResult Logs(LogScope scope, CancellationToken cancellation) => IisLogs.Read(Open, scope, cancellation);
    public Task<IisInstallOutcome> InstallIis()
    {
        var current = Readiness();
        return current.Ready ? Task.FromResult(IisInstallOutcome.Complete) : current.InstallAsync();
    }

    private ServerManager Open()
    {
        if (openConfiguration is not null)
            return openConfiguration();
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, @"inetsrv\appcmd.exe")))
            throw new InvalidOperationException("O IIS completo tem de estar instalado nesta máquina.");
        return new ServerManager();
    }

    public IReadOnlyList<SiteInfo> Sites()
    {
        using var manager = Open();
        return manager.Sites.Select(site =>
        {
            var root = site.Applications["/"];
            return new SiteInfo(site.Id, site.Name, root?.ApplicationPoolName ?? "",
                root?.VirtualDirectories["/"]?.PhysicalPath ?? "", site.ServerAutoStart,
                ReadState(() => site.State), site.Bindings.Select(ReadBinding).ToArray());
        }).OrderBy(site => site.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public IReadOnlyList<PoolInfo> Pools()
    {
        using var manager = Open();
        var sitePools = manager.Sites.SelectMany(site => site.Applications
                .Select(app => app.ApplicationPoolName).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(pool => (Pool: pool, Site: site.Name)))
            .ToLookup(entry => entry.Pool, entry => entry.Site, StringComparer.OrdinalIgnoreCase);
        return manager.ApplicationPools.Select(pool => new PoolInfo(pool.Name, pool.ManagedRuntimeVersion,
                ReadState(() => pool.State), sitePools[pool.Name].Order(StringComparer.CurrentCultureIgnoreCase).ToArray()))
            .OrderBy(pool => pool.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public void SaveSite(long? id, SiteInput input)
    {
        using var manager = Open();
        var name = Rules.Name(input.Name);
        var directory = Rules.DirectoryPath(input.Directory);
        if (manager.Sites.Any(site => site.Id != id && Same(site.Name, name)))
            throw new InvalidOperationException("Já existe um site com esse nome.");

        var pool = input.Pool;
        if (id is null)
        {
            var binding = input.InitialBinding ?? throw new InvalidOperationException("Indique o binding inicial.");
            CheckBinding(manager, null, null, binding);
            if (string.IsNullOrEmpty(pool))
            {
                AddPool(manager, name, false);
                pool = name;
            }
            else
                FindPool(manager, pool);
            var site = manager.Sites.Add(name, binding.Protocol, binding.Information, directory);
            site.ServerAutoStart = input.AutoStart;
            site.Applications["/"].ApplicationPoolName = pool;
        }
        else
        {
            var site = FindSite(manager, id.Value);
            var app = site.Applications["/"] ?? throw new InvalidOperationException("Falta a aplicação raiz do site.");
            var root = app.VirtualDirectories["/"] ?? throw new InvalidOperationException("Falta o diretório virtual raiz.");
            if (!Same(app.ApplicationPoolName, pool))
                FindPool(manager, pool);
            if (!string.Equals(site.Name, name, StringComparison.Ordinal))
                site.Name = name;
            if (site.ServerAutoStart != input.AutoStart)
                site.ServerAutoStart = input.AutoStart;
            if (!Same(app.ApplicationPoolName, pool))
                app.ApplicationPoolName = pool;
            if (!string.Equals(root.PhysicalPath, directory, StringComparison.Ordinal))
                root.PhysicalPath = directory;
        }
        manager.CommitChanges();
    }

    public void DeleteSite(long id)
    {
        using var manager = Open();
        manager.Sites.Remove(FindSite(manager, id));
        manager.CommitChanges();
    }

    public void SetSiteRunning(long id, bool running)
    {
        using var manager = Open();
        var site = FindSite(manager, id);
        var target = running ? ServerState.Running : ServerState.Stopped;
        if (MapState(site.State) == target) return;
        var reported = running ? site.Start() : site.Stop();
        ConfirmState(m => FindSite(m, id).State, target, MapState(reported));
    }

    public void SaveBinding(long id, BindingInfo? previous, BindingInfo? input)
    {
        using var manager = Open();
        var site = FindSite(manager, id);
        var binding = previous is null ? null : site.Bindings.SingleOrDefault(item =>
            Same(item.Protocol, previous.Protocol) && Same(item.BindingInformation, previous.Information))
            ?? throw new InvalidOperationException("Este binding mudou. Atualize a lista antes de continuar.");

        if (binding is not null && !ReadBinding(binding).CanEdit)
            throw new InvalidOperationException("Este binding usa definições avançadas. Edite-o no IIS Manager.");
        if (input is null)
        {
            if (binding is null || site.Bindings.Count < 2)
                throw new InvalidOperationException("O site deve manter pelo menos um binding.");
            site.Bindings.Remove(binding);
        }
        else
        {
            CheckBinding(manager, id, binding, input);
            if (binding is not null && Same(binding.Protocol, input.Protocol))
            {
                binding.BindingInformation = input.Information;
                if (input.Certificate is { } certificate)
                {
                    binding.SslFlags = (SslFlags)input.SslFlags;
                    binding.CertificateStoreName = certificate.Store;
                    binding.CertificateHash = certificate.Hash;
                }
            }
            else
            {
                if (binding is not null)
                    site.Bindings.Remove(binding);
                if (input.Certificate is { } certificate)
                    site.Bindings.Add(input.Information, certificate.Hash, certificate.Store, (SslFlags)input.SslFlags);
                else
                    site.Bindings.Add(input.Information, input.Protocol);
            }
        }
        manager.CommitChanges();
    }

    public IReadOnlyList<CertificateInfo> Certificates()
    {
        var certificates = new List<CertificateInfo>();
        foreach (var storeName in new[] { "My", "WebHosting" })
        {
            using var store = new X509Store(storeName, StoreLocation.LocalMachine);
            try { store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); }
            catch (System.Security.Cryptography.CryptographicException) when (storeName == "WebHosting") { continue; }
            foreach (var certificate in store.Certificates)
            {
                using (certificate)
                {
                    if (!certificate.HasPrivateKey)
                        continue;
                    var name = certificate.GetNameInfo(X509NameType.SimpleName, false);
                    certificates.Add(new CertificateInfo(storeName, certificate.GetCertHash(),
                        $"{name} · {certificate.NotAfter:dd/MM/yyyy} · {certificate.Thumbprint[^8..]}"));
                }
            }
        }
        return certificates.OrderBy(certificate => certificate.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public void AddPool(string name, bool managed)
    {
        using var manager = Open();
        AddPool(manager, Rules.Name(name), managed);
        manager.CommitChanges();
    }

    public void RemovePool(string name)
    {
        using var manager = Open();
        var pool = FindPool(manager, name);
        if (manager.Sites.Any(site => site.Applications.Any(app => Same(app.ApplicationPoolName, name))))
            throw new InvalidOperationException("Este pool tem sites associados.");
        manager.ApplicationPools.Remove(pool);
        manager.CommitChanges();
    }

    public TlsState CheckTls(BindingInfo binding)
    {
        if (binding.Protocol != "https" || (binding.SslFlags & 2) != 0 || !binding.CertificateReadable)
            return TlsState.Unknown;
        if (binding.Certificate is not { } identity) return TlsState.Invalid;
        if (binding.BrowserUrl is not { } url) return TlsState.Unknown;
        try
        {
            using var store = new X509Store(identity.Store, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var certificates = store.Certificates;
            try
            {
                var certificate = certificates.OfType<X509Certificate2>().FirstOrDefault(candidate =>
                    string.Equals(candidate.Thumbprint, Convert.ToHexString(identity.Hash), StringComparison.OrdinalIgnoreCase));
                return certificate is null || !certificate.HasPrivateKey ? TlsState.Invalid
                    : CheckCertificate(certificate, binding.Host.Length == 0 ? null : url);
            }
            finally { foreach (var certificate in certificates) certificate.Dispose(); }
        }
        catch (Exception error) when (error is CryptographicException or UnauthorizedAccessException or ArgumentException)
        {
            return TlsState.Unknown;
        }
    }

    // Without a host name (IP or * bindings without SNI) any name is served, so only the chain and EKU are checked.
    internal static TlsState CheckCertificate(X509Certificate2 certificate, Uri? url)
    {
        if (url is not null && !certificate.MatchesHostname(url.IdnHost.Trim('[', ']'), allowCommonName: false))
            return TlsState.Invalid;
        using var chain = new X509Chain(useMachineContext: true);
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        return chain.Build(certificate) ? TlsState.Valid : TlsState.Invalid;
    }

    public void SetPoolRunning(string name, bool running)
    {
        using var manager = Open();
        var pool = FindPool(manager, name);
        var target = running ? ServerState.Running : ServerState.Stopped;
        if (MapState(pool.State) == target) return;
        var reported = running ? pool.Start() : pool.Stop();
        ConfirmState(m => FindPool(m, name).State, target, MapState(reported));
    }

    public RecycleOutcome RecyclePool(string name, bool skipInactive = false)
    {
        using var manager = Open();
        var pool = skipInactive
            ? manager.ApplicationPools.FirstOrDefault(candidate => Same(candidate.Name, name))
            : FindPool(manager, name);
        if (pool is null || (skipInactive && MapState(pool.State) is ServerState.Stopped or ServerState.Stopping))
            return RecycleOutcome.Skipped;
        var oldIds = pool.WorkerProcesses.Select(worker => worker.ProcessId).Where(id => id > 0).ToHashSet();
        var reported = pool.Recycle();
        if (oldIds.Count == 0)
        {
            ConfirmState(m => FindPool(m, name).State, ServerState.Running, MapState(reported));
            return RecycleOutcome.Idle;
        }
        var timer = Stopwatch.StartNew();
        do
        {
            using var check = Open();
            var observed = FindPool(check, name);
            if (observed.WorkerProcesses.Any(worker => worker.ProcessId > 0 && !oldIds.Contains(worker.ProcessId)
                    && worker.State == WorkerProcessState.Running))
                return RecycleOutcome.Replaced;
            Thread.Sleep(180);
        } while (timer.Elapsed < TimeSpan.FromSeconds(10));
        throw new InvalidOperationException("O IIS ainda não confirmou um novo processo para este pool.");
    }

    private void ConfirmState(Func<ServerManager, ObjectState> read, ServerState target, ServerState reported)
    {
        var timer = Stopwatch.StartNew();
        var observed = reported;
        do
        {
            using var check = Open();
            observed = ReadState(() => read(check));
            if (observed == target) return;
            Thread.Sleep(180);
        } while (timer.Elapsed < TimeSpan.FromSeconds(8));
        throw new InvalidOperationException(string.Format(Lang.Culture,
            Lang.T("Estado pretendido não confirmado. Último estado IIS: {0}."),
            Lang.T((observed == ServerState.Unknown ? reported : observed).Label())));
    }

    public IReadOnlyList<VariableInfo> Variables(string name)
    {
        using var manager = Open();
        return FindPool(manager, name).GetCollection("environmentVariables").Select(ReadVariable)
            .OrderBy(variable => variable.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public void SaveVariable(string pool, VariableInfo? previous, VariableInfo? input)
    {
        using var manager = Open();
        var variables = FindPool(manager, pool).GetCollection("environmentVariables");
        var element = previous is null ? null : variables.FirstOrDefault(item => Same(ReadVariable(item).Name, previous.Name));
        if (previous is not null && (element is null || ReadVariable(element).Value != previous.Value))
            throw new InvalidOperationException("A variável mudou. Volte a abrir o editor.");
        if (input is null)
        {
            if (element is not null) variables.Remove(element);
        }
        else
        {
            input = Rules.Variable(input.Name, input.Value);
            if (!Same(previous?.Name, input.Name) && variables.Any(item => Same(ReadVariable(item).Name, input.Name)))
                throw new InvalidOperationException("Já existe uma variável com esse nome no pool.");
            StoreVariable(variables, element, input);
        }
        manager.CommitChanges();
    }

    public VariableCopyTarget ReadVariableCopyTarget(long? id, string name)
    {
        using var manager = Open();
        return ReadVariableCopyTarget(manager, id, name);
    }

    public VariableCopyResult CopyVariables(VariableCopyTarget target, IReadOnlyList<VariableInfo> source, bool overwrite)
    {
        using var manager = Open();
        var current = ReadVariableCopyTarget(manager, target.Id, target.Site);
        if (target != current)
            throw new InvalidOperationException("O destino mudou. Volte a selecionar o site.");

        var variables = FindPool(manager, current.Pool).GetCollection("environmentVariables");
        var existing = variables.ToDictionary(item => (string)item["name"], StringComparer.OrdinalIgnoreCase);
        var (result, writes) = Rules.PlanVariableCopy(source,
            existing.ToDictionary(entry => entry.Key, entry => ReadVariable(entry.Value), StringComparer.OrdinalIgnoreCase), overwrite);
        if (!result.Changed) return result;
        try
        {
            foreach (var item in writes) StoreVariable(variables, existing.GetValueOrDefault(item.Name), item);
            manager.CommitChanges();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException
            or System.Runtime.InteropServices.COMException)
        {
            throw new InvalidOperationException("Não foi possível guardar as variáveis no pool de destino.");
        }
        return result;
    }

    private static VariableCopyTarget ReadVariableCopyTarget(ServerManager manager, long? id, string name)
    {
        var site = id is { } knownId ? FindSite(manager, knownId) : manager.Sites.FirstOrDefault(item => Same(item.Name, name));
        if (site is null || !Same(site.Name, name))
            throw new InvalidOperationException("O destino mudou. Volte a selecionar o site.");
        var pool = site.Applications["/"]?.ApplicationPoolName;
        if (string.IsNullOrEmpty(pool)) throw new InvalidOperationException("Sem application pool associado.");
        var actualPool = FindPool(manager, pool).Name;
        var count = manager.Sites.Count(item => item.Applications.Any(app => Same(app.ApplicationPoolName, actualPool)));
        return new VariableCopyTarget(site.Id, site.Name, actualPool, count);
    }

    private static void StoreVariable(ConfigurationElementCollection collection, ConfigurationElement? element, VariableInfo input)
    {
        if (element is not null && element.IsLocallyStored && (string)element["name"] == input.Name)
        {
            element["value"] = input.Value;
            return;
        }
        if (element is not null) collection.Remove(element);
        element = collection.CreateElement("add");
        element["name"] = input.Name;
        element["value"] = input.Value;
        collection.Add(element);
    }

    public RecycleSettings Recycling(string pool)
    {
        using var manager = Open();
        var restart = FindPool(manager, pool).Recycling.PeriodicRestart;
        return new RecycleSettings(restart.Time, restart.Schedule.Select(item => item.Time).Order().ToArray());
    }

    public void SaveRecycling(string pool, RecycleSettings settings)
    {
        using var manager = Open();
        var restart = FindPool(manager, pool).Recycling.PeriodicRestart;
        if (restart.Time != settings.Interval)
            restart.Time = settings.Interval;
        if (!restart.Schedule.Select(item => item.Time).Order().SequenceEqual(settings.Times.Order()))
        {
            restart.Schedule.Clear();
            foreach (var time in settings.Times.Distinct().Order())
                restart.Schedule.Add(time);
        }
        manager.CommitChanges();
    }

    private static Site FindSite(ServerManager manager, long id) => manager.Sites.FirstOrDefault(site => site.Id == id)
        ?? throw new InvalidOperationException("O site deixou de existir. Atualize a lista.");

    private static ApplicationPool FindPool(ServerManager manager, string name) =>
        manager.ApplicationPools.FirstOrDefault(pool => Same(pool.Name, name))
        ?? throw new InvalidOperationException($"O pool «{name}» deixou de existir.");

    private static void AddPool(ServerManager manager, string name, bool managed)
    {
        if (manager.ApplicationPools.Any(pool => Same(pool.Name, name)))
            throw new InvalidOperationException($"Já existe o pool «{name}». Selecione-o ou escolha outro nome.");
        var pool = manager.ApplicationPools.Add(name);
        pool.ManagedRuntimeVersion = managed ? "v4.0" : "";
        pool.ProcessModel.IdentityType = ProcessModelIdentityType.ApplicationPoolIdentity;
    }

    private static VariableInfo ReadVariable(ConfigurationElement item) => new((string)item["name"], (string)item["value"]);

    private static BindingInfo ReadBinding(Binding binding)
    {
        var parts = Regex.Match(binding.BindingInformation, @"^(.*):(\d+):([^:]*)$");
        var port = int.TryParse(parts.Groups[2].Value, out var number) ? number : 0;
        var flags = binding.Protocol == "https" ? (int)binding.SslFlags : 0;
        CertificateInfo? certificate = null;
        var readable = true;
        try
        {
            if (binding.Protocol == "https" && (flags & 2) == 0 && binding.CertificateHash is { Length: > 0 } hash)
            {
                var store = binding.CertificateStoreName ?? "My";
                certificate = new CertificateInfo(store, hash, $"Certificado atual · {Convert.ToHexString(hash)[^8..]}");
            }
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        { readable = false; }
        return new BindingInfo(binding.Protocol, parts.Groups[1].Value, port, parts.Groups[3].Value,
            flags, certificate, binding.BindingInformation, readable);
    }

    private static void CheckBinding(ServerManager manager, long? id, Binding? previous, BindingInfo input)
    {
        foreach (var site in manager.Sites)
        foreach (var binding in site.Bindings)
        {
            if (site.Id == id && previous is not null && Same(binding.Protocol, previous.Protocol)
                && Same(binding.BindingInformation, previous.BindingInformation))
                continue;
            if (Same(binding.Protocol, input.Protocol) && Same(binding.BindingInformation, input.Information))
                throw new InvalidOperationException($"Este binding já pertence ao site «{site.Name}».");
            if (input.Certificate is null || binding.Protocol != "https")
                continue;
            var other = ReadBinding(binding);
            var sameEndpoint = input.Port == other.Port && (input.SslFlags == 1
                ? (other.SslFlags & 1) != 0 && Same(input.Host, other.Host)
                : (other.SslFlags & 1) == 0 && Same(input.Address, other.Address));
            if (sameEndpoint && (other.Certificate is null || !Same(other.Certificate.Store, input.Certificate.Store)
                    || !other.Certificate.Hash.SequenceEqual(input.Certificate.Hash)))
                throw new InvalidOperationException($"O site «{site.Name}» já usa este endpoint TLS com outro certificado.");
        }
    }

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static ServerState ReadState(Func<ObjectState> read)
    {
        try
        {
            return MapState(read());
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return ServerState.Unknown;
        }
    }

    private static ServerState MapState(ObjectState state) => state switch
    {
        ObjectState.Started => ServerState.Running,
        ObjectState.Stopped => ServerState.Stopped,
        ObjectState.Starting => ServerState.Starting,
        ObjectState.Stopping => ServerState.Stopping,
        _ => ServerState.Unknown
    };
}
