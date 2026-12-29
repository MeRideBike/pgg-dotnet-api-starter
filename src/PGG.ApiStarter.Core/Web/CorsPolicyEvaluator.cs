using Microsoft.Extensions.Hosting;

namespace PGG.ApiStarter.Core.Web;

/// <summary>
/// Configuration-driven, fail-closed CORS origin evaluator captured directly as a singleton
/// (avoiding <c>BuildServiceProvider()</c> leaks inside ASP.NET Core origin callbacks).
/// </summary>
public sealed class CorsPolicyEvaluator
{
    private readonly HashSet<string> _exactOrigins;
    private readonly string[] _httpsDomainSuffixes;
    private readonly HashSet<string> _developmentOrigins;
    private readonly bool _isDevelopment;

    /// <summary>Initializes a new instance of <see cref="CorsPolicyEvaluator"/>.</summary>
    /// <param name="allowedOrigins">Exact allowed HTTP/HTTPS origins (e.g. <c>https://app.example.com</c>).</param>
    /// <param name="environment">Current host environment (gates development localhost origins).</param>
    /// <param name="httpsDomainSuffixes">Optional HTTPS-only domain suffixes matched on exact domain or dot boundary (e.g. <c>example.com</c>).</param>
    /// <param name="developmentOrigins">Optional localhost origins allowed strictly in Development.</param>
    public CorsPolicyEvaluator(
        IEnumerable<string>? allowedOrigins,
        IHostEnvironment environment,
        IEnumerable<string>? httpsDomainSuffixes = null,
        IEnumerable<string>? developmentOrigins = null)
    {
        ArgumentNullException.ThrowIfNull(environment);

        _isDevelopment = environment.IsDevelopment();
        _exactOrigins = NormalizeOrigins(allowedOrigins);
        _httpsDomainSuffixes = NormalizeSuffixes(httpsDomainSuffixes);
        _developmentOrigins = developmentOrigins is null
            ? new HashSet<string>(["http://localhost:5173", "https://localhost:5173"], StringComparer.OrdinalIgnoreCase)
            : NormalizeOrigins(developmentOrigins);
    }

    /// <summary>Returns the exact normalized origin allowlist configured for this evaluator.</summary>
    public IReadOnlyCollection<string> AllowedOrigins => _exactOrigins;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="origin"/> matches an exact configured origin,
    /// an allowed Development localhost origin, or an HTTPS-only configured domain suffix.
    /// </summary>
    public bool IsAllowedOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
            return false;

        string normalized = NormalizeCandidate(origin);
        if (normalized.Length == 0)
            return false;

        if (_exactOrigins.Contains(normalized))
            return true;

        if (_isDevelopment && _developmentOrigins.Contains(normalized))
            return true;

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        string host = uri.IdnHost.ToLowerInvariant();
        for (int i = 0; i < _httpsDomainSuffixes.Length; i++)
        {
            string suffix = _httpsDomainSuffixes[i];
            if (string.Equals(host, suffix, StringComparison.Ordinal) ||
                host.EndsWith("." + suffix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> NormalizeOrigins(IEnumerable<string>? origins)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (origins is null)
            return result;

        foreach (string raw in origins)
        {
            string normalized = NormalizeCandidate(raw);
            if (normalized.Length > 0)
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    private static string NormalizeCandidate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        string trimmed = raw.Trim().TrimEnd('/');
        if (trimmed == "*")
            return string.Empty;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
            return string.Empty;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        // Origins must not carry path, query, fragment, or userinfo components.
        if (!string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            (uri.AbsolutePath.Length > 0 && uri.AbsolutePath != "/"))
        {
            return string.Empty;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }

    private static string[] NormalizeSuffixes(IEnumerable<string>? suffixes)
    {
        if (suffixes is null)
            return [];

        var list = new List<string>();
        foreach (string raw in suffixes)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string cleaned = raw.Trim().TrimStart('.').TrimEnd('.').ToLowerInvariant();
            if (cleaned.Length > 0 && !cleaned.Contains('/', StringComparison.Ordinal) && cleaned.Contains('.', StringComparison.Ordinal))
            {
                list.Add(cleaned);
            }
        }

        return [.. list.Distinct(StringComparer.Ordinal)];
    }
}
