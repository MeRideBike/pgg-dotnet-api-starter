# Contributing to pgg-dotnet-api-starter

Thank you for your interest in contributing!

## Guiding Principles

- Keep the dependency surface minimal and intentional (pin versions centrally in `Directory.Packages.props`).
- Validate untrusted input at boundaries without silent data loss or unbounded allocations.
- **Strict cleanliness:** `TreatWarningsAsErrors`, `EnableNETAnalyzers` (`latest-recommended`), `EnforceCodeStyleInBuild`, `NuGetAudit` (`NU1900`–`NU1904`), and `CS1591` XML documentation checks on `PGG.ApiStarter.Core` are enforced on every build.

## Workflow

1. Fork the repository and create a branch from `main`.
2. Keep pull requests small and focused on one logical change.
3. Add or update unit/integration tests in `tests/PGG.ApiStarter.Tests/` covering boundary and failure modes.
4. Run the full verification sequence locally (requires .NET 10 SDK):
   ```bash
   ./scripts/fetch-deps.sh   # or .\scripts\fetch-deps.ps1 on Windows
   dotnet restore PGG.ApiStarter.sln
   dotnet format PGG.ApiStarter.sln --verify-no-changes --no-restore
   dotnet build PGG.ApiStarter.sln --no-restore --configuration Release
   dotnet test PGG.ApiStarter.sln --no-build --configuration Release
   dotnet run --project src/PGG.ApiStarter.Api/PGG.ApiStarter.Api.csproj --no-build --configuration Release -- --smoke-test
   dotnet pack src/PGG.ApiStarter.Core/PGG.ApiStarter.Core.csproj --no-build --configuration Release --output ./artifacts
   ```
5. Use [Conventional Commits](https://www.conventionalcommits.org/) and update `CHANGELOG.md` under `[Unreleased]` for user-visible changes.

## Licensing & DCO

This project is licensed under the **PolyForm Noncommercial License 1.0.0** (see `LICENSE` and `NOTICE`).

By opening a pull request, you certify under the [Developer Certificate of Origin (DCO)](https://developercertificate.org/) that you have the right to submit the contribution and agree that it is contributed under the **PolyForm Noncommercial License 1.0.0** (`SPDX: PolyForm-Noncommercial-1.0.0`). Any separate commercial relicensing requires an explicit signed written agreement with the contributor — no implicit commercial grant is assumed from opening a pull request.

For questions or commercial licensing inquiries, contact `EthanBianchi@gmail.com`.