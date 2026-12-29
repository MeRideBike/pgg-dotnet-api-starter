using Microsoft.EntityFrameworkCore;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Core.Data;

namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public static void ConfigureDatabase(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        string connectionString = builder.Configuration.GetConnectionString("Default")
            ?? "Data Source=starter.db";

        builder.Services.AddDbContext<StarterDbContext>(options =>
        {
            options.UseSqlite(connectionString);
        });

        builder.Services.AddSingleton<DatabaseWarmupState>();
        builder.Services.AddOptions<DatabaseWarmupOptions>()
            .Bind(builder.Configuration.GetSection("DatabaseWarmup"));
        builder.Services.AddScoped<IDbWarmupProbe, SqliteWarmupProbe>();
        builder.Services.AddHostedService<DatabaseWarmupService>();
    }
}
