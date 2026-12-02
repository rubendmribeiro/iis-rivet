using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IISRivet;

internal sealed record ReleaseUpdate(Version Version, Uri Download, byte[] Digest, long Size);

internal static partial class ReleaseUpdates
{
    internal const string Repository = "rubendmribeiro/iis-rivet";
    private const string Asset = "IISRivet.exe";
    private const long MaximumSize = 32 * 1024 * 1024;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(18) };
    internal static Version Installed { get; } = Normalize(typeof(ReleaseUpdates).Assembly.GetName().Version!);

    [GeneratedRegex(@"^v[0-9]+\.[0-9]+\.[0-9]+$")]
    private static partial Regex TagFormat();

    static ReleaseUpdates() => Client.DefaultRequestHeaders.UserAgent.ParseAdd($"IISRivet/{Installed}");

    internal static async Task<ReleaseUpdate?> CheckAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Client.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return Read(await response.Content.ReadAsStringAsync(), Installed);
    }

    internal static ReleaseUpdate? Read(string json, Version installed)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;
        var tag = root.GetProperty("tag_name").GetString();
        if (tag is null || !TagFormat().IsMatch(tag) || !Version.TryParse(tag[1..], out var version) || version <= Normalize(installed))
            return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != Asset || asset.GetProperty("state").GetString() != "uploaded") continue;
            var size = asset.GetProperty("size").GetInt64();
            var expected = $"https://github.com/{Repository}/releases/download/{tag}/{Asset}";
            var url = asset.GetProperty("browser_download_url").GetString();
            var digest = asset.GetProperty("digest").GetString();
            if (!string.Equals(url, expected, StringComparison.OrdinalIgnoreCase) || size is < 1 or > MaximumSize ||
                digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71)
                break;
            return new ReleaseUpdate(version, new Uri(expected), Convert.FromHexString(digest[7..]), size);
        }
        throw new InvalidDataException("A release não contém um executável verificável.");
    }

    internal static async Task DownloadAsync(ReleaseUpdate update, string destination)
    {
        if (string.Equals(Path.GetFullPath(destination), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Escolha outro ficheiro. O executável atual está em uso.");
        var pending = Path.Combine(Path.GetDirectoryName(destination)!, $".iis-rivet-{Guid.NewGuid():N}.part");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            using var response = await Client.GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                await CopyVerifiedAsync(source, output, update, timeout.Token);
            File.Move(pending, destination, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    internal static async Task CopyVerifiedAsync(Stream source, Stream destination, ReleaseUpdate update, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long length = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, token)) > 0)
        {
            length += count;
            if (length > update.Size) throw InvalidDownload();
            hash.AppendData(buffer, 0, count);
            await destination.WriteAsync(buffer.AsMemory(0, count), token);
        }
        if (length != update.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), update.Digest))
            throw InvalidDownload();
    }

    private static InvalidDataException InvalidDownload() => new("O ficheiro transferido não corresponde à release.");
    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
}
