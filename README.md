# pgg-dotnet-api-starter

[![CI](https://github.com/MeRideBike/pgg-dotnet-api-starter/actions/workflows/ci.yml/badge.svg)](https://github.com/MeRideBike/pgg-dotnet-api-starter/actions/workflows/ci.yml)
[![CodeQL](https://github.com/MeRideBike/pgg-dotnet-api-starter/actions/workflows/codeql.yml/badge.svg)](https://github.com/MeRideBike/pgg-dotnet-api-starter/actions/workflows/codeql.yml)
[![Release](https://img.shields.io/github/v/release/MeRideBike/pgg-dotnet-api-starter?include_prereleases&label=release)](https://github.com/MeRideBike/pgg-dotnet-api-starter/releases)
[![SLSA Provenance](https://img.shields.io/badge/provenance-SLSA%20attested-blue)](https://github.com/MeRideBike/pgg-dotnet-api-starter/releases)
[![.NET 10 LTS](https://img.shields.io/badge/.NET-10%20LTS-512BD4)](https://dotnet.microsoft.com/en-us/download/dotnet)
[![License: PolyForm Noncommercial 1.0.0](https://img.shields.io/badge/License-PolyForm%20Noncommercial%201.0.0-orange)](https://polyformproject.org/licenses/noncommercial/1.0.0)

Production-minded **.NET 10 LTS** Web API starter and reusable `PGG.ApiStarter.Core` primitive library — directly consuming [**PGG.Diagnostics.AspNetCore v0.1.0**](https://github.com/MeRideBike/pgg-diagnostics-aspnet) from GitHub Releases with zero-auth SHA-256 verification.

[Quick Start](#quick-start) · [Sample Output](#sample-output) · [Architecture](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/docs/architecture.md) · [Configuration](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/docs/configuration.md) · [Operations](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/docs/operations.md) · [ADRs](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/docs/adr/README.md) · [Security](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/SECURITY.md)

## Why This Starter Exists

Most ASP.NET Core templates stop at `WeatherForecast`. This repo turns battle-tested backend patterns into a clean, tested, fail-closed `.NET 10 LTS` baseline that clones and runs immediately with **zero external infrastructure** (SQLite + Console email out-of-the-box) while staying ready for SQL Server / Azure SQL Serverless and SMTP in production:

- **Retryable EF Core transactions (`DbExecutionExtensions`)** — generic `DbContext` `InRetryableTransactionAsync` and `InRetryableTransactionAutoCommitAsync` (value & void overloads + optional `verifySucceeded`) wrapping `CreateExecutionStrategy().ExecuteAsync(...)`, guarding against nested active transactions, and rolling back with a bounded 5s timeout CTS on failure.
- **Azure SQL Serverless warmup loop (`DatabaseWarmupService` + `IDbWarmupProbe`)** — `TimeProvider`-injected exponential backoff (`5s * 1.5^n`, capped at `60s`, optional symmetric jitter) tolerating auto-pause (`40613`) and transient blips without crashing container startup or blocking Kestrel binding. Ships provider-free (`SqlTransientErrorClassifier` contains codes `40613`, `40501`, `40197`, `10928`, `10929`, `11001`, `-2`, `64`, `233` with zero `Microsoft.Data.SqlClient` bloat in `Core`, iterative cycle-safe exception traversal).
- **Change-tracker-safe JSON collections (`JsonCollectionConverter`)** — paired `ValueConverter<List<T>, string>` + `ValueComparer<List<T>>` (`HasJsonCollectionConversion`) with an AOT/trim-safe `JsonTypeInfo<List<T>>` overload and annotated reflection overload (compact JSON persisted in `Notes.Tags`).
- **Bounded pagination (`PaginationExtensions.PaginateAsync`)** — normalizes `pageNumber >= 1`, clamps `pageSize` to `[1, maxPageSize]` (default `100`), prevents offset overflow, short-circuits `Skip`/`Take` when empty, and honors `CancellationToken`.
- **Dual Console / SMTP email (`IEmailService`)** — startup-validated (`ValidateOnStart`), fail-closed TLS requirement (`EnableSsl = true`, explicit `AllowInsecureSmtp` opt-in for non-TLS relays), enforced async `Email:TimeoutMs` via linked CTS, CR/LF header-injection guards, redacted console logging by default (`LogBody = false`), and testable `ISmtpTransport` seam. (Uses BCL `SmtpClient` for STARTTLS and zero extra deps; swap in MailKit behind `ISmtpTransport` if you need implicit TLS on port 465, OAuth2 SMTP, or advanced MIME.)
- **Fail-closed web defaults** — `ForwardedHeaders.None` until explicit proxies/CIDRs are configured (`XForwardedHost` opt-in gated on explicit `AllowedHosts`), DI-resolved dot-boundary `CorsPolicyEvaluator` (no `BuildServiceProvider()` leak), sanitized ASCII `CorrelationScopeMiddleware` (human-readable under text formatters and structured for JSON/OTel sinks), role/`permission`/`perm`/`scope` `Policies` (`Admin` requires authenticated user), uniform `ApiResponse<T>` envelopes on handlers/`429`/`500`, IPv6 `/64` rate limiting (`429` JSON), CORS- and security-header-preserving global `500` handler, and gated .NET 10 OpenAPI.
- **Observability wired end-to-end** — consumes `PGG.Diagnostics.AspNetCore v0.1.0` (`SpacerConsoleFormatter`, `RequestLogMiddleware`, `ThreadWatchdog`, `MemoryWatchdog`, `UniversalRefresher`, and `LoggerPrettyExtensions.LogObject`).

> **Demo security note:** `/api/notes` is intentionally anonymous for zero-friction local evaluation, and `POST /api/notes` only sends email to the operator-configured `Notifications:NoteCreatedRecipient` address (never to request-supplied recipients). Attach `.RequireAuthorization(Policies.ApiRead / Policies.ApiWrite)` once your IdP/JWT scheme is wired — see [docs/operations.md](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/docs/operations.md).

## Quick Start

Requires **.NET 10 SDK** (`10.0.100+`, `latestFeature` roll-forward). No SQL Server, Docker daemon, or GitHub token required.

```bash
git clone https://github.com/MeRideBike/pgg-dotnet-api-starter.git
cd pgg-dotnet-api-starter

# Downloads PGG.Diagnostics.AspNetCore v0.1.0 from GitHub Releases and verifies SHA-256
./scripts/fetch-deps.sh       # Windows PowerShell: .\scripts\fetch-deps.ps1

dotnet restore PGG.ApiStarter.sln
dotnet build PGG.ApiStarter.sln --no-restore --configuration Release
dotnet test PGG.ApiStarter.sln --no-build --configuration Release
dotnet run --project src/PGG.ApiStarter.Api/PGG.ApiStarter.Api.csproj --no-build --configuration Release -- --smoke-test
```

### Run the API Interactively

```bash
dotnet run --project src/PGG.ApiStarter.Api/PGG.ApiStarter.Api.csproj
# Development enables OpenAPI at /openapi/v1.json, plus /health, /readyz, and /api/notes
```

### Container Build

Multi-stage non-root image (`mcr.microsoft.com/dotnet/sdk:10.0` → `aspnet:10.0`, `USER $APP_UID`, port `8080`, runs `scripts/fetch-deps.sh` during build):

```bash
docker build -f src/PGG.ApiStarter.Api/Dockerfile -t pgg-dotnet-api-starter:local .
docker run --rm -p 8080:8080 pgg-dotnet-api-starter:local
```

> Note: Docker CLI was not installed in the authoring environment, so the `Dockerfile` has not been build-tested locally yet.

## Sample Output

Excerpt captured verbatim from `PGG.ApiStarter.Api -- --smoke-test` showing `DatabaseWarmupService[3101]`, redacted `ConsoleEmailService[3201]`, `RequestLogMiddleware[1002]` / `[1004]`, `CorrelationScopeMiddleware` (`=> corrId=smoke-trace-001`), `ThreadWatchdog[2101]`, and `MemoryWatchdog[2201]`:

```text
05:23:59Z info: DatabaseWarmupService[3101] Database warmup succeeded after 1 attempt(s).

05:24:00Z info: ConsoleEmailService[3201] CONSOLE EMAIL
                                            format=text
                                            to=smoke-sink@example.local
                                            subject=Note created: Starter smoke check
                                            bodyLen=78
                                            body=[redacted]
                                          => SpanId:d01116675ac5ceaf, TraceId:648fb11f5b23005c3ddc7de097aaea0b, ParentId:0000000000000000
                                          => ConnectionId:0HNR5DFOOGCS4
                                          => RequestPath:/api/notes RequestId:0HNR5DFOOGCS4:00000003
                                          => corrId=smoke-trace-001

05:24:00Z warn: RequestLogMiddleware[1002] req POST /api/notes
                                             durMs=302.2
                                             status=201
                                             ip=127.0.0.1
                                             user=anon
                                             ua=-
                                           => SpanId:d01116675ac5ceaf, TraceId:648fb11f5b23005c3ddc7de097aaea0b, ParentId:0000000000000000
                                           => ConnectionId:0HNR5DFOOGCS4
                                           => RequestPath:/api/notes RequestId:0HNR5DFOOGCS4:00000003
                                           => corrId=smoke-trace-001

05:24:00Z info: RequestLogMiddleware[1004] ThreadPool snapshot
                                             workersUsed=1/32767 avail=32766
                                             ioUsed=0/1000
                                             threads=60
                                             pending=0
                                           => SpanId:d01116675ac5ceaf, TraceId:648fb11f5b23005c3ddc7de097aaea0b, ParentId:0000000000000000
                                           => ConnectionId:0HNR5DFOOGCS4
                                           => RequestPath:/api/notes RequestId:0HNR5DFOOGCS4:00000003
                                           => corrId=smoke-trace-001

05:24:00Z info: HeartbeatRefreshTask[2001] API heartbeat snapshot
                                           {
                                             "Service": "pgg-api-starter",
                                             "NotesCount": 1,
                                             "DbReady": true
                                           }

SMOKE TEST PASS: /health, /readyz, CRUD, pagination, correlation, email[3201], warmup[3101], watchdogs[2101,2201], refresher[2301,2001], reqlog[1001/1002].
```

## Installing `PGG.ApiStarter.Core`

Packages are distributed via **[GitHub Releases](https://github.com/MeRideBike/pgg-dotnet-api-starter/releases)** (not published to `nuget.org`). Each release includes `PGG.ApiStarter.Core.<version>.nupkg`, `.snupkg`, `SHA256SUMS.txt`, and SLSA build provenance attestations.

```bash
mkdir -p ./packages
gh release download v0.1.0 --repo MeRideBike/pgg-dotnet-api-starter --dir ./packages
(cd ./packages && sha256sum -c SHA256SUMS.txt)
gh attestation verify ./packages/PGG.ApiStarter.Core.0.1.0.nupkg --repo MeRideBike/pgg-dotnet-api-starter
dotnet add package PGG.ApiStarter.Core --source ./packages --version 0.1.0
```

## Project Structure

```text
pgg-dotnet-api-starter/
├── src/
│   ├── PGG.ApiStarter.Core/      # Packable net10.0 IsTrimmable=true primitive library (EF Core only)
│   │   ├── Data/                 # DbExecutionExtensions, DatabaseWarmupService, JsonCollectionConverter, PaginationExtensions
│   │   ├── Email/                # IEmailService, EmailSettings (+validator), ConsoleEmailService, SmtpEmailService
│   │   └── Web/                  # ApiResponse, Policies, CorsPolicyEvaluator, CorrelationScopeMiddleware
│   └── PGG.ApiStarter.Api/       # Reference Web API consuming PGG.Diagnostics.AspNetCore v0.1.0
│       ├── Hosting/              # Modular partial class Bootstrap + HeartbeatRefreshTask
│       ├── Data/                 # StarterDbContext (SQLite UTC-ticks ordering), NoteConfiguration, SqliteWarmupProbe
│       ├── Endpoints/            # /api/notes minimal API CRUD
│       ├── Models/               # Entities, DTOs, StarterJsonContext
│       └── Dockerfile            # Multi-stage non-root container build
├── tests/PGG.ApiStarter.Tests/   # Semantic xUnit + real SQLite + WebApplicationFactory tests
├── scripts/                      # fetch-deps.{ps1,sh} (SHA-256-verified GitHub Release downloader)
├── docs/                         # Architecture, configuration, operations runbook, ADRs
└── .github/                      # SHA-pinned CI, CodeQL, Release (SLSA), rulesets
```

## Verification & Quality Gates

- `TreatWarningsAsErrors`, `EnableNETAnalyzers` (`latest-recommended`), `EnforceCodeStyleInBuild`, `NuGetAuditMode=all`, `NuGetAuditLevel=low`, `NU1900–NU1904` errors, `CS1591` XML docs on `PGG.ApiStarter.Core`, and `<IsTrimmable>true</IsTrimmable>` on `PGG.ApiStarter.Core`.
- Central Package Management (`Directory.Packages.props`) with `CentralPackageTransitivePinningEnabled=true` and `nuget.config` `<packageSourceMapping>` routing `PGG.Diagnostics.AspNetCore` strictly to `./packages`.
- Cross-platform CI (`ubuntu-latest` + `windows-latest`), CodeQL (`actions` + `csharp`), NuGet JSON vulnerability gate, `dotnet format --verify-no-changes`, live `--smoke-test`, and SLSA-attested releases.

## Security & Contributing

- **Security vulnerabilities:** Report privately via [GitHub Private Vulnerability Reporting](https://github.com/MeRideBike/pgg-dotnet-api-starter/security/advisories/new) — see [SECURITY.md](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/SECURITY.md).
- **Contributing:** See [CONTRIBUTING.md](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/CONTRIBUTING.md) (DCO + PolyForm Noncommercial 1.0.0) and [CODE_OF_CONDUCT.md](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/CODE_OF_CONDUCT.md).
- **Changelog:** See [CHANGELOG.md](https://github.com/MeRideBike/pgg-dotnet-api-starter/blob/main/CHANGELOG.md).

## License

Licensed under the **PolyForm Noncommercial License 1.0.0** (`SPDX: PolyForm-Noncommercial-1.0.0`):
https://polyformproject.org/licenses/noncommercial/1.0.0

Commercial use requires prior written approval from the copyright holder (`EthanBianchi@gmail.com`).
