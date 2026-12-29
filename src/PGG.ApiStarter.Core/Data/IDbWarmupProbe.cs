using System.Collections.Frozen;
using System.Data.Common;
using Microsoft.Extensions.Options;

namespace PGG.ApiStarter.Core.Data;

/// <summary>
/// Provider-agnostic warmup probe invoked repeatedly by <see cref="DatabaseWarmupService"/>
/// until the database becomes reachable and initialized.
/// </summary>
public interface IDbWarmupProbe
{
    /// <summary>
    /// Checks connectivity and performs any idempotent startup initialization (such as migrations).
    /// Throw an exception to trigger a retry using the configured backoff schedule.
    /// </summary>
    /// <param name="scopedServices">Per-attempt scoped service provider.</param>
    /// <param name="cancellationToken">Host shutdown cancellation token.</param>
    Task WarmupAsync(IServiceProvider scopedServices, CancellationToken cancellationToken);
}

/// <summary>
/// Immutable snapshot of <see cref="DatabaseWarmupState"/> for readiness reporting and diagnostics.
/// </summary>
/// <param name="IsReady">Whether <see cref="IDbWarmupProbe.WarmupAsync"/> has succeeded.</param>
/// <param name="Attempts">Total warmup attempts started.</param>
/// <param name="ReadyUtc">UTC timestamp when warmup succeeded, if ready.</param>
/// <param name="LastAttemptUtc">UTC timestamp of the most recent attempt, if any.</param>
/// <param name="LastErrorUtc">UTC timestamp of the most recent failure, if any.</param>
/// <param name="LastErrorMessage">Sanitized summary of the most recent failure (do not expose publicly to untrusted callers).</param>
public sealed record DatabaseWarmupSnapshot(
    bool IsReady,
    int Attempts,
    DateTimeOffset? ReadyUtc,
    DateTimeOffset? LastAttemptUtc,
    DateTimeOffset? LastErrorUtc,
    string? LastErrorMessage);

/// <summary>
/// Thread-safe readiness tracker updated by <see cref="DatabaseWarmupService"/>.
/// </summary>
public sealed class DatabaseWarmupState
{
    private readonly object _gate = new();
    private bool _isReady;
    private int _attempts;
    private DateTimeOffset? _readyUtc;
    private DateTimeOffset? _lastAttemptUtc;
    private DateTimeOffset? _lastErrorUtc;
    private string? _lastErrorMessage;

    /// <summary>Gets a value indicating whether database warmup completed successfully.</summary>
    public bool IsReady
    {
        get
        {
            lock (_gate)
            {
                return _isReady;
            }
        }
    }

    /// <summary>Gets the number of warmup attempts started so far.</summary>
    public int Attempts
    {
        get
        {
            lock (_gate)
            {
                return _attempts;
            }
        }
    }

    /// <summary>Captures an atomic snapshot of the current warmup state.</summary>
    public DatabaseWarmupSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new DatabaseWarmupSnapshot(
                _isReady,
                _attempts,
                _readyUtc,
                _lastAttemptUtc,
                _lastErrorUtc,
                _lastErrorMessage);
        }
    }

    internal int RecordAttempt(DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            _attempts++;
            _lastAttemptUtc = nowUtc;
            return _attempts;
        }
    }

    internal void MarkReady(DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            _isReady = true;
            _readyUtc = nowUtc;
            _lastErrorUtc = null;
            _lastErrorMessage = null;
        }
    }

    internal void RecordFailure(DateTimeOffset nowUtc, string summary)
    {
        lock (_gate)
        {
            _isReady = false;
            _lastErrorUtc = nowUtc;
            _lastErrorMessage = summary;
        }
    }
}

