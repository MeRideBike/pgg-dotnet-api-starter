using Microsoft.EntityFrameworkCore;
using PGG.ApiStarter.Core.Data;

namespace PGG.ApiStarter.Api.Data;

/// <summary>
/// SQLite warmup probe for zero-setup local runs and CI smoke tests.
/// Replace <see cref="Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade.EnsureCreatedAsync"/>
/// with <see cref="RelationalDatabaseFacadeExtensions.MigrateAsync"/> when deploying against SQL Server or PostgreSQL migrations.
/// </summary>
public sealed class SqliteWarmupProbe : IDbWarmupProbe
{
    public async Task WarmupAsync(IServiceProvider scopedServices, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopedServices);

        var db = scopedServices.GetRequiredService<StarterDbContext>();
        await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        if (!await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Database connectivity probe returned false.");
        }
    }
}
