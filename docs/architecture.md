# Architecture

`pgg-dotnet-api-starter` splits reusable API/EF Core primitives from the runnable host while directly consuming `PGG.Diagnostics.AspNetCore v0.1.0` from GitHub Releases.

```mermaid
flowchart LR
    Client["HTTP Client / SPA"] --> FWD["UseForwardedHeaders (fail-closed)"]
    FWD --> SEC["UseSecurityHeaders"]
    SEC --> ERR["GlobalExceptionHandler (+CORS & sec headers on 500)"]
    ERR --> CORR["CorrelationScopeMiddleware"]
    CORR --> REQ["UsePggRequestLogging (PGG.Diagnostics)"]
    REQ --> CORS["UseCors ('spa')"]
    CORS --> RL["UseRateLimiter"]
    RL --> AUTH["UseAuthorization (Policies)"]
    AUTH --> EP["Minimal API Endpoints (/health, /readyz, /api/notes)"]
    EP --> DB["StarterDbContext (SQLite / EF Core)"]
    EP --> MAIL["IEmailService (Console / SMTP)"]
    WARM["DatabaseWarmupService (IDbWarmupProbe)"] --> DB
    HB["HeartbeatRefreshTask (UniversalRefresher)"] --> DB
```

## Projects

- **`src/PGG.ApiStarter.Core`** (`net10.0`, `IsTrimmable=true`, packable `.nupkg` + `.snupkg`):
  - `Data/`: `DbExecutionExtensions`, `IDbWarmupProbe`, `DatabaseWarmupState`, `DatabaseWarmupOptions`, `DatabaseWarmupService`, `SqlTransientErrorClassifier`, `JsonCollectionConverter`, `PaginationExtensions` / `PagedResult<T>`.
  - `Email/`: `IEmailService`, `EmailSettings`, `EmailSettingsValidator`, `ConsoleEmailService`, `SmtpEmailService` (`ISmtpTransport` seam), `EmailServiceCollectionExtensions`.
  - `Web/`: `ApiResponse<T>` / `ApiResponse`, `Policies`, `CorsPolicyEvaluator`, `CorrelationScopeMiddleware`.
  - Depends only on `Microsoft.AspNetCore.App` (shared framework) and `Microsoft.EntityFrameworkCore` (`10.0.16`). **Zero** `Microsoft.Data.SqlClient` dependency.
- **`src/PGG.ApiStarter.Api`** (`net10.0`, `Microsoft.NET.Sdk.Web`):
  - Modular `partial class Bootstrap` hosting files (`ConfigurationAndCors`, `ForwardedHeaders`, `Diagnostics`, `OpenApi`, `Database`, `EmailAndServices`, `RateLimiting`, `Pipeline`).
  - Directly consumes **`PGG.Diagnostics.AspNetCore v0.1.0`** via pinned SHA-256 GitHub Release download (`scripts/fetch-deps.{ps1,sh}`).
  - Runs SQLite out-of-the-box with `SqliteWarmupProbe`, `HeartbeatRefreshTask`, and built-in `--smoke-test` verification.
- **`tests/PGG.ApiStarter.Tests`** (`net10.0`, xUnit + Coverlet + `WebApplicationFactory`):
  - Exercises real SQLite persistence, retryable execution strategies, deterministic `TimeProvider` backoff loops, header-injection guards, CORS/policy matrices, correlation sanitization, rate limiting, and unhandled-500 CORS preservation.

## Key Invariants

- **Fail-closed defaults:** `ForwardedHeaders.None` until explicit proxies/CIDRs are configured (`XForwardedHost` stays disabled unless `TrustForwardedHost = true` with explicit `AllowedHosts`); `TrustForwardedHeaders = false` on `RequestLogMiddleware`; `CorsPolicyEvaluator` denies all origins unless listed (or Development localhost); `EmailSettings.Mode = Console` with `LogBody = false`; SMTP requires `EnableSsl = true` unless `AllowInsecureSmtp = true`.
- **Pipeline auth note:** When adding authentication, insert `UseAuthentication()` before `UseCorrelationScope()` and `UseRateLimiter()` so `accountId` scopes and `uid:` rate-limit partitions populate correctly.
- **Single-instance CORS evaluator:** Captured directly by delegate callbacks to avoid `BuildServiceProvider()` leaks; global `500` handler omits `Access-Control-Allow-Credentials` on credential-less `HealthCorsPolicy` routes and re-applies security headers.
- **No silent sensitive leaks:** `/readyz` omits raw exception messages; `ConsoleEmailService` redacts bodies by default; global 500 handler returns a uniform envelope without stack traces or internal messages.
- **No open-relay endpoint:** `POST /api/notes` sends notifications solely to operator-configured `Notifications:NoteCreatedRecipient`, never to request-supplied addresses.
