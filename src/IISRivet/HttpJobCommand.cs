using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IISRivet;

internal sealed record HttpJobRegistration(string Name, HttpJob Request);

internal static partial class HttpJobCommand
{
    private const string Prefix = "IISRivet:http:v1:";

    [GeneratedRegex(@"^[A-Za-z0-9!#$%&'*+.^_`|~-]+$")]
    private static partial Regex HeaderName();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex VariableName();

    public static HttpJob Validate(HttpJob request)
    {
        var target = request.Url.Trim();
        if (request.SiteId < 1 || target.Length > 2048 || target.Any(char.IsControl)
            || !Uri.TryCreate(target, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException("Indique um URL HTTP ou HTTPS válido, sem credenciais nem fragmento.");
        if (request.Method is not ("GET" or "POST"))
            throw new InvalidOperationException("Selecione GET ou POST.");
        var header = request.Header.Trim();
        var variable = request.EnvironmentVariable.Trim();
        if ((header.Length != 0 || variable.Length != 0) &&
            (header.Length > 100 || variable.Length > 100 || !HeaderName().IsMatch(header) || !VariableName().IsMatch(variable)))
            throw new InvalidOperationException("Indique um cabeçalho HTTP e o nome da variável de ambiente de máquina.");
        return request with { Url = uri.AbsoluteUri, Header = header, EnvironmentVariable = variable };
    }

    public static string MachineVariable(string name)
    {
        name = name.Trim();
        if (name.Length > 100 || !VariableName().IsMatch(name))
            throw new InvalidOperationException("Indique um cabeçalho HTTP e o nome da variável de ambiente de máquina.");
        return name;
    }

    public static string Describe(JobInput input) => Prefix + JsonSerializer.Serialize(new HttpJobRegistration(input.Name, input.Http!));

    public static HttpJobRegistration? ReadRegistration(string? value)
    {
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        try
        {
            var data = JsonSerializer.Deserialize<HttpJobRegistration>(value[Prefix.Length..]);
            if (data is not { Name.Length: > 0, Request: { Url: not null, Method: not null, Header: not null, EnvironmentVariable: not null } })
                return null;
            return data with { Request = Validate(data.Request) };
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
    }

    // HTTPS requests to the server itself (localhost, 127.0.0.0/8, ::1) accept the IIS certificate: it usually names
    // the public site rather than localhost, and the request never leaves the machine. Other URLs keep full validation.
    public static bool TrustsLocalCertificate(HttpJob request) =>
        Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsLoopback;

    // Tasks created by 0.5.0 and earlier have the legacy arguments; they stay editable and are rewritten on save.
    public static bool Matches(HttpJob request, string? arguments) =>
        arguments == Arguments(request) || arguments == Arguments(request, legacy: true);

    public static string NewToken() => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Arguments(HttpJob request) => Arguments(request, legacy: false);

    private static string Arguments(HttpJob request, bool legacy)
    {
        var token = request.Header.Length == 0 ? "" :
            "$token = [Environment]::GetEnvironmentVariable(" + Literal(request.EnvironmentVariable) + ", 'Machine');" +
            "if ([string]::IsNullOrWhiteSpace($token) -or $token.Contains([char]13) -or $token.Contains([char]10)) { exit 2 };" +
            "$p.Headers = @{ " + Literal(request.Header) + " = $token };";
        var trust = legacy || !TrustsLocalCertificate(request) ? "" :
            "Add-Type -TypeDefinition 'public static class IISRivetLoopback { public static bool Accept(object s, " +
            "System.Security.Cryptography.X509Certificates.X509Certificate c, System.Security.Cryptography.X509Certificates.X509Chain h, " +
            "System.Net.Security.SslPolicyErrors e) { return true; } }';" +
            "[Net.ServicePointManager]::ServerCertificateValidationCallback = [Delegate]::CreateDelegate(" +
            "[Net.Security.RemoteCertificateValidationCallback], [IISRivetLoopback].GetMethod('Accept'));";
        var script = "$ErrorActionPreference = 'Stop';try {" + trust +
            "$p = @{ Uri = " + Literal(request.Url) + "; Method = '" + request.Method +
            "'; UseBasicParsing = $true; TimeoutSec = 240; MaximumRedirection = 0 };" +
            token + "$response = Invoke-WebRequest @p;" +
            "if ([int]$response.StatusCode -lt 200 -or [int]$response.StatusCode -ge 300) { exit 1 };exit 0" +
            "} catch { exit 1 }";
        return "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }

    // PowerShell also closes single-quoted strings on U+2018 to U+201B, which an IDN host can keep.
    private static string Literal(string value) => "'" + SingleQuotes().Replace(value, "$0$0") + "'";

    [GeneratedRegex("['‘-‛]")]
    private static partial Regex SingleQuotes();
}
