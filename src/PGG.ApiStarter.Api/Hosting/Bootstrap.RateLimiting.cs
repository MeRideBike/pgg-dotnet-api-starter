using System.Security.Claims;
using System.Threading.RateLimiting;
using PGG.ApiStarter.Core.Web;

namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public static void ConfigureRateLimiting(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                context.HttpContext.Response.ContentType = "application/json";
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
                {
                    int seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                    context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                string? corrId = context.HttpContext.Items[CorrelationScopeMiddleware.ItemKey] as string;
                await context.HttpContext.Response
                    .WriteAsJsonAsync(ApiResponse.Fail("Rate limit exceeded.", corrId), cancellationToken: ct)
                    .ConfigureAwait(false);
            };

            static string PartitionByIdentityOrIp(HttpContext ctx)
            {
                string? raw =
                    ctx.User?.FindFirst("accountId")?.Value ??
                    ctx.User?.FindFirst("aid")?.Value ??
                    ctx.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value ??
                    ctx.User?.FindFirst("sub")?.Value;

                if (!string.IsNullOrWhiteSpace(raw) && ctx.User?.Identity?.IsAuthenticated == true)
                    return $"uid:{raw}";

                string ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return $"ip:{ip}";
            }

            options.AddPolicy(Policies.RateLimits.ReadStandard, httpContext =>
                RateLimitPartition.GetTokenBucketLimiter(
                    partitionKey: $"{Policies.RateLimits.ReadStandard}:{PartitionByIdentityOrIp(httpContext)}",
                    factory: _ => new TokenBucketRateLimiterOptions
                    {
                        TokenLimit = 60,
                        TokensPerPeriod = 60,
                        ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                        AutoReplenishment = true,
                        QueueLimit = 0
                    }));

            options.AddPolicy(Policies.RateLimits.WriteTight, httpContext =>
                RateLimitPartition.GetTokenBucketLimiter(
                    partitionKey: $"{Policies.RateLimits.WriteTight}:{PartitionByIdentityOrIp(httpContext)}",
                    factory: _ => new TokenBucketRateLimiterOptions
                    {
                        TokenLimit = 20,
                        TokensPerPeriod = 20,
                        ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                        AutoReplenishment = true,
                        QueueLimit = 0
                    }));

            options.AddPolicy(Policies.RateLimits.Strict, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"{Policies.RateLimits.Strict}:{PartitionByIdentityOrIp(httpContext)}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));
        });
    }
}
