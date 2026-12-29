using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Api.Models;
using PGG.ApiStarter.Core.Data;
using PGG.Diagnostics.AspNetCore.Logging;
using PGG.Diagnostics.AspNetCore.Tasks;

namespace PGG.ApiStarter.Api.Hosting;

/// <summary>
/// Sample <see cref="IRefreshTask"/> demonstrating <c>PGG.Diagnostics.AspNetCore</c>
/// <see cref="UniversalRefresher"/>, per-tick scoped <see cref="DbContext"/> resolution,
/// and AOT-safe <see cref="LoggerPrettyExtensions.LogObject{T}(ILogger, LogLevel, string, T, System.Text.Json.Serialization.Metadata.JsonTypeInfo{T})"/>.
/// </summary>
public sealed class HeartbeatRefreshTask(
    DatabaseWarmupState warmupState,
    IOptions<HeartbeatOptions> options,
    ILogger<HeartbeatRefreshTask> logger) : IRefreshTask
{
    private readonly HeartbeatOptions _options = options.Value;

    public string Name => "api-heartbeat";
    public TimeSpan Interval => _options.Interval;
    public TimeSpan? InitialDelay => _options.InitialDelay;

    public async Task ExecuteAsync(IServiceProvider scopedServices, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopedServices);

        int count = 0;
        bool ready = warmupState.IsReady;
        if (ready)
        {
            var db = scopedServices.GetRequiredService<StarterDbContext>();
            count = await db.Notes.CountAsync(cancellationToken).ConfigureAwait(false);
        }

        var snapshot = new HeartbeatSnapshot("pgg-api-starter", count, ready);
        logger.LogObject(LogLevel.Information, "API heartbeat snapshot", snapshot, StarterJsonContext.Default.HeartbeatSnapshot);
    }
}
