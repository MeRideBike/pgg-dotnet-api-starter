using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Core.Web;

namespace PGG.ApiStarter.Core.Data;

/// <summary>
/// Background service that retries an <see cref="IDbWarmupProbe"/> with exponential backoff so hosts tolerate
/// cold starts or Azure SQL Serverless auto-pause (<c>40613</c>) without crashing container startup.
/// </summary>
public sealed partial class DatabaseWarmupService : BackgroundService
{
    private const int MaxErrorSummaryLength = 256;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DatabaseWarmupState _state;
    private readonly DatabaseWarmupOptions _options;
    private readonly ILogger<DatabaseWarmupService> _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new instance of <see cref="DatabaseWarmupService"/>.</summary>
    public DatabaseWarmupService(
        IServiceScopeFactory scopeFactory,
        DatabaseWarmupState state,
        IOptions<DatabaseWarmupOptions> options,
        ILogger<DatabaseWarmupService> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options.Value;
        _options.Validate();

        _scopeFactory = scopeFactory;
        _state = state;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (stoppingToken.IsCancellationRequested)
            return;

        // Yield so synchronous probes (e.g. SQLite EnsureCreated) never block host startup/Kestrel binding.
        await Task.Yield();

        TimeSpan delay = _options.InitialDelay;
        Func<Exception, bool> isTransient = _options.TransientErrorPredicate ?? SqlTransientErrorClassifier.IsTransient;

        while (!stoppingToken.IsCancellationRequested)
        {
            int attempt = _state.RecordAttempt(_timeProvider.GetUtcNow());
            bool exhausted = _options.MaxAttempts > 0 && attempt >= _options.MaxAttempts;
            TimeSpan scheduledDelay = exhausted ? TimeSpan.Zero : ApplyJitter(delay, _options.JitterFraction, _options.MaxDelay);

            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                IDbWarmupProbe probe = scope.ServiceProvider.GetRequiredService<IDbWarmupProbe>();
                await probe.WarmupAsync(scope.ServiceProvider, stoppingToken).ConfigureAwait(false);

                _state.MarkReady(_timeProvider.GetUtcNow());
                LogWarmupSucceeded(_logger, attempt);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (SafeIsTransient(isTransient, ex))
            {
                _state.RecordFailure(_timeProvider.GetUtcNow(), FormatErrorSummary(ex));
                if (!exhausted && _logger.IsEnabled(LogLevel.Information))
                {
                    string errorType = ex.GetType().Name;
                    LogWarmupTransient(_logger, attempt, errorType, scheduledDelay);
                }
            }
            catch (Exception ex)
            {
                _state.RecordFailure(_timeProvider.GetUtcNow(), FormatErrorSummary(ex));
                if (!exhausted)
                {
                    LogWarmupFailed(_logger, ex, attempt, scheduledDelay);
                }
            }

            if (exhausted)
            {
                LogWarmupExhausted(_logger, attempt);
                return;
            }

            try
            {
                await Task.Delay(scheduledDelay, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            double nextSeconds = Math.Min(delay.TotalSeconds * _options.BackoffFactor, _options.MaxDelay.TotalSeconds);
            delay = double.IsFinite(nextSeconds)
                ? TimeSpan.FromSeconds(Math.Min(nextSeconds, DatabaseWarmupOptions.MaxTimerDelay.TotalSeconds))
                : _options.MaxDelay;
        }
    }

    private static TimeSpan ApplyJitter(TimeSpan baseDelay, double jitterFraction, TimeSpan maxDelay)
    {
        if (jitterFraction <= 0.0 || baseDelay <= TimeSpan.Zero)
            return baseDelay;

        double factor = 1.0 + (((Random.Shared.NextDouble() * 2.0) - 1.0) * jitterFraction);
        double ms = Math.Clamp(baseDelay.TotalMilliseconds * factor, 0.0, Math.Min(maxDelay.TotalMilliseconds, DatabaseWarmupOptions.MaxTimerDelay.TotalMilliseconds));
        return TimeSpan.FromMilliseconds(ms);
    }

    private static bool SafeIsTransient(Func<Exception, bool> predicate, Exception ex)
    {
        try
        {
            return predicate(ex);
        }
        catch
        {
            return false;
        }
    }

    private static string FormatErrorSummary(Exception ex) =>
        LogControlSanitizer.Sanitize($"{ex.GetType().Name}: {ex.Message}", MaxErrorSummaryLength, appendEllipsis: false);

    [LoggerMessage(EventId = 3101, Level = LogLevel.Information, Message = "Database warmup succeeded after {Attempts} attempt(s).")]
    private static partial void LogWarmupSucceeded(ILogger logger, int attempts);

    [LoggerMessage(EventId = 3102, Level = LogLevel.Information, Message = "Database paused or transient on attempt {Attempt} ({ErrorType}); retrying in {Delay}.")]
    private static partial void LogWarmupTransient(ILogger logger, int attempt, string errorType, TimeSpan delay);

    [LoggerMessage(EventId = 3103, Level = LogLevel.Warning, Message = "Database warmup failed on attempt {Attempt}; retrying in {Delay}.")]
    private static partial void LogWarmupFailed(ILogger logger, Exception ex, int attempt, TimeSpan delay);

    [LoggerMessage(EventId = 3104, Level = LogLevel.Error, Message = "Database warmup stopped after reaching MaxAttempts ({Attempts}).")]
    private static partial void LogWarmupExhausted(ILogger logger, int attempts);
}
