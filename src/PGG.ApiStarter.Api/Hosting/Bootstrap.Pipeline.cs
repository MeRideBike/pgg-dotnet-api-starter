using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Diagnostics;
using PGG.ApiStarter.Api.Endpoints;
using PGG.ApiStarter.Core.Data;
using PGG.ApiStarter.Core.Web;
using PGG.Diagnostics.AspNetCore;

namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public static void ConfigureStarterPipeline(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseForwardedHeaders();
        app.UseSecurityHeaders();
        app.ConfigureGlobalExceptionHandlerWithCors();
        // NOTE: When adding authentication (e.g. OIDC/JWT), place app.UseAuthentication()
        // BEFORE UseCorrelationScope() and UseRateLimiter() (keeping UseCors before UseRateLimiter
        // so 429 responses retain CORS headers).
        app.UseCorrelationScope();
        app.UsePggRequestLogging();
        app.UseCors(SpaCorsPolicy);
        app.UseRateLimiter();
        app.UseAuthorization();
    }

    public static void ConfigureGlobalExceptionHandlerWithCors(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var cors = app.Services.GetRequiredService<CorsPolicyEvaluator>();

        app.UseExceptionHandler(handlerApp =>
        {
            handlerApp.Run(async context =>
            {
                // Re-apply security headers because ExceptionHandlerMiddleware clears response headers.
                ApplySecurityHeaders(context.Response);

                string origin = context.Request.Headers.Origin.ToString();
                Endpoint? originalEndpoint = context.Features.Get<IExceptionHandlerFeature>()?.Endpoint;
                bool corsDisabled = originalEndpoint?.Metadata.GetMetadata<IDisableCorsAttribute>() is not null;
                string? policyName = originalEndpoint?.Metadata.GetMetadata<IEnableCorsAttribute>()?.PolicyName;

                if (!corsDisabled && !string.IsNullOrWhiteSpace(origin) && cors.IsAllowedOrigin(origin))
                {
                    context.Response.Headers.AccessControlAllowOrigin = origin;
                    context.Response.Headers.Append("Vary", "Origin");

                    if (string.Equals(policyName, SpaCorsPolicy, StringComparison.Ordinal))
                    {
                        context.Response.Headers.AccessControlAllowCredentials = "true";
                    }
                }

                string? corrId = context.Items[CorrelationScopeMiddleware.ItemKey] as string;
                if (!string.IsNullOrEmpty(corrId))
                {
                    context.Response.Headers[CorrelationScopeMiddleware.HeaderName] = corrId;
                }

                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json";
                await context.Response
                    .WriteAsJsonAsync(ApiResponse.Fail("Internal server error.", corrId))
                    .ConfigureAwait(false);
            });
        });
    }

    public static void UseSecurityHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.Use(static (context, next) =>
        {
            ApplySecurityHeaders(context.Response);
            return next();
        });
    }

    private static void ApplySecurityHeaders(HttpResponse response)
    {
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.XFrameOptions = "DENY";
        response.Headers["Referrer-Policy"] = "no-referrer";
    }

    public static void MapStarterEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapConfiguredOpenApi();

        app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
            .RequireCors(HealthCorsPolicy)
            .AllowAnonymous();

        app.MapGet("/readyz", (DatabaseWarmupState warmup) =>
            {
                DatabaseWarmupSnapshot snap = warmup.GetSnapshot();
                if (snap.IsReady)
                {
                    return Results.Ok(new { status = "ready", attempts = snap.Attempts });
                }

                // Do not expose raw exception messages to anonymous readiness callers.
                return Results.Json(
                    new { status = "warming_up", attempts = snap.Attempts },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .RequireCors(HealthCorsPolicy)
            .AllowAnonymous();

        app.MapNoteEndpoints();
    }
}
