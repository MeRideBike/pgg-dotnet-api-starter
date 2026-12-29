using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using PGG.ApiStarter.Core.Web;

namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public const string SpaCorsPolicy = "spa";
    public const string HealthCorsPolicy = "HealthCors";

    public static void ConfigureConfigurationAndCors(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = 64 * 1024;
            options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
        });

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.MaxDepth = 64;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        builder.Services.AddRouting(options => options.LowercaseUrls = true);

        // Resolve IConfiguration after host build so late providers (e.g. WebApplicationFactory) are honored,
        // and capture the singleton evaluator directly so origin callbacks never call BuildServiceProvider().
        builder.Services.AddSingleton(static sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var env = sp.GetRequiredService<IHostEnvironment>();

            string[] configuredOrigins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];
            string[] configuredSuffixes = config.GetSection("Cors:DomainSuffixes").Get<string[]>() ?? [];
            string[]? devOrigins = config.GetSection("Cors:DevelopmentOrigins").Get<string[]>();

            return new CorsPolicyEvaluator(configuredOrigins, env, configuredSuffixes, devOrigins);
        });

        builder.Services.AddCors();
        builder.Services.AddOptions<CorsOptions>()
            .Configure<CorsPolicyEvaluator>(static (options, corsEvaluator) =>
            {
                options.AddPolicy(SpaCorsPolicy, policy => policy
                    .SetIsOriginAllowed(corsEvaluator.IsAllowedOrigin)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials());

                options.AddPolicy(HealthCorsPolicy, policy => policy
                    .SetIsOriginAllowed(corsEvaluator.IsAllowedOrigin)
                    .WithMethods("GET", "HEAD", "OPTIONS")
                    .AllowAnyHeader());
            });
    }
}
