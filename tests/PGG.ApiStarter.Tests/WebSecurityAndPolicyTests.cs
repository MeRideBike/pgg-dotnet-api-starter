using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PGG.ApiStarter.Core.Web;
using Xunit;

namespace PGG.ApiStarter.Tests;

public sealed class WebSecurityAndPolicyTests
{
    [Theory]
    [InlineData("https://app.example.com", "Production", true)]
    [InlineData("https://app.example.com/", "Production", true)]
    [InlineData("https://sub.domain.test", "Production", true)]
    [InlineData("http://sub.domain.test", "Production", false)]
    [InlineData("https://evil-domain.test", "Production", false)]
    [InlineData("https://app.example.com/path", "Production", false)]
    [InlineData("https://user:pass@app.example.com", "Production", false)]
    [InlineData("*", "Production", false)]
    [InlineData("http://localhost:5173", "Production", false)]
    [InlineData("http://localhost:5173", "Development", true)]
    [InlineData("", "Development", false)]
    public void CorsPolicyEvaluator_EnforcesExactDotBoundaryAndEnvironmentRules(string origin, string envName, bool expected)
    {
        var evaluator = new CorsPolicyEvaluator(
            ["https://app.example.com", "*"],
            new StubEnvironment(envName),
            ["domain.test"]);

        Assert.Equal(expected, evaluator.IsAllowedOrigin(origin));
    }

    [Fact]
    public async Task Policies_EvaluateRolesAndPermissionClaims()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(Policies.AddStarterPolicies);
        using ServiceProvider provider = services.BuildServiceProvider();
        IAuthorizationService auth = provider.GetRequiredService<IAuthorizationService>();

        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        Assert.False((await auth.AuthorizeAsync(anonymous, Policies.ApiRead)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(anonymous, Policies.Admin)).Succeeded);

        // Unauthenticated ClaimsIdentity carrying Admin role claim must still be denied.
        var spoofedUnauth = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Admin")]));
        Assert.False((await auth.AuthorizeAsync(spoofedUnauth, Policies.Admin)).Succeeded);

        var noRoleUser = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "u1")],
            authenticationType: "Test"));
        Assert.False((await auth.AuthorizeAsync(noRoleUser, Policies.ApiRead)).Succeeded);

        var permUser = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("permission", "api:read"), new Claim("perm", "api:write")],
            authenticationType: "Test"));
        Assert.True((await auth.AuthorizeAsync(permUser, Policies.ApiRead)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(permUser, Policies.ApiWrite)).Succeeded);

        var scopedUser = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("scope", "profile, API:WRITE"), new Claim("accountId", "42")],
            authenticationType: "Test"));

        Assert.True((await auth.AuthorizeAsync(scopedUser, Policies.ApiWrite)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(scopedUser, Policies.ApiAdmin)).Succeeded);

        var admin = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Admin")],
            authenticationType: "Test"));
        Assert.True((await auth.AuthorizeAsync(admin, Policies.Admin)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(admin, Policies.ApiAdmin)).Succeeded);
    }

    [Theory]
    [InlineData("abc-123_XYZ.1:2/3", "fallback", "abc-123_XYZ.1:2/3")]
    [InlineData("bad\r\ninjection", "trace-1", "trace-1")]
    [InlineData("bad space", "trace-2", "trace-2")]
    [InlineData("bad\u202Ebdi", "trace-3", "trace-3")]
    [InlineData("", "trace-4", "trace-4")]
    public void CorrelationScopeMiddleware_SanitizesUntrustedHeaders(string raw, string fallback, string expected)
    {
        Assert.Equal(expected, CorrelationScopeMiddleware.SanitizeCorrelationId(raw, fallback));
        Assert.Equal("trace-5", CorrelationScopeMiddleware.SanitizeCorrelationId(new string('a', 65), "trace-5"));
    }

    [Fact]
    public async Task CorrelationScopeMiddleware_SetsItemAndCapturesScope()
    {
        var loggerFactory = new ScopeCapturingLoggerFactory();
        var context = new DefaultHttpContext { TraceIdentifier = "trace-fallback" };
        context.Request.Headers[CorrelationScopeMiddleware.HeaderName] = "req-42";
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("accountId", "99\r\n\u061C")],
            authenticationType: "Test"));

        var middleware = new CorrelationScopeMiddleware(_ => Task.CompletedTask, loggerFactory);
        await middleware.InvokeAsync(context);

        Assert.Equal("req-42", context.Items[CorrelationScopeMiddleware.ItemKey]);
        Assert.NotNull(loggerFactory.LastScope);
        Assert.Equal("req-42", loggerFactory.LastScope["corrId"]);
        Assert.Equal("99   ", loggerFactory.LastScope["accountId"]);
        Assert.Equal("corrId=req-42 accountId=99   ", loggerFactory.LastScopeText);
    }

    private sealed class StubEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private sealed class ScopeCapturingLoggerFactory : ILoggerFactory
    {
        public Dictionary<string, object?>? LastScope { get; private set; }
        public string? LastScopeText { get; private set; }

        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose() { }

        private sealed class Logger(ScopeCapturingLoggerFactory owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                owner.LastScopeText = state.ToString();
                if (state is IEnumerable<KeyValuePair<string, object?>> kvps)
                {
                    owner.LastScope = kvps.ToDictionary(k => k.Key, k => k.Value);
                }

                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
        }
    }
}
