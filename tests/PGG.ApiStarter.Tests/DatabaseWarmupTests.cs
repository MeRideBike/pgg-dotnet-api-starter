using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Core.Data;
using Xunit;

namespace PGG.ApiStarter.Tests;

public sealed class DatabaseWarmupTests
{
    [Theory]
    [InlineData(40613, true)]
    [InlineData(40501, true)]
    [InlineData(40197, true)]
    [InlineData(10928, true)]
    [InlineData(10929, true)]
    [InlineData(11001, true)]
    [InlineData(-2, true)]
    [InlineData(64, true)]
    [InlineData(233, true)]
    [InlineData(547, false)]
    [InlineData(2627, false)]
    [InlineData(18456, false)]
    public void SqlTransientErrorClassifier_ChecksKnownErrorCodes(int code, bool expected)
    {
        Assert.Equal(expected, SqlTransientErrorClassifier.IsTransientErrorNumber(code));
    }

    [Fact]
    public void SqlTransientErrorClassifier_DetectsBclTransientExceptions()
    {
        Assert.True(SqlTransientErrorClassifier.IsTransient(new TimeoutException("timeout")));
        Assert.True(SqlTransientErrorClassifier.IsTransient(new InvalidOperationException("outer", new TimeoutException())));
        Assert.True(SqlTransientErrorClassifier.IsTransient(new FakeDbException(isTransient: true)));
        Assert.True(SqlTransientErrorClassifier.IsTransient(new AggregateException(new InvalidOperationException(), new TimeoutException())));
        Assert.False(SqlTransientErrorClassifier.IsTransient(new FakeDbException(isTransient: false)));
        Assert.False(SqlTransientErrorClassifier.IsTransient(new InvalidOperationException("permanent")));
        Assert.True(SqlTransientErrorClassifier.ContainsTransientErrorNumber([547, 40613]));
        Assert.False(SqlTransientErrorClassifier.ContainsTransientErrorNumber([547, 2627]));
    }

    [Fact]
    public void DatabaseWarmupOptions_Validate_RejectsInvalidBounds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { InitialDelay = TimeSpan.FromSeconds(-1) }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { InitialDelay = TimeSpan.Zero, MaxAttempts = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { InitialDelay = TimeSpan.FromSeconds(10), MaxDelay = TimeSpan.FromSeconds(5) }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { MaxDelay = TimeSpan.FromDays(60) }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { BackoffFactor = 0.5 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { BackoffFactor = double.NaN }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { BackoffFactor = double.PositiveInfinity }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { JitterFraction = -0.1 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { JitterFraction = 0.6 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { JitterFraction = double.NaN }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseWarmupOptions { MaxAttempts = -1 }.Validate());

        // Zero InitialDelay is allowed when MaxAttempts is finite.
        new DatabaseWarmupOptions { InitialDelay = TimeSpan.Zero, MaxAttempts = 3 }.Validate();
    }

    [Fact]
    public void SqlTransientErrorClassifier_EnforcesDepthLimitAcrossInterleavedAggregateExceptions()
    {
        Exception chain = new TimeoutException("too deep");
        for (int i = 0; i < 20; i++)
        {
            chain = i % 2 == 0
                ? new AggregateException(chain)
                : new InvalidOperationException("wrap", chain);
        }

        Assert.False(SqlTransientErrorClassifier.IsTransient(chain));
    }

    [Fact]
    public async Task DatabaseWarmupService_AppliesExponentialBackoffWithCap_AndMarksReady()
    {
        var probe = new SequenceWarmupProbe([
            new TimeoutException("paused 40613\r\nline2"),
            new TimeoutException("paused again"),
            new TimeoutException("still warming"),
            new TimeoutException("almost there"),
            null
        ]);

        var services = new ServiceCollection();
        services.AddScoped<IDbWarmupProbe>(_ => probe);
        await using ServiceProvider provider = services.BuildServiceProvider();

        var state = new DatabaseWarmupState();
        var options = Options.Create(new DatabaseWarmupOptions
        {
            InitialDelay = TimeSpan.FromSeconds(5),
            BackoffFactor = 2.0,
            MaxDelay = TimeSpan.FromSeconds(15),
            MaxAttempts = 0
        });
        var timeProvider = new ImmediateDelayTimeProvider();
        using var service = new DatabaseWarmupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            state,
            options,
            NullLogger<DatabaseWarmupService>.Instance,
            timeProvider);

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!;
        await service.StopAsync(CancellationToken.None);

        DatabaseWarmupSnapshot snap = state.GetSnapshot();
        Assert.True(snap.IsReady);
        Assert.Equal(5, snap.Attempts);
        Assert.NotNull(snap.ReadyUtc);
        Assert.Null(snap.LastErrorMessage);
        Assert.Equal(
            [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15)],
            timeProvider.RecordedDelays.ToArray());
    }

    [Fact]
    public async Task DatabaseWarmupService_StopsAtMaxAttempts_AndSanitizesErrorSummary()
    {
        string noisy = new string('x', 400) + "\u2028\u202E\u061C\r\n\0";
        var probe = new SequenceWarmupProbe([new InvalidOperationException(noisy), new InvalidOperationException(noisy)]);

        var services = new ServiceCollection();
        services.AddScoped<IDbWarmupProbe>(_ => probe);
        await using ServiceProvider provider = services.BuildServiceProvider();

        var state = new DatabaseWarmupState();
        var options = Options.Create(new DatabaseWarmupOptions
        {
            InitialDelay = TimeSpan.FromMilliseconds(10),
            BackoffFactor = 1.5,
            MaxDelay = TimeSpan.FromMilliseconds(50),
            MaxAttempts = 2
        });
        var timeProvider = new ImmediateDelayTimeProvider();
        using var service = new DatabaseWarmupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            state,
            options,
            NullLogger<DatabaseWarmupService>.Instance,
            timeProvider);

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!;
        await service.StopAsync(CancellationToken.None);

        DatabaseWarmupSnapshot snap = state.GetSnapshot();
        Assert.False(snap.IsReady);
        Assert.Equal(2, snap.Attempts);
        Assert.NotNull(snap.LastErrorMessage);
        Assert.True(snap.LastErrorMessage.Length <= 256);
        Assert.DoesNotContain("\r", snap.LastErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", snap.LastErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("\u2028", snap.LastErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", snap.LastErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("\u061C", snap.LastErrorMessage, StringComparison.Ordinal);
    }

    private sealed class SequenceWarmupProbe(IEnumerable<Exception?> outcomes) : IDbWarmupProbe
    {
        private readonly Queue<Exception?> _outcomes = new(outcomes);

        public Task WarmupAsync(IServiceProvider scopedServices, CancellationToken cancellationToken)
        {
            Exception? next = _outcomes.Count > 0 ? _outcomes.Dequeue() : null;
            return next is null ? Task.CompletedTask : Task.FromException(next);
        }
    }

    private sealed class FakeDbException(bool isTransient) : DbException("db error")
    {
        public override bool IsTransient => isTransient;
    }

    private sealed class ImmediateDelayTimeProvider : TimeProvider
    {
        public ConcurrentQueue<TimeSpan> RecordedDelays { get; } = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime >= TimeSpan.Zero && dueTime != Timeout.InfiniteTimeSpan)
            {
                RecordedDelays.Enqueue(dueTime);
                _ = Task.Run(() => callback(state));
            }

            return new NoopTimer();
        }

        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
