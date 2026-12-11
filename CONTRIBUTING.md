# Contributing to Beam

Thank you for your interest in Beam. The exact licence has not been selected yet (see [README](README.md#licence)). Contributions are accepted at the owner's discretion, and copyright remains with Wouter Planet.

## Ground rules

- Read [REQUIREMENTS.md](REQUIREMENTS.md), [ARCHITECTURE.md](ARCHITECTURE.md), [DESIGN.md](DESIGN.md) and the [ADRs](docs/adr/README.md) before changing behaviour. Do not add features that are not in the requirements.
- Keep the capture path fast and local: no network calls, and no synchronous disk access, between the hotkey and the frozen overlay.
- Never commit secrets, real screenshots or personal data. Tests and benchmarks use synthetic images only.
- Preserve the approved Beam branding and the capture interface in [assets/capture-reference.jpg](assets/capture-reference.jpg).
- AI coding agents must follow [AGENTS.md](AGENTS.md) and the [agent harness](docs/harness/README.md).

## Development setup

You need:

- Windows 11, x64 or ARM64
- the .NET 10 SDK
- Node.js 20 or later, only for the optional [cloud worker](cloud/worker/README.md)

```powershell
dotnet build Beam.slnx
dotnet test Beam.slnx
dotnet run --project src\Beam.UI
```

To keep your real settings and history untouched, set `BEAM_PROFILE_ROOT` to a scratch folder before running Beam.

## Code style

- Use MVVM with constructor-injected services. Domain logic goes in `Beam.Core`, Windows-specific code in `Beam.Infrastructure`, and views and view models in `Beam.UI`.
- Release builds treat warnings as errors. `.editorconfig` and the .NET analyzers apply.
- User-facing text goes in the `.resx` resources in `src/Beam.UI/Resources`.
- Add tests alongside behaviour changes:
  - `tests/Beam.Core.Tests` for domain logic
  - `tests/Beam.Integration.Tests` for Windows adapters
  - `tests/Beam.UI.Tests` for headless Avalonia rendering and view models
- Record material design decisions as a new ADR in `docs/adr`.

## Pull requests

1. Branch from `main` and keep each change focused.
2. Make sure `dotnet build Beam.slnx -c Release` and `dotnet test Beam.slnx -c Release` pass. CI runs both on x64 and ARM64 Windows runners, plus CodeQL and a vulnerable-package scan.
3. Use a conventional branch name or PR title (`feat/…`, `fix/…`, `perf/…`, `docs/…`, `chore/…`, or `feat: …`). Release Drafter applies the matching labels (`feature`, `bug`, `security`, `performance`, `documentation`, `maintenance`) automatically and uses them for release notes. `major`, `minor` and `patch` control the version bump.
4. Describe how you tested the change. If you ran anything on a real desktop, say so, and include before and after numbers for performance-sensitive changes.
5. Merging to `main` triggers the separate Release workflow: it resolves the version from Release Drafter, builds/tests/packages x64 and ARM64, and publishes the verified assets. CI does not package or upload EXEs.

## Reporting security issues

Do not open a public issue for vulnerabilities. Contact the repository owner privately through GitHub.
