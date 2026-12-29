using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace PGG.ApiStarter.Core.Data;

/// <summary>
/// Helpers for executing EF Core transactions safely under retryable execution strategies
/// (for example, when <c>EnableRetryOnFailure</c> is enabled on SQL Server or PostgreSQL).
/// </summary>
public static class DbExecutionExtensions
{
    /// <summary>
    /// Executes <paramref name="work"/> inside a database transaction wrapped by the context's
    /// configured <see cref="IExecutionStrategy"/>. The caller is responsible for committing
    /// the supplied <see cref="IDbContextTransaction"/> inside <paramref name="work"/>.
    /// </summary>
    /// <typeparam name="TDbContext">Concrete <see cref="DbContext"/> type.</typeparam>
    /// <typeparam name="TResult">Return value type.</typeparam>
    /// <param name="db">Target database context (must not already have an active transaction).</param>
    /// <param name="work">Transactional delegate that commits the transaction before returning.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The value returned by <paramref name="work"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a transaction is already active on <paramref name="db"/>.</exception>
    public static Task<TResult> InRetryableTransactionAsync<TDbContext, TResult>(
        this TDbContext db,
        Func<TDbContext, IDbContextTransaction, CancellationToken, Task<TResult>> work,
        CancellationToken cancellationToken = default)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        EnsureNoActiveTransaction(db);

        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(
            state: (db, work),
            operation: static async (ctx, state, ct) =>
            {
                EnsureNoActiveTransaction(ctx);
                await using IDbContextTransaction tx = await ctx.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                return await state.work(state.db, tx, ct).ConfigureAwait(false);
            },
            verifySucceeded: null,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Executes <paramref name="work"/> inside a database transaction wrapped by the context's
    /// configured <see cref="IExecutionStrategy"/>, committing on success and rolling back on failure.
    /// </summary>
    /// <typeparam name="TDbContext">Concrete <see cref="DbContext"/> type.</typeparam>
    /// <typeparam name="TResult">Return value type.</typeparam>
    /// <param name="db">Target database context (must not already have an active transaction).</param>
    /// <param name="work">Transactional unit of work.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The value returned by <paramref name="work"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a transaction is already active on <paramref name="db"/>.</exception>
    public static Task<TResult> InRetryableTransactionAutoCommitAsync<TDbContext, TResult>(
        this TDbContext db,
        Func<TDbContext, CancellationToken, Task<TResult>> work,
        CancellationToken cancellationToken = default)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        EnsureNoActiveTransaction(db);

        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(
            state: (db, work),
            operation: static async (ctx, state, ct) =>
            {
                EnsureNoActiveTransaction(ctx);
                await using IDbContextTransaction tx = await ctx.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                try
                {
                    TResult result = await state.work(state.db, ct).ConfigureAwait(false);
                    await tx.CommitAsync(ct).ConfigureAwait(false);
                    return result;
                }
                catch
                {
                    try
                    {
                        await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Preserve the original failure; DisposeAsync will clean up the transaction.
                    }

                    throw;
                }
            },
            verifySucceeded: null,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Executes a void <paramref name="work"/> delegate inside a database transaction wrapped by
    /// the context's configured <see cref="IExecutionStrategy"/>, committing on success and rolling back on failure.
    /// </summary>
    /// <typeparam name="TDbContext">Concrete <see cref="DbContext"/> type.</typeparam>
    /// <param name="db">Target database context (must not already have an active transaction).</param>
    /// <param name="work">Transactional unit of work.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">Thrown when a transaction is already active on <paramref name="db"/>.</exception>
    public static async Task InRetryableTransactionAutoCommitAsync<TDbContext>(
        this TDbContext db,
        Func<TDbContext, CancellationToken, Task> work,
        CancellationToken cancellationToken = default)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);

        _ = await db.InRetryableTransactionAutoCommitAsync(
            async (ctx, ct) =>
            {
                await work(ctx, ct).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureNoActiveTransaction(DbContext db)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "A database transaction is already active on this DbContext. Nested retryable transactions are not supported.");
        }
    }
}
