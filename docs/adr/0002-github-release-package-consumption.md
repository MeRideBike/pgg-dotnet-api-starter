# ADR 0002: Zero-Auth GitHub Release Dependency Consumption

- **Status:** Accepted
- **Date:** 2026-12-29

## Context
`pgg-dotnet-api-starter` directly consumes `PGG.Diagnostics.AspNetCore v0.1.0`, which is distributed via GitHub Releases rather than `nuget.org`. GitHub Packages requires authentication even for public feeds, and committing binary `.nupkg` files bloats git history.

## Decision
- Commit lightweight cross-platform fetchers (`scripts/fetch-deps.sh` and `scripts/fetch-deps.ps1`) pinned to the exact release URL and SHA-256 digest (`b01eda2eb46a7c41ced99cda5fd7f916b454d145c7418a8d6597caf09f8feda9`).
- Ignore `packages/*.nupkg` and `packages/*.snupkg` in `.gitignore`.
- Configure `nuget.config` with `<clear />` and `<packageSourceMapping>` routing `PGG.Diagnostics.AspNetCore` strictly to `./packages` and `*` to `nuget.org` (preventing dependency confusion).
- Invoke `bash scripts/fetch-deps.sh` before `dotnet restore` in `ci.yml`, `codeql.yml`, `release.yml`, and `Dockerfile`.

## Consequences
- Zero GitHub tokens required to clone, build, test, or run CI forks.
- Binary integrity is verified locally and in CI before restore; upgrading `PGG.Diagnostics.AspNetCore` requires updating `Directory.Packages.props` and both fetch scripts together.