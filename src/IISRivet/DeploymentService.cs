using System.IO;
using System.Text.Json;

namespace IISRivet;

internal sealed record DeploymentPlan(string Repository, string Branch, string Workflow, string Artifact, int Minutes, bool Automatic, string HealthUrl);
internal sealed record DeploymentEvent(DateTimeOffset When, string State, string? Commit, string? Detail);
internal sealed record DeploymentStatus(DeploymentPlan? Plan, bool Running, bool TaskInstalled, string? Current, bool CanRollback, DeploymentEvent[] History);

internal interface IDeploymentService
{
    Task<DeploymentStatus> Status(SiteInfo site);
    Task Save(SiteInfo site, DeploymentPlan plan, GitHubProject project);
    Task Execute(SiteInfo site, bool rollback);
    Task Remove(SiteInfo site);
}

internal sealed class DeploymentService(RemoteIisProfile? profile, RemoteIisProfileStore? store, CancellationToken cancellation) : IDeploymentService
{
    private static readonly Lazy<string> Server = new(() => Script("Storage") + "\n" + Script("Manage"));
    private static readonly Lazy<string> Worker = new(() => Script("Storage") + "\n" + Script("Worker"));
    private static string Script(string name) => ReadResource(name + ".ps1");

    internal static string WorkflowExample(string branch, string artifact) => ReadResource("Example.yml")
        .Replace("branches: [main]", "branches: [" + JsonSerializer.Serialize(branch) + "]", StringComparison.Ordinal)
        .Replace("name: iis-package", "name: " + JsonSerializer.Serialize(artifact), StringComparison.Ordinal);

    private static string ReadResource(string name)
    {
        using var stream = typeof(DeploymentService).Assembly.GetManifestResourceStream($"IISRivet.Deployment.{name}")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public Task<DeploymentStatus> Status(SiteInfo site) => Request<DeploymentStatus>("Status", site);
    public async Task Save(SiteInfo site, DeploymentPlan plan, GitHubProject project)
    {
        var token = GitHubProjects.Token(project);
        await GitHubProjects.VerifyPlan(plan, token);
        await Request<bool>("Save", site, new { Plan = plan, Token = token, Worker = Worker.Value });
    }
    public Task Execute(SiteInfo site, bool rollback) => Request<bool>(rollback ? "Rollback" : "Run", site);
    public Task Remove(SiteInfo site) => Request<bool>("Remove", site);

    private Task<T> Request<T>(string operation, SiteInfo site, object? input = null) =>
        RemoteIis.ExecuteOnServer<T>(Server.Value, JsonSerializer.Serialize(new { Operation = operation, site.Id, site.Name, Input = input }),
            profile, store, cancellation);
}

internal sealed class DemoDeploymentService : IDeploymentService
{
    private readonly Dictionary<long, DeploymentStatus> states = new();

    public Task<DeploymentStatus> Status(SiteInfo site) =>
        Task.FromResult(states.GetValueOrDefault(site.Id) ?? new(null, false, false, null, false, []));
    public async Task Save(SiteInfo site, DeploymentPlan plan, GitHubProject project)
    {
        var current = await Status(site);
        states[site.Id] = current with { Plan = plan, TaskInstalled = true };
    }
    public Task Remove(SiteInfo site)
    {
        states.Remove(site.Id);
        return Task.CompletedTask;
    }

    public async Task Execute(SiteInfo site, bool rollback)
    {
        var current = await Status(site);
        const string exampleCommit = "34e54070035fb04914e94c05a5afb8edb438462d7";
        states[site.Id] = current with { Current = rollback ? null : exampleCommit, CanRollback = !rollback,
            History = [new(DateTimeOffset.Now, rollback ? "rolledback" : "published", rollback ? null : exampleCommit, null), .. current.History] };
    }
}
