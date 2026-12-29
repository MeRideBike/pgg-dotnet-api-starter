using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Api.Data;
using PGG.ApiStarter.Api.Hosting;
using PGG.ApiStarter.Api.Models;
using PGG.ApiStarter.Core.Data;
using Xunit;

namespace PGG.ApiStarter.Tests;

public sealed class ForwardedHeadersAndSqliteTests
{
    [Fact]
    public void ConfigureForwardedHeaders_IsFailClosed_AndGatesXForwardedHostOnAllowedHosts()
    {
        // Empty proxies -> ForwardedHeaders.None
        ForwardedHeadersOptions empty = BuildOptions(new Dictionary<string, string?>());
        Assert.Equal(ForwardedHeaders.None, empty.ForwardedHeaders);

        // Explicit proxy without TrustForwardedHost -> XForwardedFor | XForwardedProto only (no Host!)
        ForwardedHeadersOptions proxyOnly = BuildOptions(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.10",
            ["ForwardedHeaders:KnownNetworks:0"] = "10.1.0.0/16",
            ["ForwardedHeaders:ForwardLimit"] = "99",
            ["AllowedHosts"] = "*"
        });
        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, proxyOnly.ForwardedHeaders);
        Assert.Equal(16, proxyOnly.ForwardLimit);
        Assert.Single(proxyOnly.KnownProxies);
        Assert.Single(proxyOnly.KnownIPNetworks);

        // TrustForwardedHost with wildcard AllowedHosts -> throws
        Assert.Throws<InvalidOperationException>(() => BuildOptions(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.10",
            ["ForwardedHeaders:TrustForwardedHost"] = "true",
            ["AllowedHosts"] = "*"
        }));

        // TrustForwardedHost with explicit AllowedHosts -> enables XForwardedHost + populates AllowedHosts
        ForwardedHeadersOptions withHost = BuildOptions(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.10",
            ["ForwardedHeaders:TrustForwardedHost"] = "true",
            ["AllowedHosts"] = "api.example.com;www.example.com"
        });
        Assert.Equal(
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
            withHost.ForwardedHeaders);
        Assert.Contains("api.example.com", withHost.AllowedHosts);

        // Invalid IP -> FormatException
        Assert.Throws<FormatException>(() => BuildOptions(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:KnownProxies:0"] = "not-an-ip"
        }));
    }

    [Fact]
    public void NormalizeClientKey_NormalizesIpv4MappedAndMasksIpv6To64()
    {
        Assert.Equal("unknown", Bootstrap.NormalizeClientKey(null));
        Assert.Equal("198.51.100.5", Bootstrap.NormalizeClientKey(IPAddress.Parse("::ffff:198.51.100.5")));
        Assert.Equal("2001:db8:abcd:1::/64", Bootstrap.NormalizeClientKey(IPAddress.Parse("2001:db8:abcd:1::42")));
        Assert.Equal("2001:db8:abcd:1::/64", Bootstrap.NormalizeClientKey(IPAddress.Parse("2001:db8:abcd:1:ffff:ffff:ffff:ffff")));
        Assert.Equal("::1", Bootstrap.NormalizeClientKey(IPAddress.IPv6Loopback));
    }

    [Fact]
    public void NotificationOptionsValidator_ValidatesOptionalRecipient()
    {
        var validator = new NotificationOptionsValidator();
        Assert.True(validator.Validate(null, new NotificationOptions { NoteCreatedRecipient = "" }).Succeeded);
        Assert.True(validator.Validate(null, new NotificationOptions { NoteCreatedRecipient = "ops@example.com" }).Succeeded);
        Assert.True(validator.Validate(null, new NotificationOptions { NoteCreatedRecipient = "bad\r\n@example.com" }).Failed);
        Assert.True(validator.Validate(null, new NotificationOptions { NoteCreatedRecipient = "Display <ops@example.com>" }).Failed);
    }

    [Fact]
    public async Task StarterDbContext_StoresCompactJsonTags_AndSupportsNullableDateTimeOffsetOnSqlite()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();

        var options = new DbContextOptionsBuilder<StarterDbContext>()
            .UseSqlite(conn)
            .Options;

        await using var db = new StarterDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var note = new NoteItem
        {
            Title = "Compact",
            Content = "JSON check",
            Tags = ["alpha", "beta"],
            CreatedUtc = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.FromHours(2)),
            UpdatedUtc = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero)
        };
        db.Notes.Add(note);
        await db.SaveChangesAsync();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Tags FROM Notes LIMIT 1;";
        string? rawTags = cmd.ExecuteScalar() as string;
        Assert.Equal("[\"alpha\",\"beta\"]", rawTags);

        NoteItem reloaded = await db.Notes.AsNoTracking().SingleAsync();
        Assert.Equal(TimeSpan.Zero, reloaded.CreatedUtc.Offset);
        Assert.Equal(new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero), reloaded.CreatedUtc);

        // Also exercise nullable DateTimeOffset? converter ordering & filtering on SQLite.
        using var nullableConn = new SqliteConnection("Data Source=:memory:");
        nullableConn.Open();
        var nullableOpts = new DbContextOptionsBuilder<NullableDateContext>().UseSqlite(nullableConn).Options;
        await using var ndb = new NullableDateContext(nullableOpts);
        await ndb.Database.EnsureCreatedAsync();
        ndb.Items.AddRange(
            new NullableDateItem { Id = 1, ExpiresUtc = null },
            new NullableDateItem { Id = 2, ExpiresUtc = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero) },
            new NullableDateItem { Id = 3, ExpiresUtc = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero) });
        await ndb.SaveChangesAsync();

        List<int> ordered = await ndb.Items.Where(i => i.ExpiresUtc != null).OrderBy(i => i.ExpiresUtc).Select(i => i.Id).ToListAsync();
        Assert.Equal([3, 2], ordered);
        Assert.Equal(1, await ndb.Items.Where(i => i.ExpiresUtc == null).Select(i => i.Id).SingleAsync());
    }

    [Fact]
    public async Task HealthCorsRoute_OnUnhandled500_OmitsAllowCredentials_AndIncludesSecurityHeaders()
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
        app.MapGet("/health-boom", () => { throw new InvalidOperationException("boom"); })
            .RequireCors(Bootstrap.HealthCorsPolicy);

        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using var req = new HttpRequestMessage(HttpMethod.Get, "/health-boom");
            req.Headers.Add("Origin", "https://allowed.example.com");
            using HttpResponseMessage resp = await http.SendAsync(req);

            Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);
            Assert.Equal("https://allowed.example.com", resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
            Assert.False(resp.Headers.Contains("Access-Control-Allow-Credentials"));
            Assert.Equal("nosniff", resp.Headers.GetValues("X-Content-Type-Options").Single());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static ForwardedHeadersOptions BuildOptions(Dictionary<string, string?> values)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(values);
        builder.ConfigureForwardedHeaders();
        using WebApplication app = builder.Build();
        return app.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
    }

    private sealed class NullableDateItem
    {
        public int Id { get; set; }
        public DateTimeOffset? ExpiresUtc { get; set; }
    }

    private sealed class NullableDateContext(DbContextOptions<NullableDateContext> options) : DbContext(options)
    {
        public DbSet<NullableDateItem> Items => Set<NullableDateItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var converter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTimeOffset?, long?>(
                v => v.HasValue ? v.Value.UtcTicks : null,
                v => v.HasValue ? new DateTimeOffset(v.Value, TimeSpan.Zero) : null);
            modelBuilder.Entity<NullableDateItem>().Property(i => i.ExpiresUtc).HasConversion(converter);
        }
    }
}
