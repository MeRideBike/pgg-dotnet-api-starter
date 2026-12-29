using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PGG.ApiStarter.Api;
using PGG.ApiStarter.Api.Hosting;
using PGG.ApiStarter.Core.Data;
using PGG.ApiStarter.Core.Email;
using PGG.ApiStarter.Core.Web;
using Xunit;

namespace PGG.ApiStarter.Tests;

public sealed class ApiIntegrationTests : IDisposable
{
    private static readonly string[] RawTags = [" DotNet ", "dotnet", "", "EFCore"];
    private static readonly string[] ExpectedTags = ["DotNet", "EFCore"];

    private readonly string _dbPath;
    private readonly StarterFactory _factory;

    public ApiIntegrationTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"pgg-api-starter-test-{Guid.NewGuid():N}.db");
        _factory = new StarterFactory(_dbPath, openApiEnabled: true);
    }

    public void Dispose()
    {
        _factory.Dispose();
        TryDelete(_dbPath);
        TryDelete(_dbPath + "-wal");
        TryDelete(_dbPath + "-shm");
    }

    [Fact]
    public async Task Health_Readyz_OpenApi_AndSecurityHeaders_Work()
    {
        using HttpClient client = _factory.CreateClient();
        await WaitForReadyAsync(_factory.Services);

        using HttpResponseMessage health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("nosniff", health.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", health.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", health.Headers.GetValues("Referrer-Policy").Single());

        using HttpResponseMessage ready = await client.GetAsync("/readyz");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        string readyBody = await ready.Content.ReadAsStringAsync();
        Assert.Contains("ready", readyBody);
        Assert.DoesNotContain("lastErrorMessage", readyBody, StringComparison.OrdinalIgnoreCase);

        using HttpResponseMessage openApi = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
    }

    [Fact]
    public async Task NotesCrud_ValidatesInput_NormalizesTags_EchoesCorrelationId_AndSendsNotification()
    {
        using HttpClient client = _factory.CreateClient();
        await WaitForReadyAsync(_factory.Services);

        // Validation failure: blank title & too many tags.
        using HttpResponseMessage badBlank = await client.PostAsJsonAsync("/api/notes", new { title = "   ", content = "ok" });
        Assert.Equal(HttpStatusCode.BadRequest, badBlank.StatusCode);

        using HttpResponseMessage badTags = await client.PostAsJsonAsync("/api/notes", new
        {
            title = "Too many",
            content = "Tags",
            tags = Enumerable.Range(1, 11).Select(i => $"t{i}").ToArray()
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTags.StatusCode);

        using HttpResponseMessage badControlTitle = await client.PostAsJsonAsync("/api/notes", new
        {
            title = "Tab\tControl",
            content = "Should reject before commit"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badControlTitle.StatusCode);

        using HttpResponseMessage badRawTags = await client.PostAsJsonAsync("/api/notes", new
        {
            title = "Too many raw tags",
            content = "Should reject",
            tags = Enumerable.Repeat("", 65).ToArray()
        });
        Assert.Equal(HttpStatusCode.BadRequest, badRawTags.StatusCode);

        using HttpResponseMessage badLongTag = await client.PostAsJsonAsync("/api/notes", new
        {
            title = "Long tag",
            content = "Should reject",
            tags = new[] { new string('z', 33) }
        });
        Assert.Equal(HttpStatusCode.BadRequest, badLongTag.StatusCode);

        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/notes")
        {
            Content = JsonContent.Create(new
            {
                title = "Hello API",
                content = "End-to-end integration test",
                tags = RawTags
            })
        };
        createReq.Headers.Add(CorrelationScopeMiddleware.HeaderName, "int-test-001");
        createReq.Headers.Add("Origin", "https://allowed.example.com");

        using HttpResponseMessage created = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("int-test-001", created.Headers.GetValues(CorrelationScopeMiddleware.HeaderName).Single());
        Assert.Equal("https://allowed.example.com", created.Headers.GetValues("Access-Control-Allow-Origin").Single());

        using JsonDocument createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        JsonElement data = createdJson.RootElement.GetProperty("data");
        Guid id = data.GetProperty("id").GetGuid();
        string[] tags = data.GetProperty("tags").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(ExpectedTags, tags);

        var spy = (RecordingEmailService)_factory.Services.GetRequiredService<IEmailService>();
        Assert.Contains(spy.Sent, s => s.To == "ops-sink@example.local" && s.Subject.Contains("Hello API"));

        using HttpResponseMessage get = await client.GetAsync($"/api/notes/{id}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        using HttpResponseMessage list = await client.GetAsync("/api/notes?page=1&pageSize=10");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using JsonDocument listJson = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.True(listJson.RootElement.GetProperty("data").GetProperty("totalCount").GetInt32() >= 1);

        using HttpResponseMessage delete = await client.DeleteAsync($"/api/notes/{id}");
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);

        using HttpResponseMessage missing = await client.GetAsync($"/api/notes/{id}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // Post-commit email failure must be logged and must NOT return 500 for a committed note.
        spy.ThrowNext = new System.Net.Mail.SmtpException("relay down");
        using HttpResponseMessage resilient = await client.PostAsJsonAsync("/api/notes", new
        {
            title = "Committed despite SMTP failure",
            content = "Should return 201"
        });
        Assert.Equal(HttpStatusCode.Created, resilient.StatusCode);
    }

    [Fact]
    public async Task GlobalExceptionHandler_PreservesCorsForAllowedOrigin_AndHidesExceptionDetails()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        builder.Environment.EnvironmentName = "Production";
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Cors:Origins:0"] = "https://allowed.example.com",
            ["Diagnostics:RequestLogging:TrustForwardedHeaders"] = "false"
        });
        builder.ConfigureConfigurationAndCors();
        builder.Services.AddSingleton<DatabaseWarmupState>();
        builder.ConfigureDiagnostics(smokeTest: false);
        builder.Services.AddRateLimiter();
        builder.Services.AddAuthorization();

        await using WebApplication app = builder.Build();
        app.ConfigureStarterPipeline();
        app.MapGet("/boom", () =>
        {
            throw new InvalidOperationException("sensitive-internal-detail");
        }).RequireCors(Bootstrap.SpaCorsPolicy);

        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            using var allowedReq = new HttpRequestMessage(HttpMethod.Get, "/boom");
            allowedReq.Headers.Add("Origin", "https://allowed.example.com");
            allowedReq.Headers.Add(CorrelationScopeMiddleware.HeaderName, "err-corr-1");
            using HttpResponseMessage allowedResp = await http.SendAsync(allowedReq);
            Assert.Equal(HttpStatusCode.InternalServerError, allowedResp.StatusCode);
            Assert.Equal("https://allowed.example.com", allowedResp.Headers.GetValues("Access-Control-Allow-Origin").Single());
            Assert.Equal("true", allowedResp.Headers.GetValues("Access-Control-Allow-Credentials").Single());
            Assert.Equal("nosniff", allowedResp.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", allowedResp.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("no-referrer", allowedResp.Headers.GetValues("Referrer-Policy").Single());
            Assert.Equal("err-corr-1", allowedResp.Headers.GetValues(CorrelationScopeMiddleware.HeaderName).Single());
            string body = await allowedResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain("sensitive-internal-detail", body);
            Assert.Contains("Internal server error.", body);

            using var deniedReq = new HttpRequestMessage(HttpMethod.Get, "/boom");
            deniedReq.Headers.Add("Origin", "https://evil.example.net");
            using HttpResponseMessage deniedResp = await http.SendAsync(deniedReq);
            Assert.Equal(HttpStatusCode.InternalServerError, deniedResp.StatusCode);
            Assert.False(deniedResp.Headers.Contains("Access-Control-Allow-Origin"));
            Assert.Equal("nosniff", deniedResp.Headers.GetValues("X-Content-Type-Options").Single());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task WriteRateLimiter_Returns429Envelope_WhenBurstExceeded()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"pgg-api-starter-rl-{Guid.NewGuid():N}.db");
        try
        {
            using var factory = new StarterFactory(dbPath, openApiEnabled: false);
            using HttpClient client = factory.CreateClient();
            await WaitForReadyAsync(factory.Services);

            // OpenApi disabled in production config should return 404.
            using HttpResponseMessage openApi = await client.GetAsync("/openapi/v1.json");
            Assert.Equal(HttpStatusCode.NotFound, openApi.StatusCode);

            bool saw429 = false;
            for (int i = 0; i < 22; i++)
            {
                using HttpResponseMessage resp = await client.DeleteAsync($"/api/notes/{Guid.NewGuid()}");
                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    saw429 = true;
                    string body = await resp.Content.ReadAsStringAsync();
                    Assert.Contains("Rate limit exceeded", body);
                    break;
                }
            }

            Assert.True(saw429);
        }
        finally
        {
            TryDelete(dbPath);
            TryDelete(dbPath + "-wal");
            TryDelete(dbPath + "-shm");
        }
    }

    private static async Task WaitForReadyAsync(IServiceProvider services)
    {
        var warmup = services.GetRequiredService<DatabaseWarmupState>();
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!warmup.IsReady && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        Assert.True(warmup.IsReady);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    private sealed class StarterFactory(string dbPath, bool openApiEnabled) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = $"Data Source={dbPath};Pooling=False",
                    ["Cors:Origins:0"] = "https://allowed.example.com",
                    ["OpenApi:Enabled"] = openApiEnabled ? "true" : "false",
                    ["Email:Mode"] = "Console",
                    ["Notifications:NoteCreatedRecipient"] = "ops-sink@example.local",
                    ["Diagnostics:RequestLogging:TrustForwardedHeaders"] = "false",
                    ["Diagnostics:ThreadWatchdog:InfoEveryNSamples"] = "0"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEmailService>();
                services.AddSingleton<IEmailService, RecordingEmailService>();
            });
        }
    }

    private sealed class RecordingEmailService : IEmailService
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = [];
        public Exception? ThrowNext { get; set; }

        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        {
            if (ThrowNext is not null)
            {
                Exception ex = ThrowNext;
                ThrowNext = null;
                throw ex;
            }

            lock (Sent)
            {
                Sent.Add((recipient, subject, body));
            }

            return Task.CompletedTask;
        }

        public Task SendHtmlAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
            => SendAsync(recipient, subject, htmlBody, cancellationToken);
    }
}
