using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Core.Data;

namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public static void ConfigureDatabase(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton<SqliteBusyTimeoutInterceptor>();
        builder.Services.AddDbContext<StarterDbContext>((sp, options) =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            string connectionString = config.GetConnectionString("Default")
                ?? "Data Source=starter.db";

            options.UseSqlite(connectionString)
                .AddInterceptors(sp.GetRequiredService<SqliteBusyTimeoutInterceptor>());
        });

        builder.Services.AddSingleton<DatabaseWarmupState>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<DatabaseWarmupOptions>, DatabaseWarmupOptionsValidator>());
        builder.Services.AddOptions<DatabaseWarmupOptions>()
            .Configure<IConfiguration>(static (opts, config) =>
            {
                config.GetSection("DatabaseWarmup").Bind(opts);
            })
            .ValidateOnStart();
        builder.Services.AddScoped<IDbWarmupProbe, SqliteWarmupProbe>();
        builder.Services.AddHostedService<DatabaseWarmupService>();
    }
}
