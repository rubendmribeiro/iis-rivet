using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Web.Administration;

namespace IISRivet;

internal static partial class IisLogs
{
    private const int EntriesPerSource = 300;
    private const int TailBytes = 512 * 1024;
    internal sealed record Route(string Path, string Pool);
    internal sealed record SiteRoute(long Id, string Name, string Directory, Route[] Routes);

    internal static IisLogResult Read(Func<ServerManager> open, LogScope scope, CancellationToken cancellation)
    {
        var notices = new List<string>();
        var files = new List<(string Directory, SiteRoute? Site)>();
        SiteRoute[] sites = [];
        try
        {
            using var manager = open();
            var log = manager.GetApplicationHostConfiguration().GetSection("system.applicationHost/log");
            sites = manager.Sites.Select(site => new SiteRoute(site.Id, site.Name, site.LogFile.Directory,
                site.Applications.Select(app => new Route(app.Path, app.ApplicationPoolName))
                    .OrderByDescending(app => app.Path.Length).ToArray())).ToArray();
            switch (log["centralLogFileMode"]?.ToString())
            {
                case "2": case "CentralW3C":
                    var directory = Environment.ExpandEnvironmentVariables((string)log.GetChildElement("centralW3CLogFile")["directory"]);
                    files.Add((directory, null));
                    files.Add((Path.Combine(directory, "W3SVC"), null));
                    break;
                case "1": case "CentralBinary":
                    notices.Add(Lang.T("O IIS usa logs binários centralizados. A vista HTTP requer ficheiros W3C."));
                    break;
                default:
                    foreach (var site in sites.Where(site => (scope.SiteId is null || scope.SiteId == site.Id) &&
                        (scope.Pool is null || site.Routes.Any(route => Same(route.Pool, scope.Pool)))))
                        files.Add((Path.Combine(Environment.ExpandEnvironmentVariables(site.Directory), $"W3SVC{site.Id}"), site));
                    break;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            notices.Add($"IIS: {error.Message}");
        }

        var http = new PriorityQueue<IisLogEntry, DateTimeOffset>();
        var events = new PriorityQueue<IisLogEntry, DateTimeOffset>();
        foreach (var (directory, site) in files)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                if (!Path.IsPathFullyQualified(directory)) continue;
                var recent = new DirectoryInfo(directory).EnumerateFiles("*.log")
                    .OrderByDescending(file => file.LastWriteTimeUtc).Take(3);
                foreach (var file in recent)
                {
                    cancellation.ThrowIfCancellationRequested();
                    try
                    {
                        foreach (var entry in ReadFile(file.FullName, site, sites))
                            Add(http, entry, scope, sites);
                    }
                    catch (FileNotFoundException) { }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    { notices.Add($"{file.Name}: {error.Message}"); }
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            { notices.Add($"{site?.Name ?? "W3C"}: {error.Message}"); }
        }
        foreach (var (channel, providers) in EventSources)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var clauses = string.Join(" or ", providers.Select(provider => $"Provider[@Name='{provider}']"));
                var query = new EventLogQuery(channel, PathType.LogName,
                    $"*[System[({clauses}) and TimeCreated[timediff(@SystemTime) <= 604800000]]]") { ReverseDirection = true };
                using var reader = new EventLogReader(query);
                for (var index = 0; index < 1500; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    using var record = reader.ReadEvent();
                    if (record is null) break;
                    if (record.TimeCreated is not { } when) continue;
                    var entry = ParseEvent(new DateTimeOffset(when), record.ProviderName ?? channel, record.Id,
                        record.Level, Description(record), record.ToXml(), sites);
                    Add(events, entry, scope, sites);
                }
            }
            catch (Exception error) when (error is EventLogException or UnauthorizedAccessException or System.Xml.XmlException)
            { notices.Add($"{channel}: {error.Message}"); }
        }
        return new IisLogResult(http.UnorderedItems.Concat(events.UnorderedItems).Select(item => item.Element)
            .OrderByDescending(entry => entry.When).ToArray(), notices.Distinct().Take(5).ToArray());
    }

    internal static readonly (string Channel, string[] Providers)[] EventSources =
    [
        ("System", ["Microsoft-Windows-WAS", "WAS", "Microsoft-Windows-IIS-W3SVC", "W3SVC",
            "Microsoft-Windows-IIS-IISReset", "IIS-IISReset"]),
        ("Application", ["Microsoft-Windows-IIS-W3SVC-WP", "IIS-W3SVC-WP", "Microsoft-Windows-IIS-Configuration",
            "IIS AspNetCore Module", "IIS AspNetCore Module V2", "Microsoft-Windows-IIS-APPHOSTSVC"])
    ];

    private static string? Description(EventRecord record)
    {
        try { return record.FormatDescription(); }
        catch (EventLogException) { return null; }
    }

    internal static void Add(PriorityQueue<IisLogEntry, DateTimeOffset> entries, IisLogEntry entry,
        LogScope scope, SiteRoute[] sites)
    {
        if (scope.ProblemsOnly && entry.Level is not (LogLevel.Warning or LogLevel.Error)) return;
        if (scope.Pool is not null && !Same(scope.Pool, entry.Pool)) return;
        if (scope.SiteId is { } siteId && entry.SiteId != siteId)
        {
            var relatedPool = entry.SiteId is null && entry.Source == LogSource.Events && entry.Pool is not null &&
                sites.Any(site => site.Id == siteId && site.Routes.Any(route => Same(route.Pool, entry.Pool)));
            if (!relatedPool) return;
        }
        if (entries.Count < EntriesPerSource) entries.Enqueue(entry, entry.When);
        else entries.EnqueueDequeue(entry, entry.When);
    }

    internal static IEnumerable<IisLogEntry> ReadFile(string path, SiteRoute? fixedSite, SiteRoute[] sites)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = stream.Length;
        var start = Math.Max(0, length - TailBytes);
        string? head = null;
        if (start > 0)
        {
            head = ReadSegment(stream, 8192);
            stream.Position = start - 1;
        }
        var tail = ReadSegment(stream, (int)Math.Min(TailBytes + 1, length));
        return ParseW3C(path, fixedSite, sites, head, tail, start > 0);
    }

    internal static IEnumerable<IisLogEntry> ParseW3C(string path, SiteRoute? fixedSite, SiteRoute[] sites,
        string? head, string tail, bool truncated)
    {
        string? header = null;
        if (head is not null)
        {
            using var linesOfHead = new StringReader(head);
            while (linesOfHead.ReadLine() is { } line)
                if (line.TrimStart('\uFEFF').StartsWith("#Fields:", StringComparison.OrdinalIgnoreCase))
                { header = line.TrimStart('\uFEFF'); break; }
        }
        var first = truncated ? tail.IndexOf('\n') + 1 : 0;
        var last = tail.LastIndexOf('\n');
        if (last < first) yield break;
        using var lines = new StringReader(tail[first..(last + 1)]);
        var fields = header is null ? [] : Split(header[8..]);
        while (lines.ReadLine() is { } raw)
        {
            var line = raw.TrimStart('\uFEFF');
            if (line.StartsWith("#Fields:", StringComparison.OrdinalIgnoreCase)) { fields = Split(line[8..]); continue; }
            if (line.Length == 0 || line[0] == '#' || fields.Length == 0) continue;
            var values = Split(line);
            if (values.Length != fields.Length) continue;
            string? Get(string name)
            {
                var index = Array.FindIndex(fields, field => Same(field, name));
                return index >= 0 && values[index] != "-" ? values[index] : null;
            }
            if (!DateTimeOffset.TryParseExact($"{Get("date")} {Get("time")}", "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var when)) continue;
            var siteKey = Get("s-sitename");
            var id = fixedSite?.Id ?? SiteId(siteKey);
            var site = fixedSite ?? sites.FirstOrDefault(candidate => id == candidate.Id || Same(candidate.Name, siteKey));
            var status = Get("sc-status");
            var subStatus = Get("sc-substatus");
            var code = status is not null && subStatus is not (null or "0") ? $"{status}.{subStatus}" : status ?? "HTTP";
            var level = int.TryParse(status, CultureInfo.InvariantCulture, out var httpStatus) ? httpStatus switch
            {
                >= 500 => LogLevel.Error, >= 400 => LogLevel.Warning, >= 200 and < 300 => LogLevel.Success, _ => LogLevel.Info
            } : LogLevel.Info;
            var uri = Get("cs-uri-stem");
            var message = string.Join(" ", new[] { Get("cs-method"), uri }.Where(value => value is not null));
            var details = string.Join(Environment.NewLine, fields.Zip(values)
                .Where(pair => pair.Second != "-" && !Same(pair.First, "cs(Cookie)") && !Same(pair.First, "cs(Authorization)"))
                .Select(pair => $"{pair.First}: {pair.Second}"));
            yield return new IisLogEntry(when, LogSource.Http, level, code, path, message, details,
                site?.Id ?? id, site?.Name ?? siteKey, PoolFor(site, uri));
        }
    }

    private static string ReadSegment(Stream stream, int length)
    {
        var bytes = new byte[length];
        return Encoding.UTF8.GetString(bytes, 0, stream.ReadAtLeast(bytes, length, throwOnEndOfStream: false));
    }

    private static string[] Split(string text) => text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

    internal static IisLogEntry ParseEvent(DateTimeOffset when, string provider, int id, byte? severity,
        string? description, string xml, SiteRoute[] sites)
    {
        var root = XElement.Parse(xml);
        var data = root.Element(root.Name.Namespace + "EventData")?.Elements(root.Name.Namespace + "Data").ToArray() ?? [];
        string? Value(params string[] names) => data.FirstOrDefault(item =>
            names.Any(name => Same(name, (string?)item.Attribute("Name"))))?.Value;
        var pool = Value("AppPoolID", "AppPoolName", "ApplicationPool", "ApplicationPoolName", "PoolName");
        var siteKey = Value("SiteID", "SiteName");
        var siteId = SiteId(siteKey);
        string? route = null;
        foreach (var item in data)
        {
            var appPath = IisApplicationPath().Match(item.Value);
            if (!appPath.Success) continue;
            siteId ??= SiteId(appPath.Groups[1].Value);
            route = appPath.Groups[2].Success ? appPath.Groups[2].Value : "/";
            break;
        }
        var site = sites.FirstOrDefault(candidate => candidate.Id == siteId || Same(candidate.Name, siteKey));
        pool ??= PoolFor(site, route);
        var level = severity switch { 1 or 2 => LogLevel.Error, 3 => LogLevel.Warning, _ => LogLevel.Info };
        var properties = data.Select(item => item.Attribute("Name") is { } name ? $"{name.Value}: {item.Value}" : item.Value);
        var detail = string.Join(Environment.NewLine, new[] { description }.Concat(properties).Where(value => !string.IsNullOrWhiteSpace(value)));
        return new IisLogEntry(when, LogSource.Events, level, id.ToString(CultureInfo.InvariantCulture), provider,
            description ?? data.FirstOrDefault()?.Value ?? provider, detail, site?.Id ?? siteId, site?.Name ?? siteKey, pool);
    }

    private static long? SiteId(string? value)
    {
        if (value?.StartsWith("W3SVC", StringComparison.OrdinalIgnoreCase) == true) value = value[5..];
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    private static string? PoolFor(SiteRoute? site, string? path)
    {
        if (site is null) return null;
        if (path?.StartsWith('/') == true)
            return site.Routes.FirstOrDefault(route => route.Path == "/" || Same(path, route.Path) ||
                path.StartsWith(route.Path + "/", StringComparison.OrdinalIgnoreCase))?.Pool;
        var known = site.Routes.Select(route => route.Pool).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return known.Length == 1 ? known[0] : null;
    }

    private static bool Same(string? left, string? right) => left is not null && right is not null &&
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"/LM/W3SVC/(\d+)/ROOT((?:/[^\s'\""<>]*)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IisApplicationPath();
}
