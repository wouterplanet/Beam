# Task queue
All milestones are authorized. A verification blocker does not stop independent implementation work.

States: Ready, In progress, Blocked, Implemented (unverified), Verified.
- **Verified**: the automated tests and the runtime or benchmark evidence for this task have run and passed.
- **Implemented (unverified)**: the code and automated tests are complete, but a required interactive or hardware gate is blocked (see "Blocked verification").

| Task | Scope | Requirements | State | Evidence |
|---|---|---|---|---|
| M1-01 | Scaffold solution, tests, CI and capture spike plan | TEC-01, TEC-03, TEC-04 | Verified | `Beam.slnx`; `.github/workflows/ci.yml`; Release build has 0 warnings |
| M1-02 | Compare capture APIs and document the decision | TEC-02 | Verified | [ADR 0002](docs/adr/0002-capture-api.md); [capture spike](docs/benchmarks/2026-12-capture-api-spike.md) (GDI full desktop: median 38.6 ms) |
| M1-03 | Tray, single instance, global hotkey | CAP-04, CAP-05, CAP-07 | Implemented (unverified) | `SingleInstanceCoordinatorTests`; hotkey probe and conflict tests. The hotkey-press test was skipped (no input desktop). |
| M1-04 | Frozen overlay, region selection, DPI and monitor mapping | CAP-01, CAP-02, CAP-03 | Implemented (unverified) | `CaptureEditorTests`, `GeometryTests`, `OverlayViewportTests`. GDI capture tests were skipped. |
| M1-05 | Clipboard export, cancellation and repeated capture | EXP-01, EXP-02, CAP-06 | Implemented (unverified) | Clipboard integration tests; clipboard benchmark round trip is pixel-identical; Escape-order tests |
| M1-06 | Runtime acceptance tests and benchmark evidence | NFRs | Blocked | [Performance record](docs/benchmarks/2026-12-11-beam-performance.md). Hotkey-to-overlay latency and 60 FPS rendering need an interactive desktop. |
| M2-01 | Inline toolbar, editable shapes, colours and thickness | EDT-01, EDT-03, EDT-04, UX-01 | Implemented (unverified) | `ToolbarViewModelTests`, `AnnotationTests`, `CaptureEditorTests`. Visual comparison with the reference needs an interactive desktop. |
| M2-02 | Blur, pixelation, redaction, undo/redo, zoom and crop | EDT-02, EDT-05, EDT-07 | Verified | `ImagingTests`, `ImageFlattenerTests` (including the redaction-layering regression), crop/undo tests, `OverlayViewportTests` |
| M3-01 | Monitor, window, UI element and freeform capture with fallback | CAP-01, CAP-08 | Implemented (unverified) | Freeform and hover-candidate tests; `UiaElementLocator`. Live detection needs an interactive desktop. |
| M3-02 | Delays, mode toolbar and hotkeys | CAP-03, CAP-04 | Implemented (unverified) | `CommandLineTests` (delay 3/5/10), toolbar mode/delay options |
| M4-01 | PNG export, history JSON, cleanup and re-edit | EXP-01, HIS-01..08 | Verified | `ExportServiceTests`, `HistoryTests`, `StorageTests`, `HistoryViewModelTests` |
| M4-02 | Settings, themes, watermark, notifications, native share, About | UX-02..06, EDT-06, EXP-07 | Implemented (unverified) | Settings/History view-model and window tests; UIA tester run ([tester report](docs/uat/2026-12-11-tester-uia-report.md)), with defects D-01..D-08 fixed and retested PASS. Toast display and the share sheet need an interactive desktop. |
| M5-01 | R2 providers, credential protection, gateway and expiry | EXP-03, EXP-05, EXP-06, SEC-01 | Implemented (unverified) | SigV4 checked against AWS examples; provider tests with mocked HTTP; Credential Manager tests; gateway `node --test` 31/31. Live R2 is blocked (no authorized credentials). |
| M5-02 | Upload preview, links, retry, deletion and integration tests | EXP-04, HIS-04, SEC-04 | Verified (mocked) | `UploadConfirmViewModelTests`, `CloudTests`, `SettingsCloudTests` |
| M6-01 | Packaging, installer, winget, update notifications | DST-01, DST-02, DST-03 | Verified (x64) | Publish scripts; installer silent install/uninstall round trip; `GitHubUpdateCheckerTests`, `UninstallCleanerTests`. The ARM64 build was not run (no ARM64 hardware). |
| M6-02 | Release Drafter, release workflows, documentation | TEC-04, DST-04, DST-05 | Implemented (unverified) | Workflows with pinned SHAs (verified upstream); README, CONTRIBUTING, CHANGELOG. The workflows pass `actionlint` but have not run on GitHub yet, because the PR could not be opened by the agent's read-only `gh` account. Branch protection must be set manually. |
| RELEASE-FOLLOWUP | PR draft, merge publication of x64/ARM64 EXEs/ZIPs, build/test-only CI | TEC-04, DST-01, DST-02 | Implemented (unverified) | [ADR 0012](docs/adr/0012-merge-release-automation.md); `actionlint` 1.7.12 passes with a narrow exception for the supported GitHub `queue` key; `git diff --check` passes. No dedicated release-workflow tests, per owner request. No live GitHub execution/publication performed. |
| UAT-FIX | Fix tester defects D-01..D-08 and UX notes UX-5/UX-7 | UX-02..06, SEC-01, HIS-01..08 | Verified | Commits 5439295 and 417d2ed; new UI tests; UIA retest PASS on the final x64 EXE (see the "Retest after fixes" section of the [tester report](docs/uat/2026-12-11-tester-uia-report.md)) |
| FINAL | Full regression, UAT, benchmarks, traceability and report | All | Implemented (unverified) | [Final report](docs/final-report.md): 600 tests passed, 0 failed, 3 skipped (blocked). Interactive UAT is blocked; see the [UAT checklist](docs/uat/interactive-uat-checklist.md). |

## Blocked verification
| Gate | Reason | Unblock by |
|---|---|---|
| Interactive capture, hotkeys, overlay, toolbar visuals, toasts, share sheet | The agent's RDP session is disconnected, so there is no input desktop. BitBlt fails with error 5 and SendInput is ignored. | Run [docs/uat/interactive-uat-checklist.md](docs/uat/interactive-uat-checklist.md) on a signed-in Windows 11 desktop |
| Hotkey-to-overlay latency (≤100 ms) and 60 FPS rendering | Same as above | Interactive benchmark session |
| ARM64 native run | Only x64 hardware is available | Run the ARM64 ZIP/installer and the tests on Windows 11 ARM64 (`windows-11-arm` CI covers the automated tests) |
| Multi-monitor, mixed DPI, HDR, rotated outputs | Single 96-DPI SDR virtual display | Physical multi-monitor setup |
| Live Cloudflare R2 and gateway | No authorized credentials or account | Follow [docs/cloud/r2-setup.md](docs/cloud/r2-setup.md) with test resources |
| Code signing | No `BEAM_SIGNING_CERT_BASE64` secret | Owner decision and secret |
| Licence (DST-04) | Owner decision required | Choose the licence; update LICENSE and the winget manifest |
| Branch protection and required checks | Repository admin setting | Configure in GitHub settings |
| Pull request and first GitHub Actions run | The agent's `gh` account (Enterprise Managed User) has read-only access to `wouterplanet/Beam`. The branch was pushed, but `gh pr create` returned "Unauthorized". | Owner opens the PR from `feature/beam-v3-implementation` and confirms CI is green |
