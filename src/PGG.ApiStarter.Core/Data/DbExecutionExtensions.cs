using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace PGG.ApiStarter.Core.Data;

/// <summary>
/// Helpers for executing EF Core transactions safely under retryable execution strategies
/// (for example, when <c>EnableRetryOnFailure</c> is enabled on SQL Server or PostgreSQL).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Idempotency &amp; retry contract:</strong> Unless a <c>verifySucceeded</c> callback is supplied,
/// EF Core passes <see langword="null"/> and replays <c>work</c> when a transient error occurs — including
/// if <c>CommitAsync</c> succeeded server-side before a connection drop lost the ACK. Keep <c>work</c>
/// idempotent (for example, generate entity IDs / idempotency keys <em>outside</em> the delegate), avoid
/// non-transactional side effects (such as sending email or calling HTTP APIs) inside <c>work</c>, and
/// reset or clear tracked entities before retrying after a mid-work failure.
/// </para>
/// </remarks>
public static class DbExecutionExtensions
{
    private static readonly TimeSpan RollbackTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Executes <paramref name="work"/> inside a database transaction wrapped by the context's
    /// configured <see cref="IExecutionStrategy"/>. The caller is responsible for committing
    /// the supplied <see cref="IDbContextTransaction"/> inside <paramref name="work"/>;
    /// returning without calling <c>CommitAsync</c> discards uncommitted work on disposal.
    /// </summary>
    /// <typeparam name="TDbContext">Concrete <see cref="DbContext"/> type.</typeparam>
    /// <typeparam name="TResult">Return value type.</typeparam>
    /// <param name="db">Target database context (must not already have an active transaction).</param>
    /// <param name="work">Idempotent transactional delegate that commits the transaction before returning.</param>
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
                try
                {
                    return await state.work(state.db, tx, ct).ConfigureAwait(false);
                }
                catch
                {
                    await TryRollbackAsync(tx).ConfigureAwait(false);
                    throw;
                }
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
    /// <param name="work">Idempotent transactional unit of work (see class remarks for retry/ChangeTracker contract).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The value returned by <paramref name="work"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a transaction is already active on <paramref name="db"/>.</exception>
    public static Task<TResult> InRetryableTransactionAutoCommitAsync<TDbContext, TResult>(
        this TDbContext db,
        Func<TDbContext, CancellationToken, Task<TResult>> work,
        CancellationToken cancellationToken = default)
        where TDbContext : DbContext
        => db.InRetryableTransactionAutoCommitAsync(work, verifySucceeded: null, cancellationToken);

    /// <summary>
    /// Executes <paramref name="work"/> inside a database transaction wrapped by the context's
    /// configured <see cref="IExecutionStrategy"/>, committing on success, rolling back on failure,
    /// and optionally checking <paramref name="verifySucceeded"/> after lost-ACK commit errors.
    /// </summary>
    /// <typeparam name="TDbContext">Concrete <see cref="DbContext"/> type.</typeparam>
    /// <typeparam name="TResult">Return value type.</typeparam>
    /// <param name="db">Target database context (must not already have an active transaction).</param>
    /// <param name="work">Idempotent transactional unit of work (see class remarks for retry/ChangeTracker contract).</param>
    /// <param name="verifySucceeded">Optional EF Core callback checking whether a lost-ACK commit actually persisted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The value returned by <paramref name="work"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a transaction is already active on <paramref name="db"/>.</exception>
    public static Task<TResult> InRetryableTransactionAutoCommitAsync<TDbContext, TResult>(
        this TDbContext db,
        Func<TDbContext, CancellationToken, Task<TResult>> work,
        Func<TDbContext, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken = default)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        EnsureNoActiveTransaction(db);

        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        Func<DbContext, (TDbContext db, Func<TDbContext, CancellationToken, Task<TResult>> work, Func<TDbContext, CancellationToken, Task<ExecutionResult<TResult>>>? verify), CancellationToken, Task<ExecutionResult<TResult>>>? verifyAdapter =
            verifySucceeded is null
                ? null
                : static (_, state, ct) => state.verify!(state.db, ct);

        return strategy.ExecuteAsync(
            state: (db, work, verify: verifySucceeded),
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
                    await TryRollbackAsync(tx).ConfigureAwait(false);
                    throw;
                }
            },
            verifySucceeded: verifyAdapter,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Executes a void <paramref name="work"/> delegate inside a database transaction wrapped by
    /// the context's configured <see cref="IExecutionStrategy"/>, committing on success and rolling back on failure.
    /// </summary>
    /// <typeparam name="TDbContext">Concrete <see cref="DbContext"/> type.</typeparam>
    /// <param name="db">Target database context (must not already have an active transaction).</param>
    /// <param name="work">Idempotent transactional unit of work.</param>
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

    private static async Task TryRollbackAsync(IDbContextTransaction tx)
    {
        try
        {
            using var rollbackCts = new CancellationTokenSource(RollbackTimeout);
            await tx.RollbackAsync(rollbackCts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Preserve the original failure; DisposeAsync will clean up the transaction.
        }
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
