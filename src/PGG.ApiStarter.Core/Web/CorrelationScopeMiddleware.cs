using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace PGG.ApiStarter.Core.Web;

/// <summary>
/// Middleware that sanitizes inbound <c>X-Correlation-Id</c> headers, echoes the safe correlation ID
/// on the HTTP response, stores it in <see cref="HttpContext.Items"/>, and opens a structured log scope.
/// </summary>
public sealed class CorrelationScopeMiddleware
{
    /// <summary>HTTP header name inspected and echoed for request correlation.</summary>
    public const string HeaderName = "X-Correlation-Id";

    /// <summary><see cref="HttpContext.Items"/> key containing the sanitized correlation identifier.</summary>
    public const string ItemKey = "PGG.CorrelationId";

    /// <summary>Maximum accepted correlation identifier length.</summary>
    public const int MaxLength = 64;

    private readonly RequestDelegate _next;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of <see cref="CorrelationScopeMiddleware"/>.</summary>
    public CorrelationScopeMiddleware(RequestDelegate next, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _next = next;
        _logger = loggerFactory.CreateLogger("CorrelationScope");
    }

    /// <summary>Processes an HTTP request inside a sanitized logging scope.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string? rawHeader = context.Request.Headers[HeaderName].FirstOrDefault();
        string correlationId = SanitizeCorrelationId(rawHeader, context.TraceIdentifier);

        context.Items[ItemKey] = correlationId;
        context.Response.OnStarting(static state =>
        {
            var (ctx, corrId) = ((HttpContext, string))state;
            ctx.Response.Headers[HeaderName] = corrId;
            return Task.CompletedTask;
        }, (context, correlationId));

        string? accountId =
            context.User?.FindFirst("accountId")?.Value ??
            context.User?.FindFirst("aid")?.Value ??
            context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value ??
            context.User?.FindFirst("sub")?.Value;

        string? safeAccountId = string.IsNullOrEmpty(accountId) ? null : SanitizeScopeValue(accountId);

        var scope = new CorrelationLogScope(correlationId, safeAccountId);

        using (_logger.BeginScope(scope))
        {
            await _next(context).ConfigureAwait(false);
        }
    }

    private sealed class CorrelationLogScope(string correlationId, string? accountId)
        : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly KeyValuePair<string, object?>[] _items = accountId is null
            ? [new("corrId", correlationId)]
            : [new("corrId", correlationId), new("accountId", accountId)];

        public int Count => _items.Length;
        public KeyValuePair<string, object?> this[int index] => _items[index];

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<string, object?>>)_items).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _items.GetEnumerator();

        public override string ToString() =>
            accountId is null ? $"corrId={correlationId}" : $"corrId={correlationId} accountId={accountId}";
    }

    /// <summary>
    /// Validates and normalizes an untrusted correlation ID to safe printable ASCII (<c>[A-Za-z0-9._:/-]</c>),
    /// capped at <see cref="MaxLength"/> characters; falls back to <paramref name="fallback"/> when empty or invalid.
    /// </summary>
    public static string SanitizeCorrelationId(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return TruncateAndSanitizeFallback(fallback);

        string trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxLength)
            return TruncateAndSanitizeFallback(fallback);

        for (int i = 0; i < trimmed.Length; i++)
        {
            if (!IsSafeTokenChar(trimmed[i]))
                return TruncateAndSanitizeFallback(fallback);
        }

        return trimmed;
    }

    private static string TruncateAndSanitizeFallback(string fallback)
    {
        if (string.IsNullOrEmpty(fallback))
            return Guid.NewGuid().ToString("N");

        int len = Math.Min(fallback.Length, MaxLength);
        Span<char> buffer = stackalloc char[len];
        for (int i = 0; i < len; i++)
        {
            buffer[i] = IsSafeTokenChar(fallback[i]) ? fallback[i] : '-';
        }

        return new string(buffer);
    }

    private static string SanitizeScopeValue(string value)
    {
        int len = Math.Min(value.Length, MaxLength);
        Span<char> buffer = stackalloc char[len];
        for (int i = 0; i < len; i++)
        {
            char c = value[i];
            buffer[i] = IsSafeLogChar(c) ? c : ' ';
        }

        return new string(buffer);
    }

    private static bool IsSafeTokenChar(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')
            or '.' or '_' or '-' or ':' or '/';

    private static bool IsSafeLogChar(char c) =>
        c >= 0x20 && c != 0x7F && c is not (>= '\u0080' and <= '\u009F')
            and not '\u2028' and not '\u2029'
            and not (>= '\u202A' and <= '\u202E')
            and not (>= '\u2066' and <= '\u2069')
            and not '\u200E' and not '\u200F';
}

/// <summary>Pipeline extension methods for <see cref="CorrelationScopeMiddleware"/>.</summary>
public static class CorrelationScopeExtensions
{
    /// <summary>Adds <see cref="CorrelationScopeMiddleware"/> to the ASP.NET Core request pipeline.</summary>
    public static IApplicationBuilder UseCorrelationScope(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<CorrelationScopeMiddleware>();
    }
}
