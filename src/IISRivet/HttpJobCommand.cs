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

    public static string Arguments(HttpJob request)
    {
        var token = request.Header.Length == 0 ? "" :
            "$token = [Environment]::GetEnvironmentVariable(" + Literal(request.EnvironmentVariable) + ", 'Machine');" +
            "if ([string]::IsNullOrWhiteSpace($token) -or $token.Contains([char]13) -or $token.Contains([char]10)) { exit 2 };" +
            "$p.Headers = @{ " + Literal(request.Header) + " = $token };";
        var script = "$ErrorActionPreference = 'Stop';try {" +
            "$p = @{ Uri = " + Literal(request.Url) + "; Method = '" + request.Method +
            "'; UseBasicParsing = $true; TimeoutSec = 240; MaximumRedirection = 0 };" +
            token + "$response = Invoke-WebRequest @p;" +
            "if ([int]$response.StatusCode -lt 200 -or [int]$response.StatusCode -ge 300) { exit 1 };exit 0" +
            "} catch { exit 1 }";
        return "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }

    private static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
