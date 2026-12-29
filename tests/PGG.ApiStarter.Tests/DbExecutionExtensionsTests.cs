using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Api.Models;
using PGG.ApiStarter.Core.Data;
using Xunit;

namespace PGG.ApiStarter.Tests;

public sealed class DbExecutionExtensionsTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<StarterDbContext> _options;

    public DbExecutionExtensionsTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<StarterDbContext>()
            .UseSqlite(_connection)
            .Options;

        using var db = new StarterDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task InRetryableTransactionAsync_CallerCommits_PersistsEntity()
    {
        await using var db = new StarterDbContext(_options);

        Guid id = await db.InRetryableTransactionAsync(async (ctx, tx, ct) =>
        {
            var note = new NoteItem { Title = "Manual", Content = "Commit", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow };
            ctx.Notes.Add(note);
            await ctx.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return note.Id;
        });

        await using var verify = new StarterDbContext(_options);
        Assert.NotNull(await verify.Notes.FindAsync(id));
    }

    [Fact]
    public async Task InRetryableTransactionAutoCommitAsync_CommitsOnSuccess_AndRollsBackOnFailure()
    {
        await using var db = new StarterDbContext(_options);

        Guid savedId = await db.InRetryableTransactionAutoCommitAsync(async (ctx, ct) =>
        {
            var note = new NoteItem { Title = "Auto", Content = "Commit", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow };
            ctx.Notes.Add(note);
            await ctx.SaveChangesAsync(ct);
            return note.Id;
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.InRetryableTransactionAutoCommitAsync(async (ctx, ct) =>
            {
                ctx.Notes.Add(new NoteItem { Title = "Rollback", Content = "Fail", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow });
                await ctx.SaveChangesAsync(ct);
                throw new InvalidOperationException("boom");
            }));

        await using var verify = new StarterDbContext(_options);
        Assert.NotNull(await verify.Notes.FindAsync(savedId));
        Assert.Equal(1, await verify.Notes.CountAsync());
    }

    [Fact]
    public async Task InRetryableTransactionAutoCommitAsync_VoidOverload_Commits()
    {
        await using var db = new StarterDbContext(_options);

        await db.InRetryableTransactionAutoCommitAsync(async (ctx, ct) =>
        {
            ctx.Notes.Add(new NoteItem { Title = "Void", Content = "Overload", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow });
            await ctx.SaveChangesAsync(ct);
        });

        await using var verify = new StarterDbContext(_options);
        Assert.Equal(1, await verify.Notes.CountAsync());
    }

    [Fact]
    public async Task InRetryableTransactionAsync_NestedTransaction_ThrowsInvalidOperationException()
    {
        await using var db = new StarterDbContext(_options);
        await using IDbContextTransaction outer = await db.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.InRetryableTransactionAutoCommitAsync((_, _) => Task.FromResult(1)));
    }

    [Fact]
    public async Task InRetryableTransactionAutoCommitAsync_RetryingStrategy_RetriesOnceAndSucceeds()
    {
        int attempts = 0;
        DbContextOptions<StarterDbContext> retryingOptions = new DbContextOptionsBuilder<StarterDbContext>()
            .UseSqlite(_connection, sqlite => sqlite.ExecutionStrategy(deps => new FailOnceRetryingStrategy(deps)))
            .Options;

        await using var db = new StarterDbContext(retryingOptions);

        Guid id = await db.InRetryableTransactionAutoCommitAsync(async (ctx, ct) =>
        {
            attempts++;
            var note = new NoteItem { Title = $"Attempt-{attempts}", Content = "Retried", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow };
            ctx.Notes.Add(note);
            await ctx.SaveChangesAsync(ct);

            if (attempts == 1)
            {
                ctx.ChangeTracker.Clear();
                throw new TimeoutException("transient blip");
            }

            return note.Id;
        });

        Assert.Equal(2, attempts);
        await using var verify = new StarterDbContext(_options);
        NoteItem? persisted = await verify.Notes.SingleOrDefaultAsync();
        Assert.NotNull(persisted);
        Assert.Equal(id, persisted.Id);
        Assert.Equal("Attempt-2", persisted.Title);
    }

    [Fact]
    public async Task InRetryableTransactionAutoCommitAsync_VerifySucceededFalse_RetriesAfterPostSaveFailure()
    {
        int attempts = 0;
        Guid precomputedId = Guid.NewGuid();
        DbContextOptions<StarterDbContext> retryingOptions = new DbContextOptionsBuilder<StarterDbContext>()
            .UseSqlite(_connection, sqlite => sqlite.ExecutionStrategy(deps => new FailOnceRetryingStrategy(deps)))
            .Options;

        await using var db = new StarterDbContext(retryingOptions);

        Guid id = await db.InRetryableTransactionAutoCommitAsync(
            async (ctx, ct) =>
            {
                attempts++;
                ctx.ChangeTracker.Clear();
                var note = new NoteItem { Id = precomputedId, Title = "VerifyRetry", Content = "Once", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow };
                ctx.Notes.Add(note);
                await ctx.SaveChangesAsync(ct);
                if (attempts == 1)
                    throw new TimeoutException("simulated post-save transient failure");
                return note.Id;
            },
            verifySucceeded: async (ctx, ct) =>
            {
                NoteItem? found = await ctx.Notes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == precomputedId, ct);
                return found is null ? new ExecutionResult<Guid>(false, Guid.Empty) : new ExecutionResult<Guid>(true, found.Id);
            });

        Assert.Equal(2, attempts);
        Assert.Equal(precomputedId, id);
        await using var verify = new StarterDbContext(_options);
        Assert.Equal(1, await verify.Notes.CountAsync());
    }

    private sealed class FailOnceRetryingStrategy(ExecutionStrategyDependencies dependencies)
        : ExecutionStrategy(dependencies, maxRetryCount: 2, maxRetryDelay: TimeSpan.FromMilliseconds(1))
    {
        protected override bool ShouldRetryOn(Exception exception) => exception is TimeoutException;
    }
}
