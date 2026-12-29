using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Core.Data;
using PGG.Diagnostics.AspNetCore;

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

        int threadPeriodMs = smokeTest
            ? 100
            : builder.Configuration.GetValue("Diagnostics:ThreadWatchdog:PeriodMs", 2000);
        int threadInfoEveryN = smokeTest
            ? 1
            : builder.Configuration.GetValue("Diagnostics:ThreadWatchdog:InfoEveryNSamples", 15);

        builder.Services.AddThreadWatchdog(opts =>
        {
            opts.PeriodMs = threadPeriodMs;
            opts.InfoEveryNSamples = threadInfoEveryN;
        });

        int memPeriodMs = smokeTest
            ? 100
            : builder.Configuration.GetValue("Diagnostics:MemoryWatchdog:PeriodMs", 30000);
        double warnRssMb = builder.Configuration.GetValue("Diagnostics:MemoryWatchdog:WarnRssMb", 0d);
        double warnHeapMb = builder.Configuration.GetValue("Diagnostics:MemoryWatchdog:WarnHeapMb", 0d);

        builder.Services.AddMemoryWatchdog(opts =>
        {
            opts.PeriodMs = memPeriodMs;
            opts.WarnRssMb = warnRssMb;
            opts.WarnHeapMb = warnHeapMb;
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
