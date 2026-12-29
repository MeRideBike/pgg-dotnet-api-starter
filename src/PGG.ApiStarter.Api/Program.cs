using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using PGG.ApiStarter.Api.Hosting;
using PGG.ApiStarter.Core.Data;
using PGG.ApiStarter.Core.Web;

namespace PGG.ApiStarter.Api;

public partial class Program
{
    private static readonly string[] SmokeTags = ["smoke", "efcore", "diagnostics"];
    private static readonly int[] RequiredSmokeEventIds = [3101, 2101, 2201, 2301, 2001, 3201];

    public static async Task<int> Main(string[] args)
    {
        bool smokeTest = args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        string[] hostArgs = smokeTest
            ? args.Where(a => !string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase)).ToArray()
            : args;

        string? tempDbPath = null;
        var capturedEvents = new ConcurrentQueue<int>();

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(hostArgs);

            if (smokeTest)
            {
                tempDbPath = Path.Combine(Path.GetTempPath(), $"pgg-api-starter-smoke-{Guid.NewGuid():N}.db");
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = $"Data Source={tempDbPath};Pooling=False",
                    ["DatabaseWarmup:InitialDelay"] = "00:00:00.1",
                    ["Urls"] = "http://127.0.0.1:0",
                    ["Email:Mode"] = "Console",
                    ["Email:LogBody"] = "false",
                    ["Notifications:NoteCreatedRecipient"] = "smoke-sink@example.local",
                    ["Diagnostics:RequestLogging:SlowRequestMs"] = "25",
                    ["Diagnostics:RequestLogging:SampleEveryN"] = "1",
                    ["Diagnostics:RequestLogging:TrustForwardedHeaders"] = "false",
                    ["Diagnostics:Console:UseUtcTimestamp"] = "true",
                    ["Diagnostics:Console:IncludeScopes"] = "true"
                });
            }

            builder.ConfigureConfigurationAndCors();
            builder.ConfigureForwardedHeaders();
            builder.ConfigureDiagnostics(smokeTest);
            if (smokeTest)
            {
                builder.Logging.AddProvider(new EventIdCaptureProvider(capturedEvents));
            }

            builder.ConfigureOpenApi();
            builder.ConfigureDatabase();
            builder.ConfigureEmailAndServices();
            builder.ConfigureRateLimiting();

            await using WebApplication app = builder.Build();
            app.ConfigureStarterPipeline();
            app.MapStarterEndpoints();

            if (!smokeTest)
            {
                await app.RunAsync().ConfigureAwait(false);
                return 0;
            }

            await app.StartAsync().ConfigureAwait(false);
            try
            {
                string baseUrl = app.Urls.First();
                await RunSmokeChecksAsync(app.Services, baseUrl, capturedEvents).ConfigureAwait(false);
            }
            finally
            {
                await app.StopAsync().ConfigureAwait(false);
            }

            return 0;
        }
        finally
        {
            if (tempDbPath is not null)
            {
                TryDeleteFile(tempDbPath);
                TryDeleteFile(tempDbPath + "-wal");
                TryDeleteFile(tempDbPath + "-shm");
            }
        }
    }

    private static async Task RunSmokeChecksAsync(
        IServiceProvider services,
        string baseUrl,
        ConcurrentQueue<int> capturedEvents)
    {
        var warmupState = services.GetRequiredService<DatabaseWarmupState>();
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        long warmupStart = Stopwatch.GetTimestamp();
        while (!warmupState.IsReady && Stopwatch.GetElapsedTime(warmupStart) < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(50).ConfigureAwait(false);
        }

        if (!warmupState.IsReady)
            throw new InvalidOperationException("Smoke check failed: database warmup did not become ready.");

        using HttpResponseMessage health = await http.GetAsync("/health").ConfigureAwait(false);
        health.EnsureSuccessStatusCode();

        using HttpResponseMessage ready = await http.GetAsync("/readyz").ConfigureAwait(false);
        ready.EnsureSuccessStatusCode();

        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/notes")
        {
            Content = JsonContent.Create(new
            {
                title = "Starter smoke check",
                content = "Verified retryable tx, JSON tags, pagination, email, and diagnostics.",
                tags = SmokeTags
            })
        };
        createReq.Headers.Add(CorrelationScopeMiddleware.HeaderName, "smoke-trace-001");

        using HttpResponseMessage createdResp = await http.SendAsync(createReq).ConfigureAwait(false);
        if (createdResp.StatusCode != System.Net.HttpStatusCode.Created)
            throw new InvalidOperationException($"Smoke check failed: POST /api/notes returned {(int)createdResp.StatusCode}.");

        string? echoedCorr = createdResp.Headers.TryGetValues(CorrelationScopeMiddleware.HeaderName, out var vals)
            ? vals.FirstOrDefault()
            : null;
        if (!string.Equals(echoedCorr, "smoke-trace-001", StringComparison.Ordinal))
            throw new InvalidOperationException($"Smoke check failed: unexpected echoed correlation ID '{echoedCorr}'.");

        using JsonDocument createdJson = JsonDocument.Parse(await createdResp.Content.ReadAsStringAsync().ConfigureAwait(false));
        Guid id = createdJson.RootElement.GetProperty("data").GetProperty("id").GetGuid();

        using HttpResponseMessage listResp = await http.GetAsync("/api/notes?page=1&pageSize=10").ConfigureAwait(false);
        listResp.EnsureSuccessStatusCode();
        using JsonDocument listJson = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync().ConfigureAwait(false));
        int totalCount = listJson.RootElement.GetProperty("data").GetProperty("totalCount").GetInt32();
        if (totalCount != 1)
            throw new InvalidOperationException($"Smoke check failed: expected totalCount=1, got {totalCount}.");

        using HttpResponseMessage deleteResp = await http.DeleteAsync($"/api/notes/{id}").ConfigureAwait(false);
        deleteResp.EnsureSuccessStatusCode();

        // Allow fast smoke-mode watchdogs and refresher to emit telemetry events.
        long eventStart = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(eventStart) < TimeSpan.FromSeconds(5))
        {
            var seen = capturedEvents.ToHashSet();
            bool hasReqLog = seen.Contains(1001) || seen.Contains(1002);
            if (hasReqLog && RequiredSmokeEventIds.All(seen.Contains))
            {
                Console.WriteLine("SMOKE TEST PASS: /health, /readyz, CRUD, pagination, correlation, email[3201], warmup[3101], watchdogs[2101,2201], refresher[2301,2001], reqlog[1001/1002].");
                return;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        var finalSeen = capturedEvents.ToHashSet();
        var missingList = RequiredSmokeEventIds.Where(e => !finalSeen.Contains(e)).Select(e => e.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        if (!finalSeen.Contains(1001) && !finalSeen.Contains(1002))
        {
            missingList.Add("1001/1002");
        }

        throw new InvalidOperationException($"Smoke check failed: missing EventIds [{string.Join(", ", missingList)}].");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort temp file cleanup on exit.
        }
    }

    private sealed class EventIdCaptureProvider(ConcurrentQueue<int> queue) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new EventIdCaptureLogger(queue);
        public void Dispose() { }
    }

    private sealed class EventIdCaptureLogger(ConcurrentQueue<int> queue) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (eventId.Id != 0)
            {
                queue.Enqueue(eventId.Id);
            }
        }
    }
}
