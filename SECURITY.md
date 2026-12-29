# Security Policy

## Supported Versions

| Version | Supported |
|---|---|
| `0.1.0` | Yes |

## Reporting a Vulnerability

**Please do not report security vulnerabilities through public GitHub issues.**

Use **GitHub Private Vulnerability Reporting** to submit a confidential report:
<https://github.com/MeRideBike/pgg-dotnet-api-starter/security/advisories/new>

Include, if possible:
- Affected version and commit SHA
- Minimal reproduction steps or unit test
- Expected vs. actual behavior

## Scope

In-scope reports for `pgg-dotnet-api-starter` (`PGG.ApiStarter.Core` & `PGG.ApiStarter.Api`) include:
- Security, authorization, CORS, forwarded-headers, email header-injection, validation, DoS, or data-integrity flaws
- Supply-chain vulnerabilities in `scripts/fetch-deps.{ps1,sh}`, `nuget.config`, or build/release workflows

## Response Targets

- **Initial acknowledgment:** within 5 business days
- **Triage & fix timeline:** prioritized based on severity; patched releases published via GitHub Releases with updated `SHA256SUMS.txt` and SLSA build provenance attestations.