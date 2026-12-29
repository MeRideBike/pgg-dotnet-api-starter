# Changelog

All notable changes to **PGG.ApiStarter.Core** and **pgg-dotnet-api-starter** are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - 2026-12-29

### Added
- Standalone `PGG.ApiStarter.Core` (`net10.0` LTS, `IsTrimmable=true`) containing:
  - `DbExecutionExtensions`: generic `DbContext` `InRetryableTransactionAsync` and `InRetryableTransactionAutoCommitAsync` (value & void overloads, active-transaction guard, rollback on `CancellationToken.None`).
  - `DatabaseWarmupService`, `IDbWarmupProbe`, `DatabaseWarmupState`, and provider-free `SqlTransientErrorClassifier` (Azure SQL Serverless auto-pause `40613` and related transient codes with `TimeProvider`-injected exponential backoff).
  - `JsonCollectionConverter` & `HasJsonCollectionConversion<T>` (paired `ValueConverter` + `ValueComparer` with source-generated AOT/trim-safe overload and annotated reflection overload).
  - `PaginationExtensions.PaginateAsync` & `PagedResult<T>` (`pageNumber >= 1`, `pageSize` clamped to `[1, maxPageSize]`, overflow-safe offset, short-circuit when empty, `CancellationToken`).
  - Dual `Console` / `SMTP` `IEmailService` transport (`EmailSettingsValidator` with `ValidateOnStart`, fail-closed TLS requirement, CR/LF header-injection guards, redacted console logging by default, `ISmtpTransport` test seam).
  - `ApiResponse` uniform envelope, role/claim `Policies` (`Admin`, `api:read`, `api:write`, `api:admin`), config-driven dot-boundary `CorsPolicyEvaluator` (no `BuildServiceProvider()` leak), and sanitized `CorrelationScopeMiddleware`.
- Reference `PGG.ApiStarter.Api` host consuming `PGG.Diagnostics.AspNetCore v0.1.0` directly from GitHub Releases via SHA-256-verified `scripts/fetch-deps.{ps1,sh}` and `nuget.config` `<packageSourceMapping>`.
- Modular `partial class Bootstrap` hosting setup (Kestrel hardening, fail-closed `ForwardedHeaders`, CORS-preserving global 500 handler, security headers, rate limiting, SQLite out-of-the-box, gated .NET 10 OpenAPI, multi-stage non-root `Dockerfile`, and `--smoke-test` mode).
- Semantic xUnit unit and `WebApplicationFactory` SQLite integration test suite (`PGG.ApiStarter.Tests`).
- SHA-pinned CI, CodeQL, and SLSA-attested Release workflows under PolyForm Noncommercial License 1.0.0.