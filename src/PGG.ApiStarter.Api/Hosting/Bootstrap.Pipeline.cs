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
        app.ConfigureGlobalExceptionHandlerWithCors();
        app.UseSecurityHeaders();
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
                string origin = context.Request.Headers.Origin.ToString();
                if (!string.IsNullOrWhiteSpace(origin) && cors.IsAllowedOrigin(origin))
                {
                    context.Response.Headers.AccessControlAllowOrigin = origin;
                    context.Response.Headers.Append("Vary", "Origin");
                    context.Response.Headers.AccessControlAllowCredentials = "true";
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
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.XFrameOptions = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            return next();
        });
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
