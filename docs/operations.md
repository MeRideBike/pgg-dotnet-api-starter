# Operations Runbook

## Health & Readiness Probes

- **Liveness (`GET /health`):** Returns `200 OK` `{ "status": "ok" }` once Kestrel is accepting requests.
- **Readiness (`GET /readyz`):**
  - Returns `200 OK` `{ "status": "ready", "attempts": N }` once `DatabaseWarmupService` completes `IDbWarmupProbe.WarmupAsync`.
  - Returns `503 Service Unavailable` `{ "status": "warming_up", "attempts": N }` while warming up (intentionally omits raw exception messages from anonymous HTTP responses).
- **HTTP response envelope note:** Application handler responses (`200`/`201`/`400`/`404`), `429` rate-limit rejections, and unhandled `500` responses return `ApiResponse<T>`. Framework-generated errors (such as malformed JSON, invalid route/query type binding, or unmatched paths) return ASP.NET Core's standard empty `400`/`404` responses unless `UseStatusCodePages` is added. `/health` and `/readyz` intentionally return bare `{ status }` objects.

## Structured Log Event IDs

### `PGG.ApiStarter.Core` & `PGG.ApiStarter.Api`
- **`3101` (`Information`):** `DatabaseWarmupService` succeeded after `Attempts`.
- **`3102` (`Information`):** Expected transient / Azure SQL auto-pause failure; retrying with exponential backoff.
- **`3103` (`Warning`):** Unexpected warmup failure; retrying with backoff.
- **`3104` (`Error`):** Warmup stopped after reaching `MaxAttempts` (service remains `IsReady = false`).
- **`3201` (`Information`):** `ConsoleEmailService` emitted email with `body=[redacted]`.
- **`3202` (`Information`):** `ConsoleEmailService` emitted email with sanitized body (`LogBody = true`).
- **`3211` (`Information`):** `SmtpEmailService` sent email.
- **`3212` (`Warning`):** `SmtpEmailService` send canceled.
- **`3213` (`Error`):** `SmtpEmailService` SMTP protocol/transport failure.
- **`3214` (`Error`):** `SmtpEmailService` unexpected failure (including `TimeoutException` from enforced async `Email:TimeoutMs`).
- **`3301` (`Warning`):** `NoteEndpoints` post-commit best-effort email notification failed (note remains persisted and endpoint still returns `201`).

### `PGG.Diagnostics.AspNetCore`
- **`1001–1005` / `1011–1012`:** `RequestLogMiddleware` request timings, slow warnings, unhandled exceptions, client aborts, and ThreadPool snapshots.
- **`2001`:** `LoggerPrettyExtensions.LogObject` (`HeartbeatRefreshTask`).
- **`2101–2105`:** `ThreadWatchdog` periodic snapshots and saturation warnings.
- **`2201–2204`:** `MemoryWatchdog` periodic RSS/heap telemetry and sample failures.
- **`2301–2306`:** `UniversalRefresher` lifecycle events.

## Production Hardening Checklist

1. Wire authentication (OIDC/JWT) and place `app.UseAuthentication()` **before** `UseCorrelationScope()` and `UseRateLimiter()` (keeping `UseCors` before `UseRateLimiter` so `429` retains CORS headers), then attach `.RequireAuthorization(Policies.ApiRead / Policies.ApiWrite)` to domain endpoints.
2. Replace `UseSqlite` + `SqliteWarmupProbe` with your production EF Core provider, `EnableRetryOnFailure()`, `MigrateAsync()`, and `SqlTransientErrorClassifier` predicate.
3. Configure `Cors:Origins`, `ForwardedHeaders:KnownProxies` / `KnownNetworks`, and `Diagnostics:RequestLogging:TrustedProxies` explicitly for your ingress topology. Replace `AllowedHosts: "*"` with explicit hostnames — especially before enabling `ForwardedHeaders:TrustForwardedHost = true` (which fails startup otherwise).
4. Set `Email:Mode = Smtp` with secrets injected via environment variables / secret manager and keep `Email:EnableSsl = true`. For guaranteed notification delivery, replace best-effort post-commit `IEmailService` calls with a transactional outbox.
5. Keep `OpenApi:Enabled = false` on public production hosts unless intentionally published.
6. Run the container as non-root (`USER $APP_UID` in `src/PGG.ApiStarter.Api/Dockerfile`). Its default SQLite path is `/app/data/starter.db` — mount persistent storage (or writable volume under `--read-only` rootfs) if keeping SQLite.
