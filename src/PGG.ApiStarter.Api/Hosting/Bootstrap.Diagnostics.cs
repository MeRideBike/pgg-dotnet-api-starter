using PGG.ApiStarter.Core.Data;
using PGG.Diagnostics.AspNetCore;
using PGG.Diagnostics.AspNetCore.Memory;
using PGG.Diagnostics.AspNetCore.Threads;

namespace PGG.ApiStarter.Api.Hosting;

public sealed class HeartbeatOptions
{
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(2);
}

public static partial class Bootstrap
{
    public static void ConfigureDiagnostics(this WebApplicationBuilder builder, bool smokeTest = false)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.ClearProviders();
        builder.Logging.AddPggSpacerConsole(builder.Configuration.GetSection("Diagnostics:Console"));

        builder.Services.AddPggRequestLogging(builder.Configuration.GetSection("Diagnostics:RequestLogging"));

        builder.Services.AddThreadWatchdog();
        builder.Services.AddOptions<ThreadWatchOptions>()
            .Configure<IConfiguration>((opts, config) =>
            {
                config.GetSection("Diagnostics:ThreadWatchdog").Bind(opts);
                if (smokeTest)
                {
                    opts.PeriodMs = 100;
                    opts.InfoEveryNSamples = 1;
                }
            });

        builder.Services.AddMemoryWatchdog();
        builder.Services.AddOptions<MemoryWatchOptions>()
            .Configure<IConfiguration>((opts, config) =>
            {
                config.GetSection("Diagnostics:MemoryWatchdog").Bind(opts);
                if (smokeTest)
                {
                    opts.PeriodMs = 100;
                }
            });

        builder.Services.AddOptions<HeartbeatOptions>().Configure(opts =>
        {
            if (smokeTest)
            {
                opts.InitialDelay = TimeSpan.FromMilliseconds(20);
                opts.Interval = TimeSpan.FromMilliseconds(100);
            }
        });

        builder.Services.AddUniversalRefresher(opts =>
        {
            if (smokeTest)
            {
                opts.MaxStartupJitterMs = 10;
            }
        });
        builder.Services.AddRefreshTask<HeartbeatRefreshTask>();
    }
}
