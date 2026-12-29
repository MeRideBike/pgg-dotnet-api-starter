# Configuration Reference

All defaults ship secret-free in `src/PGG.ApiStarter.Api/appsettings.json`. Override via environment variables (double underscore `__` separator), user secrets, or your orchestrator's secret manager.

## `ConnectionStrings`
| Key | Default | Notes |
|---|---|---|
| `ConnectionStrings:Default` | `Data Source=starter.db` | SQLite out-of-the-box. Replace `UseSqlite` + `SqliteWarmupProbe` for SQL Server / PostgreSQL. |

## `DatabaseWarmup`
| Key | Default | Notes |
|---|---|---|
| `InitialDelay` | `00:00:05` | Delay before the first retry (`>= 0`). |
| `BackoffFactor` | `1.5` | Finite exponential multiplier (`>= 1.0`). |
| `MaxDelay` | `00:01:00` | Maximum delay cap (`>= InitialDelay`). |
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

## `Email`
| Key | Default | Notes |
|---|---|---|
| `Mode` | `Console` | `Console` or `Smtp`. Validated at startup (`ValidateOnStart`). |
| `FromAddress` | `""` | Required valid bare email address when `Mode = Smtp`. |
| `FromName` | `""` | Optional display name (CR/LF/control chars rejected). |
| `SmtpHost` | `""` | Required hostname without whitespace/control chars when `Mode = Smtp`. |
| `SmtpPort` | `587` | Must be `1..65535`. |
| `EnableSsl` | `true` | TLS enabled by default. |
| `AllowInsecureSmtp` | `false` | Fail-closed: must explicitly opt in if `EnableSsl = false`. |
| `Username` / `Password` | `""` | Must either both be set or both be empty. Inject via env/secrets, never source control. |
| `TimeoutMs` | `10000` | Valid range `100..120000` ms. |
| `LogBody` | `false` | Redacts message bodies in `ConsoleEmailService` unless explicitly enabled. |

## `Cors` & `ForwardedHeaders`
| Key | Default | Notes |
|---|---|---|
| `Cors:Origins` | `[]` | Exact HTTP/HTTPS origins (wildcards `*`, paths, queries, fragments, userinfo ignored). |
| `Cors:DomainSuffixes` | `[]` | Optional HTTPS-only suffixes matched on exact domain or dot boundary (e.g. `example.com`). |
| `Cors:DevelopmentOrigins` | `["http://localhost:5173", "https://localhost:5173"]` | Allowed strictly when `ASPNETCORE_ENVIRONMENT=Development`. |
| `ForwardedHeaders:KnownProxies` | `[]` | Exact proxy IP addresses. Empty keeps `ForwardedHeaders.None` (fail-closed). |
| `ForwardedHeaders:KnownNetworks` | `[]` | CIDR networks parsed via `System.Net.IPNetwork.TryParse` (`KnownIPNetworks`). |
| `ForwardedHeaders:ForwardLimit` | `1` | Clamped to `1..16`. |

## `Diagnostics` & `OpenApi`
- `Diagnostics:Console`, `Diagnostics:RequestLogging`, `Diagnostics:ThreadWatchdog`, and `Diagnostics:MemoryWatchdog` map directly to **`PGG.Diagnostics.AspNetCore v0.1.0`** (see its [configuration docs](https://github.com/MeRideBike/pgg-diagnostics-aspnet/blob/main/docs/configuration.md)).
- `Diagnostics:RequestLogging:TrustForwardedHeaders` defaults to `false`.
- `OpenApi:Enabled` defaults to `false` in `appsettings.json` (`true` in `appsettings.Development.json`), exposing `/openapi/v1.json`.
- `Notifications:NoteCreatedRecipient` is empty by default (`dev-sink@example.local` in Development).
