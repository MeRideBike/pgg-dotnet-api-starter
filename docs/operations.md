# Operations Runbook

## Health & Readiness Probes

- **Liveness (`GET /health`):** Returns `200 OK` `{ "status": "ok" }` once Kestrel is accepting requests.
- **Readiness (`GET /readyz`):**
  - Returns `200 OK` `{ "status": "ready", "attempts": N }` once `DatabaseWarmupService` completes `IDbWarmupProbe.WarmupAsync`.
  - Returns `503 Service Unavailable` `{ "status": "warming_up", "attempts": N }` while warming up (intentionally omits raw exception messages from anonymous HTTP responses).

## Structured Log Event IDs

### `PGG.ApiStarter.Core`
- **`3101` (`Information`):** `DatabaseWarmupService` succeeded after `Attempts`.
- **`3102` (`Information`):** Expected transient / Azure SQL auto-pause failure; retrying with exponential backoff.
- **`3103` (`Warning`):** Unexpected warmup failure; retrying with backoff.
- **`3104` (`Error`):** Warmup stopped after reaching `MaxAttempts` (service remains `IsReady = false`).
- **`3201` (`Information`):** `ConsoleEmailService` emitted email with `body=[redacted]`.
- **`3202` (`Information`):** `ConsoleEmailService` emitted email with sanitized body (`LogBody = true`).
- **`3211` (`Information`):** `SmtpEmailService` sent email.
- **`3212` (`Warning`):** `SmtpEmailService` send canceled.
- **`3213` (`Error`):** `SmtpEmailService` SMTP protocol/transport failure.
- **`3214` (`Error`):** `SmtpEmailService` unexpected failure.

### `PGG.Diagnostics.AspNetCore`
- **`1001–1005` / `1011–1012`:** `RequestLogMiddleware` request timings, slow warnings, unhandled exceptions, client aborts, and ThreadPool snapshots.
- **`2001`:** `LoggerPrettyExtensions.LogObject` (`HeartbeatRefreshTask`).
- **`2101–2105`:** `ThreadWatchdog` periodic snapshots and saturation warnings.
- **`2201–2203`:** `MemoryWatchdog` periodic RSS/heap telemetry.
- **`2301–2306`:** `UniversalRefresher` lifecycle events.

## Production Hardening Checklist

1. Attach `.RequireAuthorization(Policies.ApiRead / Policies.ApiWrite)` to `/api/notes` (or your domain endpoints) once your authentication provider (OIDC/JWT) is configured.
2. Replace `UseSqlite` + `SqliteWarmupProbe` with your production EF Core provider, `EnableRetryOnFailure()`, `MigrateAsync()`, and `SqlTransientErrorClassifier` predicate.
3. Configure `Cors:Origins`, `ForwardedHeaders:KnownProxies` / `KnownNetworks`, and `Diagnostics:RequestLogging:TrustedProxies` explicitly for your ingress topology.
4. Set `Email:Mode = Smtp` with secrets injected via environment variables / secret manager and keep `Email:EnableSsl = true`.
5. Keep `OpenApi:Enabled = false` on public production hosts unless intentionally published.
6. Run the container as non-root (`USER $APP_UID` in `src/PGG.ApiStarter.Api/Dockerfile`) and mount persistent storage if keeping SQLite.
