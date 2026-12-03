using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IISRivet;

internal sealed record GitHubProject(string Repository, string Login, byte[] Secret)
{
    public override string ToString() => Repository;
}

internal sealed partial class GitHubProjects(bool demo)
{
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IIS Rivet", "github");
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryFormat();

    public GitHubProject[] List()
    {
        if (demo) return [new("example/website", "example", [])];
        if (!Directory.Exists(DirectoryPath)) return [];
        return Directory.EnumerateFiles(DirectoryPath, "*.json").Select(ReadProject).OfType<GitHubProject>()
            .OrderBy(item => item.Repository, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static GitHubProject? ReadProject(string path)
    {
        try
        {
            var project = JsonSerializer.Deserialize<GitHubProject>(File.ReadAllText(path));
            return project is { Repository: not null, Login.Length: > 0, Secret.Length: > 0 } &&
                RepositoryFormat().IsMatch(project.Repository) &&
                string.Equals(Path.GetFileName(path), Path.GetFileName(ProjectPath(project.Repository)), StringComparison.OrdinalIgnoreCase)
                ? project : null;
        }
        catch (Exception error) when (error is JsonException or FileNotFoundException) { return null; }
    }

    public async Task Connect(string repository, string token)
    {
        repository = ValidateRepository(repository);
        if (!token.StartsWith("github_pat_", StringComparison.Ordinal) || token.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Use um token fine-grained do GitHub.");
        if (demo) return;
        var user = await Get("user", token);
        var project = await Get($"repos/{repository}", token);
        var canonical = ValidateRepository(project.GetProperty("full_name").GetString() ?? "");
        if (!string.Equals(repository, canonical, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("O GitHub devolveu outro repositório.");
        await Get($"repos/{canonical}/actions/workflows?per_page=1", token);
        var clear = Encoding.UTF8.GetBytes(token);
        byte[] cipher;
        try { cipher = ProtectedData.Protect(clear, Entropy(canonical), DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
        Directory.CreateDirectory(DirectoryPath);
        var path = ProjectPath(canonical);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new GitHubProject(canonical, user.GetProperty("login").GetString()!, cipher)));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public static async Task VerifyPlan(DeploymentPlan plan, string token)
    {
        if (string.IsNullOrWhiteSpace(plan.Branch) ||
            !Regex.IsMatch(plan.Workflow, @"^(?:[0-9]+|[A-Za-z0-9_-][A-Za-z0-9._-]{0,120}\.ya?ml)$", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Indique uma branch e um workflow válidos.");
        var repository = ValidateRepository(plan.Repository);
        await Get($"repos/{repository}/branches/{Uri.EscapeDataString(plan.Branch)}", token);
        var workflow = await Get($"repos/{repository}/actions/workflows/{Uri.EscapeDataString(plan.Workflow)}", token);
        if (workflow.GetProperty("state").GetString() != "active")
            throw new InvalidOperationException("O workflow selecionado está inativo.");
    }

    public static string Token(GitHubProject project)
    {
        var clear = ProtectedData.Unprotect(project.Secret, Entropy(project.Repository), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    public void Forget(GitHubProject project)
    {
        if (!demo) File.Delete(ProjectPath(project.Repository));
    }

    private static async Task<JsonElement> Get(string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/" + path);
        request.Headers.UserAgent.ParseAdd("IISRivet");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Client.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(MainWindow.Format("A ligação ao GitHub falhou (HTTP {0}).", (int)response.StatusCode));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string ValidateRepository(string repository)
    {
        repository = repository.Trim();
        if (!RepositoryFormat().IsMatch(repository) || repository[(repository.IndexOf('/') + 1)..] is "." or "..")
            throw new InvalidOperationException("Indique o repositório no formato proprietário/repositório.");
        return repository;
    }

    private static string ProjectPath(string repository) => Path.Combine(DirectoryPath,
        Convert.ToHexString(SHA256.HashData(Entropy(repository))) + ".json");
    private static byte[] Entropy(string repository) => Encoding.UTF8.GetBytes("IISRivet GitHub " + repository.ToUpperInvariant());
}
