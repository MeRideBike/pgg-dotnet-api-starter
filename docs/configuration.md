# Configuration Reference

All defaults ship secret-free in `src/PGG.ApiStarter.Api/appsettings.json`. Override via environment variables (double underscore `__` separator), user secrets, or your orchestrator's secret manager.

## `ConnectionStrings`
| Key | Default | Notes |
|---|---|---|
| `ConnectionStrings:Default` | `Data Source=starter.db` | SQLite out-of-the-box (`WAL` + `busy_timeout=5000` on file-backed DBs; `StarterDbContext` stores `DateTimeOffset`/`DateTimeOffset?` as UTC ticks on SQLite, normalizing offsets to `+00:00` on read). Replace `UseSqlite` + `SqliteWarmupProbe` for SQL Server / PostgreSQL. |

## `DatabaseWarmup`
Validated at startup (`DatabaseWarmupOptionsValidator` + `.ValidateOnStart()`):

| Key | Default | Notes |
|---|---|---|
| `InitialDelay` | `00:00:05` | Delay before the first retry (`>= 0`, `<= MaxTimerDelay` ~49.7 days; must be `> 0` when `MaxAttempts == 0`). |
| `BackoffFactor` | `1.5` | Finite exponential multiplier (`>= 1.0`). |
| `MaxDelay` | `00:01:00` | Maximum delay cap (`>= InitialDelay`, `<= MaxTimerDelay`). |
| `JitterFraction` | `0.1` (`0.0` in library default) | Optional finite symmetric jitter (`0.0..0.5`) reducing thundering-herd wakeups against auto-paused DBs. |
| `MaxAttempts` | `0` | `0` retries indefinitely until host shutdown; `> 0` stops after N attempts leaving `IsReady = false`. |

For Azure SQL Serverless (`40613`), configure `DatabaseWarmupOptions.TransientErrorPredicate` in code:

```csharp
builder.Services.Configure<DatabaseWarmupOptions>(opts =>
{
    opts.TransientErrorPredicate = ex =>
        (ex is SqlException sqlEx &&
         SqlTransientErrorClassifier.ContainsTransientErrorNumber(sqlEx.Errors.Cast<SqlError>().Select(e => e.Number)))
        || SqlTransientErrorClassifier.IsTransient(ex);
});
```

## `Email` & `Notifications`
| Key | Default | Notes |
|---|---|---|
| `Email:Mode` | `Console` | `Console` or `Smtp`. Validated at startup (`ValidateOnStart`). |
| `Email:FromAddress` | `""` | Required valid bare email address when `Mode = Smtp`. |
| `Email:FromName` | `""` | Optional display name (CR/LF/control chars rejected). |
| `Email:SmtpHost` | `""` | Required hostname without whitespace/control chars when `Mode = Smtp`. |
| `Email:SmtpPort` | `587` | Must be `1..65535`. Note: built-in `SmtpClient` supports STARTTLS (e.g. `587`), not implicit TLS (`465`); swap MailKit behind `ISmtpTransport` for implicit TLS / OAuth2. |
| `Email:EnableSsl` | `true` | TLS enabled by default. |
| `Email:AllowInsecureSmtp` | `false` | Fail-closed: must explicitly opt in if `EnableSsl = false`. |
| `Email:Username` / `Password` | `""` | Must either both be set or both be empty. Inject via env/secrets, never source control. |
| `Email:TimeoutMs` | `10000` | Valid range `100..120000` ms. Enforced asynchronously via linked `CancellationTokenSource`. |
| `Email:LogBody` | `false` | Redacts message bodies in `ConsoleEmailService` unless explicitly enabled. |
| `Notifications:NoteCreatedRecipient` | `""` (`dev-sink@example.local` in Dev) | Validated at startup as a single bare email address when non-empty. Post-commit delivery is best-effort (`EventId 3301` on failure). |

## `Cors` & `ForwardedHeaders`
| Key | Default | Notes |
|---|---|---|
| `Cors:Origins` | `[]` | Exact HTTP/HTTPS origins (wildcards `*`, paths, queries, fragments, userinfo ignored). |
| `Cors:DomainSuffixes` | `[]` | Optional HTTPS-only suffixes matched on exact domain or dot boundary (e.g. `example.com`). |
| `Cors:DevelopmentOrigins` | `["http://localhost:5173", "https://localhost:5173"]` | Allowed strictly when `ASPNETCORE_ENVIRONMENT=Development`. Note: the .NET JSON provider omits empty arrays (`[]`), so `"Cors:DevelopmentOrigins": []` in JSON reverts to defaults; pass an empty collection via delegate/code to clear it. |
| `ForwardedHeaders:KnownProxies` | `[]` | Exact proxy IP addresses. Empty keeps `ForwardedHeaders.None` (fail-closed). |
| `ForwardedHeaders:KnownNetworks` | `[]` | CIDR networks parsed via `System.Net.IPNetwork.TryParse` (`KnownIPNetworks`). |
| `ForwardedHeaders:ForwardLimit` | `1` | Clamped to `1..16`. |
| `ForwardedHeaders:TrustForwardedHost` | `false` | Opt-in gate for `ForwardedHeaders.XForwardedHost`. Throws at startup if `true` while top-level `AllowedHosts` is empty or contains `"*"`. |

## `Diagnostics` & `OpenApi`
- `Diagnostics:Console`, `Diagnostics:RequestLogging`, `Diagnostics:ThreadWatchdog`, and `Diagnostics:MemoryWatchdog` bind the full options classes from **`PGG.Diagnostics.AspNetCore v0.1.0`** (see its [configuration docs](https://github.com/MeRideBike/pgg-diagnostics-aspnet/blob/main/docs/configuration.md)).
- `Diagnostics:RequestLogging:TrustForwardedHeaders` defaults to `false`.
- `Diagnostics:RequestLogging:UserClaimTypes` is explicitly aligned with `CorrelationScopeMiddleware` and `RateLimiting` (`accountId`, `aid`, `ClaimTypes.NameIdentifier`, `sub`).
- `OpenApi:Enabled` defaults to `false` in `appsettings.json` (`true` in `appsettings.Development.json`), exposing `/openapi/v1.json`.