/// <summary>
/// Retry and backoff configuration for <see cref="DatabaseWarmupService"/>.
/// </summary>
public sealed class DatabaseWarmupOptions
{
    /// <summary>Maximum permitted delay supported by <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/> (~49.7 days).</summary>
    public static readonly TimeSpan MaxTimerDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 2);

    /// <summary>Gets or sets the initial delay before the first retry. Defaults to 5 seconds.</summary>
    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets the exponential backoff multiplier per failed attempt. Defaults to 1.5.</summary>
    public double BackoffFactor { get; set; } = 1.5;

    /// <summary>Gets or sets the maximum retry delay cap (at most <see cref="MaxTimerDelay"/>). Defaults to 60 seconds.</summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets or sets the optional symmetric jitter fraction applied to each retry delay (<c>0.0..0.5</c>)
    /// to reduce thundering-herd wakeups against auto-paused databases. Defaults to <c>0.0</c>.
    /// </summary>
    public double JitterFraction { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of warmup attempts (<c>0</c> retries indefinitely until host shutdown).
    /// Defaults to <c>0</c>.
    /// </summary>
    public int MaxAttempts { get; set; }

    /// <summary>
    /// Gets or sets an optional predicate identifying expected transient or auto-pause errors (logged at <c>Information</c>).
    /// When <c>null</c>, <see cref="SqlTransientErrorClassifier.IsTransient(Exception)"/> is used.
    /// </summary>
    /// <remarks>
    /// For SQL Server / Azure SQL Serverless hosts referencing <c>Microsoft.Data.SqlClient</c>, pass a predicate
    /// checking <see cref="SqlTransientErrorClassifier.IsTransientErrorNumber(int)"/> against <c>SqlException.Errors</c>
    /// (for example error <c>40613</c> when an Azure SQL Serverless database is auto-paused).
    /// </remarks>
    public Func<Exception, bool>? TransientErrorPredicate { get; set; }

    /// <summary>Validates option bounds and throws if misconfigured.</summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(InitialDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(InitialDelay, MaxTimerDelay);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxDelay, InitialDelay);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxDelay, MaxTimerDelay);

        if (!double.IsFinite(BackoffFactor) || BackoffFactor < 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(BackoffFactor), BackoffFactor, "BackoffFactor must be finite and >= 1.0.");
        }

        if (!double.IsFinite(JitterFraction) || JitterFraction is < 0.0 or > 0.5)
        {
            throw new ArgumentOutOfRangeException(nameof(JitterFraction), JitterFraction, "JitterFraction must be finite and between 0.0 and 0.5.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(MaxAttempts);

        if (InitialDelay == TimeSpan.Zero && MaxAttempts == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(InitialDelay),
                InitialDelay,
                "InitialDelay must be greater than zero when MaxAttempts is 0 to prevent a tight retry spin loop.");
        }
    }
}

/// <summary>Startup options validator for <see cref="DatabaseWarmupOptions"/>.</summary>
public sealed class DatabaseWarmupOptionsValidator : IValidateOptions<DatabaseWarmupOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, DatabaseWarmupOptions options)
    {
        if (options is null)
            return ValidateOptionsResult.Fail("DatabaseWarmupOptions cannot be null.");

        try
        {
            options.Validate();
            return ValidateOptionsResult.Success;
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return ValidateOptionsResult.Fail(ex.Message);
        }
    }
}

/// <summary>
/// Provider-free classifier containing common Azure SQL Serverless and SQL Server transient error numbers
/// and BCL transient exception checks without taking a dependency on <c>Microsoft.Data.SqlClient</c>.
/// </summary>
public static class SqlTransientErrorClassifier
{
    private const int MaxInnerDepth = 16;
    private const int MaxVisitedNodes = 64;

    /// <summary>
    /// Azure SQL / SQL Server error codes commonly seen during serverless auto-pause resume or transient blips:
    /// <c>40613</c> (database unavailable / auto-paused), <c>40501</c> (service busy), <c>40197</c> (processing error),
    /// <c>10928</c>/<c>10929</c> (resource limits), <c>11001</c> (DNS/network), <c>-2</c> (timeout),
    /// <c>64</c> (network error), and <c>233</c> (connection dropped during login).
    /// </summary>
    public static IReadOnlySet<int> TransientErrorNumbers { get; } = new[]
    {
        40613, 40501, 40197, 10928, 10929, 11001, -2, 64, 233
    }.ToFrozenSet();

    /// <summary>Returns <see langword="true"/> when <paramref name="errorNumber"/> is in <see cref="TransientErrorNumbers"/>.</summary>
    public static bool IsTransientErrorNumber(int errorNumber) => TransientErrorNumbers.Contains(errorNumber);

    /// <summary>Returns <see langword="true"/> when any supplied SQL error number is transient.</summary>
    public static bool ContainsTransientErrorNumber(IEnumerable<int> errorNumbers)
    {
        ArgumentNullException.ThrowIfNull(errorNumbers);
        foreach (int number in errorNumbers)
        {
            if (TransientErrorNumbers.Contains(number))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="exception"/> (or an inner exception up to depth 16,
    /// max 64 visited nodes, cycle-safe) represents a BCL transient failure (<see cref="TimeoutException"/>
    /// or <see cref="DbException.IsTransient"/>).
    /// </summary>
    public static bool IsTransient(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var stack = new Stack<(Exception Ex, int Depth)>();
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        stack.Push((exception, 0));

        while (stack.Count > 0 && visited.Count < MaxVisitedNodes)
        {
            (Exception current, int depth) = stack.Pop();
            if (!visited.Add(current))
                continue;

            if (current is TimeoutException)
                return true;

            if (current is DbException dbEx && dbEx.IsTransient)
                return true;

            if (depth + 1 >= MaxInnerDepth)
                continue;

            if (current is AggregateException agg)
            {
                var inners = agg.InnerExceptions;
                for (int i = inners.Count - 1; i >= 0; i--)
                {
                    if (inners[i] is not null)
                    {
                        stack.Push((inners[i], depth + 1));
                    }
                }
            }
            else if (current.InnerException is not null)
            {
                stack.Push((current.InnerException, depth + 1));
            }
        }

        return false;
    }
}
