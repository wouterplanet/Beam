# ADR 0010: Distribution, versioning and update notifications

- Status: Accepted
- Date: 2026-12-11
- Scope: Build artifacts, installer, Winget, CI/CD, SemVer, release notes, update checks, signing and license

Release automation/version-source decisions below are superseded by [ADR 0012](0012-merge-release-automation.md): PR drafting, build/test-only CI, and merge-triggered publication are now authorized.

## Context

DST-01..DST-05 and BUILD-ALL.md "Release boundaries": self-contained x64 and ARM64 EXE, ZIP, installer, Winget
manifests, update notifications, SemVer, GitHub Actions and Release Drafter — but no public publication, store
submission, signing purchase or legal license selection by the engineering team.

## Decision

- **Versioning:** SemVer `<Version>` in `Directory.Build.props`; release builds override it with
  `-p:Version=x.y.z` from the git tag. The informational version (without build metadata) is shown in About and
  used for update comparison.
- **Artifacts:** `tools/Publish-Beam.ps1` publishes self-contained, ReadyToRun builds for `win-x64` and
  `win-arm64` and zips them (portable). `installer/Beam.iss` (Inno Setup) builds a per-user installer that writes
  `installed.marker`, offers desktop shortcut/startup options and runs `Beam.exe --uninstall-cleanup` on uninstall.
  `tools/New-WingetManifest.ps1` generates Winget manifests from release asset URLs and hashes.
- **CI:** GitHub Actions build, test and analyze on x64 and ARM64 runners; CodeQL; Dependabot; Release Drafter
  drafts notes from PR labels; the release workflow builds artifacts and attaches them to a **draft** release only.
- **Updates:** `GitHubUpdateChecker` reads published (non-draft) releases over HTTPS, compares SemVer and only
  notifies (toast + About); it never downloads or runs installers. Background checks start 30 s after launch and
  repeat on `UpdatePolicy.CheckInterval` when enabled in Settings.
- **Signing and license:** binaries are unsigned test artifacts; code signing and the legal license are owner
  decisions (source-available, "Copyright © Wouter Planet"). Unsigned builds trigger SmartScreen warnings — this is
  documented in docs/distribution.md.

## Consequences

- Nothing is published automatically; maintainers promote the draft release and submit the Winget PR manually.
- Winget listing, branch protection and signing are not claimed as active without evidence.
