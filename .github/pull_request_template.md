## Summary

<!-- Briefly describe what changed and why. -->

## Related Issue

<!-- e.g. Fixes #12 -->

## Checklist

- [ ] Keeps dependencies minimal and centrally pinned in `Directory.Packages.props`
- [ ] All public types and members in `PGG.ApiStarter.Core` have accurate XML doc comments (`CS1591` is an error)
- [ ] `./scripts/fetch-deps.sh` (or `.ps1`), `dotnet format PGG.ApiStarter.sln --verify-no-changes`, and `dotnet build PGG.ApiStarter.sln --configuration Release` pass with 0 warnings/errors
- [ ] `dotnet test PGG.ApiStarter.sln --no-build --configuration Release` passes on `net10.0`
- [ ] `dotnet run --project src/PGG.ApiStarter.Api/PGG.ApiStarter.Api.csproj --no-build --configuration Release -- --smoke-test` passes
- [ ] `docs/` (`architecture.md`, `configuration.md`, `operations.md`, `adr/`) updated if public API, behavior, or architecture changed
- [ ] `CHANGELOG.md` updated under `[Unreleased]` for user-visible changes
- [ ] **DCO / License:** I certify the origin of this contribution under the Developer Certificate of Origin and agree it is licensed under the repository's **PolyForm Noncommercial License 1.0.0** (commercial relicensing requires a separate signed agreement).