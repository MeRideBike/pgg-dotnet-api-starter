# ADR 0003: Provider-Free Warmup Loop & Retryable Transactions

- **Status:** Accepted
- **Date:** 2026-12-29

## Context
Hosted APIs targeting Azure SQL Serverless encounter transient database pauses (`40613`) during cold start, and enabling `EnableRetryOnFailure` causes EF Core to reject bare `BeginTransactionAsync` calls unless wrapped inside `CreateExecutionStrategy().ExecuteAsync(...)`. At the same time, cloning a starter repository should run locally with zero external SQL Server dependency.

## Decision
- Keep `PGG.ApiStarter.Core` free of `Microsoft.Data.SqlClient` (depends only on `Microsoft.EntityFrameworkCore` + `Microsoft.AspNetCore.App`).
- Expose `SqlTransientErrorClassifier.TransientErrorNumbers` (`40613`, `40501`, `40197`, `10928`, `10929`, `11001`, `-2`, `64`, `233`), `IDbWarmupProbe`, and a configurable `DatabaseWarmupOptions.TransientErrorPredicate` so SQL Server hosts plug in `SqlException` matching in one line without forcing `SqlClient` onto SQLite/PostgreSQL consumers.
- Default `PGG.ApiStarter.Api` to SQLite (`SqliteWarmupProbe` using `EnsureCreatedAsync`) so anyone can clone and run `--smoke-test` immediately.
- Guard `DbExecutionExtensions` against nested active transactions, roll back with a bounded timeout CTS on failure, and support optional `verifySucceeded` callbacks. Callers must keep retryable delegates idempotent (generate IDs outside `work`, avoid non-transactional side effects inside `work`, and clear/reset `ChangeTracker` state on retry).
- Default `PGG.ApiStarter.Api` to SQLite (`SqliteWarmupProbe` enabling WAL + `busy_timeout=5000` on file-backed DBs, `EnsureCreatedAsync` for zero-setup startup, and UTC-ticks conversion on SQLite for `DateTimeOffset`/`DateTimeOffset?` ordering).

## Consequences
- Lean core package, deterministic `TimeProvider`-tested backoff loop, and safe retryable transaction helpers across any EF Core provider.
- Production SQL Server or PostgreSQL deployments should swap `SqliteWarmupProbe` for `MigrateAsync` and configure `EnableRetryOnFailure` plus the `TransientErrorPredicate`.