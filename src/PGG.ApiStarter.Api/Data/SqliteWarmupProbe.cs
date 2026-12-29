using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PGG.ApiStarter.Core.Data;

namespace PGG.ApiStarter.Api.Data;

/// <summary>Applies <c>PRAGMA busy_timeout=5000;</c> on every opened SQLite connection to reduce transient lock errors.</summary>
public sealed class SqliteBusyTimeoutInterceptor : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        if (connection is SqliteConnection sqlite && !IsInMemory(sqlite.ConnectionString))
        {
            using SqliteCommand cmd = sqlite.CreateCommand();
            cmd.CommandText = "PRAGMA busy_timeout=5000;";
            cmd.ExecuteNonQuery();
        }
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (connection is SqliteConnection sqlite && !IsInMemory(sqlite.ConnectionString))
        {
            await using SqliteCommand cmd = sqlite.CreateCommand();
            cmd.CommandText = "PRAGMA busy_timeout=5000;";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal static bool IsInMemory(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return false;

        var csb = new SqliteConnectionStringBuilder(connectionString);
        return string.Equals(csb.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
            || csb.Mode == SqliteOpenMode.Memory;
    }
}

/// <summary>
/// SQLite warmup probe for zero-setup local runs and CI smoke tests.
/// Enables WAL mode on file-backed databases so concurrent readers do not block on writers.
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

        string? connectionString = db.Database.GetConnectionString();
        if (!SqliteBusyTimeoutInterceptor.IsInMemory(connectionString))
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync("PRAGMA synchronous=NORMAL;", cancellationToken).ConfigureAwait(false);
        }
    }
}
