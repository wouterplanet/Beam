# Project status
_Last updated: 2026-12-11._

**Summary.** All M1–M6 implementation is complete on branch `feature/beam-v3-implementation`, and automated verification passes. Interactive Windows acceptance, ARM64 hardware, multi-monitor/HDR, live Cloudflare R2 and code signing are **blocked**: the agent environment has no input desktop, no ARM64 hardware and no credentials. **The product is not release-ready** until those gates pass. See the [final report](docs/final-report.md).

**Release automation follow-up (2026-12-11).** Changes are now in the local `main` worktree: PR draft updates, merge-triggered publication of versioned x64/ARM64 installer EXEs and portable ZIPs, and no executable packaging/upload in CI. Dedicated release-workflow tests were removed at the owner's request; application tests remain. Static workflow lint passes with the documented actionlint 1.7.12 exception for GitHub's supported `queue` key. No live release or GitHub workflow was triggered; end-to-end verification remains unverified. See [ADR 0012](docs/adr/0012-merge-release-automation.md).

| Area | State |
|---|---|
| Active milestone | FINAL: regression and audit done; interactive UAT blocked |
| Build | `dotnet build Beam.slnx -c Release`: 0 warnings, 0 errors (x64). ARM64 cross-publish succeeds. |
| Tests | Core 318, Integration 131 + 3 skipped (need an input desktop), UI 151. 600 passed, 0 failed. Gateway worker: 31/31. |
| UAT | Tester persona UIA run: verdict REJECT, with 8 minor defects (D-01..D-08) and 2 UX notes. All of them were fixed in 5439295 and 417d2ed, and **retested PASS** on the final x64 EXE ([report](docs/uat/2026-12-11-tester-uia-report.md)). Capture, overlay and hotkey-press scenarios are blocked. |
| Vulnerability scan | `tools/Test-VulnerablePackages.ps1`: no vulnerable packages |
| Performance | 1080p copy p50 66 ms (target ≤150, met). Startup p50 ≈287 ms. Idle CPU 0.035% of the machine; private working set 15.6 MB; total working set 85–87 MB (above the 50 MB budget; see the benchmark record). Re-checked on 417d2ed. Hotkey latency and 60 FPS: blocked. |
| Packaging | x64/ARM64 self-contained EXE and portable ZIP; per-user Inno Setup installer (x64 install/uninstall round trip passed on the final build); winget templates |
| CI / releases | CI: x64 + ARM64 build/test, vulnerability scan, gateway tests and dependency review; no EXE artifacts. Separate PR drafting and merge-triggered Release workflow; publication requires successful packaging/checksums for both architectures. CodeQL unchanged. |
| Open owner decisions | Licence (DST-04), signing certificate, branch protection, cloud test resources, working-set budget definition |

Next:
- Open the PR at <https://github.com/wouterplanet/Beam/pull/new/feature/beam-v3-implementation>. The branch is pushed, but the agent's `gh` account (an Enterprise Managed User) is read-only on this repository, so it could not open the PR.
- Confirm the first CI run on x64 and ARM64.
- Run [docs/uat/interactive-uat-checklist.md](docs/uat/interactive-uat-checklist.md) on a physical desktop.

Tasks and traceability: [TASKS.md](TASKS.md). Handoff: [HANDOFF.md](HANDOFF.md).
