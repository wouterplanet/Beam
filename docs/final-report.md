# Beam: final implementation report
_Date: 2026-12-11 · Branch: `feature/beam-v3-implementation` · Version: 0.1.0 (unreleased)_

**Release automation follow-up (2026-12-11):** The owner subsequently authorized draft releases on PR events and automatic publication of x64/ARM64 installer EXEs and portable ZIPs on merge through the separate Release workflow. CI now only builds/tests/scans; dedicated release-workflow tests were removed at the owner's request. This supersedes the draft-only workflow described in the original report below. See [ADR 0012](adr/0012-merge-release-automation.md) and [distribution](distribution.md). No live release was triggered; product acceptance blockers are unchanged.

## Verdict
All six roadmap milestones (M1–M6) are implemented, and every automated gate that can run here passes. **Beam is not release-ready.** Mandatory interactive Windows acceptance is **blocked**, and so are native ARM64 execution, multi-monitor/HDR validation, live Cloudflare R2, code signing and the licence decision. The agent environment has no input desktop, no ARM64 hardware and no credentials. Nothing was published, deployed or merged.

## Implemented functionality
| Milestone | Delivered |
|---|---|
| M1 Capture core | .NET 10 / Avalonia 11.3 modular monolith (Core, Infrastructure, UI) with MVVM and DI. GDI BitBlt virtual-desktop freeze ([ADR 0002](adr/0002-capture-api.md), measured spike). Tray icon. Named-pipe single instance with argument forwarding. Win32 global hotkeys with conflict detection and Print Screen guidance. Frozen overlay with region selection, DPI/monitor mapping and resize handles. Clipboard export (PNG, CF_DIBV5, CF_DIB). Escape order. Discard confirmation. |
| M2 Inline editor | Approved toolbar order with tooltips showing shortcuts. Arrow, rectangle, line, blur, pixelate and opaque redaction. Six-colour palette and three thicknesses. Move, resize and delete annotations. Bounded undo/redo. Shift constraint. Zoom/pan. Crop. Remembered tool, colour and thickness. Watermark. Flattened export where redaction always wins. |
| M3 Capture modes | Region, monitor, window, UI element (UI Automation with manual fallback) and freeform polygon. Delays of 3, 5 and 10 s. Floating mode toolbar. CLI `--capture <mode> --delay N`. Per-mode hotkeys. Desktop shortcut. |
| M4 Export, history, settings | Automatic PNG save with timestamp names and collision suffixes. JSON history index with atomic writes and recovery. 30-day / max-count retention with a notification. One entry per distinct export (content-hash deduplication). History window with thumbnails, copy, re-edit, open location, delete, upload, copy URL and remote delete. Settings with six sections, validated auto-apply, reset, hotkey conflicts and theme. Native share sheet. Toasts. About window. Opt-in crash reports with a sanitized preview. Update checks. |
| M5 Cloud | Direct Cloudflare R2 provider (SigV4, private bucket, 128-bit random keys, presigned links). Optional Worker gateway with server-side rate limiting and 30-day expiry. Credentials in Windows Credential Manager. Upload confirmation with flattened preview. HTTPS only. Metadata-free re-encode. Manual retry. Remote delete. |
| M6 Distribution | Self-contained single-file EXE and portable ZIP for x64 and ARM64. Per-user Inno Setup installer with safe uninstall cleanup. Winget templates. GitHub update notifications (no auto-install). CI (x64 and ARM64), CodeQL, dependency review, Release Drafter, draft-only release workflow. README, CONTRIBUTING, CHANGELOG, R2 setup and distribution docs. |

Architecture decisions: [ADR 0001–0011](adr/README.md).

## Test and regression results (executed)
| Suite | Command | Result |
|---|---|---|
| Release build | `dotnet build Beam.slnx -c Release --no-incremental` | 0 warnings, 0 errors |
| Core unit tests | `dotnet test Beam.slnx -c Release` | 318 / 318 passed |
| Integration tests | same | 131 passed, **3 skipped**: 2 GDI capture tests and 1 hotkey-press test, which need an input desktop |
| Headless UI tests | same | 151 / 151 passed |
| Gateway worker | `node --test` in `cloud/worker` | 31 / 31 passed |
| Vulnerable packages | `tools/Test-VulnerablePackages.ps1` | none found |
| Workflow action pins | `gh api` lookup of every pinned SHA | all 10 resolve to the tagged commits |
| Installer round trip | silent install/uninstall of the final x64 setup with an isolated profile | install exit 0. The installed app started (`portable: False`) and logged its exit. Uninstall exit 0 removed the app, settings, history, uninstall key and Start-menu link, and preserved an explicit export. |
| UIA acceptance (tester persona) | see [tester report](uat/2026-12-11-tester-uia-report.md) | Independent tester run on the pre-fix build: verdict **REJECT**. Lifecycle, single instance, About, all six Settings sections, hotkey conflicts, Credential Manager, privacy defaults, History and robustness passed; 8 minor defects (D-01–D-08) and 2 UX notes; capture, overlay and hotkey-press scenarios **BLOCKED**. All 8 defects and both UX notes were fixed and **retested PASS** on the final x64 EXE (UIA, implementing agent). Interactive human UAT is still pending. |

Totals: **600 .NET tests passed, 0 failed, 3 skipped (blocked)**, plus 31 gateway tests.

## Performance (measured; full method in [benchmark record](benchmarks/2026-12-11-beam-performance.md))
Environment: Hyper-V VM, Xeon 8370C (8 logical CPUs), WARP (no GPU), Windows 11 build 26200, .NET 10.0.10, RDP disconnected.

| Target | Measurement | Verdict |
|---|---|---|
| 1080p clipboard export ≤150 ms | median 66.0 ms, p95 85.1 ms (n=30) | **Met** |
| Cold startup ≤1 s | launch to "Beam started": median 286 ms (279–453, n=6), with a warm OS file cache | Met for a warm start; a true cold boot was not measured |
| Idle CPU <1% | 0.035% of the machine over 60.7 s | **Met** |
| Idle working set ≤50 MB | private working set 15.6 MB average; **total working set 85.4 MB** (shared image pages) | **Failed** for total working set, met for private. The budget definition needs an owner decision. |
| Hotkey to frozen overlay ≤100 ms | not measurable; the spike measured GDI full-desktop capture alone at median 38.6 ms while connected | **Blocked** |
| Annotation rendering 60 FPS | not measurable without an interactive desktop | **Blocked** |

4K copy takes 256 ms median. That is not a stated target, but it is recorded as a limitation.

The figures above came from an earlier build of this branch. On the final build (417d2ed) they were re-checked with the same method:
- 1080p copy: median 66.1 ms, p95 89.8 ms
- 4K copy: median 256 ms
- startup: median 287.5 ms
- idle CPU: 0.035%
- working set: 15.6 MB private, 86.8 MB total

These match the original figures, so the verdicts above are unchanged.

## Requirements audit
Statuses:
- **Verified**: automated tests and/or executed runtime evidence.
- **Implemented (unverified)**: the code is complete and its logic is tested, but a mandatory interactive or hardware check is blocked.
- **Blocked**: requires an owner decision or an external resource.
- **Failed**: measured, and the target was missed.

### Product
| ID | Status | Evidence / gap |
|---|---|---|
| GEN-01 | Verified | Scope and README; no commercial features |
| GEN-02 | Implemented (unverified) | x64 portable (StorageTests portable/fallback) and installed (installer round trip) verified. Offline-safe: cloud and updates are opt-in network features. ARM64 built (PE 0xAA64) but **never run**. |
| GEN-03 | Implemented (unverified) | Inline editing in the overlay; no separate editor exists. Interactive flow blocked. |

### Capture
| ID | Status | Evidence / gap |
|---|---|---|
| CAP-01 | Implemented (unverified) | CaptureEditorTests (region, freeform, hover candidate), `UiaElementLocator`, monitor/window modes. Live capture blocked. |
| CAP-02 | Implemented (unverified) | GDI full virtual desktop freeze; spike evidence. The 2 integration tests were skipped (no input desktop); multi-monitor blocked. |
| CAP-03 | Implemented (unverified) | Selection move/resize/clamp tests; delay values 3/5/10 in CommandLineTests and toolbar options |
| CAP-04 | Implemented (unverified) | Hotkey parse, probe and conflict tests; Print Screen guidance; desktop shortcut test (UninstallCleanerTests); floating mode toolbar. The hotkey-press test was skipped. |
| CAP-05 | Implemented (unverified) | Startup Run key test (quoted `--background`); tray icon implemented; tray visibility not observed interactively |
| CAP-06 | Implemented (unverified) | `Escape_CancelsInteractionThenToolThenCapture`; discard confirmation in `CaptureCoordinator` (not interactively exercised) |
| CAP-07 | Verified | SingleInstanceCoordinatorTests (5); runtime forwarding of `--settings` / `--history` / `--about` to the running instance (tester) |
| CAP-08 | Implemented (unverified) | UIA failure falls back to manual selection (code path); protected content is not bypassed. Live UIA hover blocked. |

### Annotation
| ID | Status | Evidence / gap |
|---|---|---|
| EDT-01 | Implemented (unverified) | `Tools_follow_the_approved_order_with_shortcuts`; adaptive placement tests (GeometryTests PlaceVertical/PlaceHorizontal). Visual comparison with `assets/capture-reference.jpg` blocked. |
| EDT-02 | Verified | AnnotationTests, ImagingTests (blur, pixelate, redaction), ImageFlattenerTests |
| EDT-03 | Verified | `Palette_thickness_mode_and_delay_options_are_complete` |
| EDT-04 | Verified (logic) | Move/resize/delete/undo/redo CaptureEditorTests; Ctrl+Z/Ctrl+Y keyboard not exercised interactively |
| EDT-05 | Verified (logic) | Preferences, Shift constraint, OverlayViewportTests zoom, crop tests |
| EDT-06 | Verified | Watermark settings validation and `Watermark_is_drawn_into_the_export`; manual, off by default |
| EDT-07 | Verified | ImageFlattenerTests, including the regression in which redaction was drawn under later blur |

### Export and sharing
| ID | Status | Evidence / gap |
|---|---|---|
| EXP-01 | Implemented (unverified) | Clipboard PNG/DIBV5/DIB integration test and a pixel-identical benchmark round trip; PNG save tests; upload copies the URL. The native share sheet was not exercised interactively. |
| EXP-02 | Implemented (unverified) | Save without a dialog (ExportServiceTests); overlay stays open after copy/save (not exercised interactively) |
| EXP-03 | Implemented (unverified) | SigV4 matches the AWS reference vectors; mocked R2 provider tests. **Live R2 blocked** (no credentials). |
| EXP-04 | Verified (mocked) | UploadConfirmViewModelTests (preview, no auto-upload, retry); HTTPS-only validation; metadata-free encoding |
| EXP-05 | Implemented (unverified) | 128-bit random keys; remote delete. Limitation: direct-R2 presigned links last at most 7 days. Exact 30-day links need the gateway or a public bucket with a lifecycle rule ([r2-setup](cloud/r2-setup.md)). |
| EXP-06 | Implemented (unverified) | Client throttle tests; gateway server-side rate limit (worker tests). Direct R2 has client-side limiting only (documented). Gateway not deployed. |
| EXP-07 | Implemented (unverified) | Toasts for copy, save, upload and cleanup are wired up; display not observed |

### History
| ID | Status | Evidence / gap |
|---|---|---|
| HIS-01 | Verified | `Copy_CompletesOnlyAfterClipboardIsSetThenRecordsHistory` (clipboard-only captures are retained) |
| HIS-02 | Verified | Retention tests (age, count, ties); cleanup removes only history-owned files |
| HIS-03 | Verified | HistoryWindowTests; tester UIA run |
| HIS-04 | Verified (mocked cloud) | HistoryViewModelTests: copy, open location, delete, upload, copy URL, remote delete |
| HIS-05 | Implemented (unverified) | Re-edit request test; reopening in the overlay was not exercised interactively |
| HIS-06 | Verified | Timestamp format and collision-suffix tests |
| HIS-07 | Verified | Atomic write, cancelled write, corrupt-index rebuild and unsafe-name tests |
| HIS-08 | Verified | Content-hash deduplication tests within a session |

### UX and settings
| ID | Status | Evidence / gap |
|---|---|---|
| UX-01 | Implemented (unverified) | Fixed tool order and adaptive placement tests; pixel comparison with the reference blocked |
| UX-02 | Implemented (unverified) | Theme applier; tooltips show shortcuts; overlay and history context menus; dimension label. Light/dark rendering not reviewed interactively. |
| UX-03 | Verified | SettingsViewModelTests, SettingsHotkeysTests, SettingsCloudTests (conflicts, reset, connection test); tester UIA run |
| UX-04 | Verified | All user-facing strings are in `.resx` resources (English) |
| UX-05 | Verified | About window with logo, version and "A tool by Wouter Planet" (tester UIA run) |
| UX-06 | Verified | Defaults recorded in [ADR 0005](adr/0005-storage-settings-history.md) |

### Security and privacy
| ID | Status | Evidence / gap |
|---|---|---|
| SEC-01 | Verified | WindowsCredentialStoreTests; no secrets in settings, logs or the repository |
| SEC-02 | Verified | CrashReportSanitizerTests, CrashReportStoreTests; opt-in, off by default; no live submission without an endpoint |
| SEC-03 | Verified | Only flattened PNGs are persisted (export and flattener tests) |
| SEC-04 | Verified | `Constructing_does_not_upload`; the local workflow has no network dependency |

### Engineering and distribution
| ID | Status | Evidence / gap |
|---|---|---|
| TEC-01 | Verified | Project boundaries; DI composition validated on build (`ValidateOnBuild`) |
| TEC-02 | Verified | Measured spike and ADR 0002 |
| TEC-03 | Verified | Unit, integration and headless UI suites; structured file logging (`FileLoggerProvider` via Microsoft.Extensions.Logging); .NET analyzers (`AnalysisLevel` latest, warnings as errors in Release); CodeQL workflow |
| TEC-04 | Implemented (unverified) | Workflows authored and pins verified; `actionlint` 1.7.12 passes for all four. **No GitHub Actions run yet**: CI triggers on `pull_request` and pushes to `main`, and opening the PR was blocked (see remaining step 8). **Branch protection blocked** (admin setting). |
| DST-01 | Implemented (unverified) | EXE, ZIP and installer built; installer round trip verified (x64); winget not submitted (needs a published release) |
| DST-02 | Verified | GitHubUpdateCheckerTests, SemVersionTests (notification only) |
| DST-03 | Verified | UninstallCleanerTests and the real installer round trip (exports preserved, remote objects untouched) |
| DST-04 | **Blocked** | Licence and signing need owner decisions; the project is not described as open source |
| DST-05 | Verified | README (features, installation, shortcuts, R2, architecture), CONTRIBUTING, CHANGELOG, roadmap, AGENTS.md |

Failed: idle **total** working set (85 MB against ≤50 MB). No functional requirement failed an executed test.

## Build artifacts (local, not published)
Built from commit 417d2ed with `tools/Publish-Beam.ps1` and `tools/Build-Installer.ps1` (Inno Setup 6) into `artifacts/release-0.1.0/` (git-ignored). The draft-only release workflow rebuilds these in CI; nothing was uploaded.

| Artifact | Size | SHA256 | Verification |
|---|---|---|---|
| `Beam-0.1.0-win-x64-portable.zip` (single-file `Beam.exe` 193.7 MB, README, notices, licences) | 74.5 MB | `330CECB3AEC09004687BCB7240FFEB9C4B358477FBD5C11F20EA86CDF30A882D` | PE machine 0x8664; UIA retest and benchmarks run on it |
| `Beam-0.1.0-x64-setup.exe` | 50.5 MB | `46871F2D04BA22B3B40E4774BBD2D621F7ABE321CBE809AFAC3C950E6E7724AB` | Silent install, launch and uninstall round trip passed |
| `Beam-0.1.0-win-arm64-portable.zip` (single-file `Beam.exe` 219.9 MB) | 70.1 MB | `F7730B29F382B158C9C8696E8AA0BBE5391E60E4722CBDCA717C8C1C03200E8A` | PE machine 0xAA64; **never executed** (no ARM64 hardware) |
| `Beam-0.1.0-arm64-setup.exe` | 44.9 MB | `D0986C4748214AA6518C14A7C2C2CBF1A95389D67CFB62272E261C26C3D3D2A9` | Compiled only; **not installed** (no ARM64 hardware) |

All artifacts are unsigned (no signing certificate). Winget manifests are templates in `packaging/winget` until a release URL and hash exist.

## Known defects and limitations
- The total working set (85 MB) exceeds the 50 MB budget; the private working set is 15.6 MB.
- The EXE is large (about 193 MB x64, 219 MB ARM64) because it is self-contained. Trimming is not viable because UI Automation uses COM interop. Native libraries extract to `%TEMP%\.net\Beam`.
- 4K clipboard export median is 256 ms.
- Direct-R2 links last at most 7 days, and rate limiting there is client-side only. The gateway enforces 30-day expiry and server-side limits.
- Re-uploading an entry whose link has expired leaves the previous remote object in the bucket.
- Desktop-shortcut creation and pending crash-report review do small file I/O on the UI thread (off the capture path).
- History thumbnails decode off the UI thread; very large histories (500 entries) have not been profiled interactively.
- Secret fields are masked and hide their value from UI Automation, but cannot report `IsPassword` (Avalonia 11.3 limitation).
- Invoking a number box's Decrease button through UI Automation at the minimum value throws inside Avalonia's automation peer; mouse and keyboard use are unaffected.
- A history entry whose file was deleted outside Beam is hidden on Refresh but stays in `index.json` until the next start.
- The Windows Credential Manager target is shared across `BEAM_PROFILE_ROOT` profiles, and removing a key asks for no confirmation. A plain second launch opens Settings.

## Exact remaining validation steps
1. On a signed-in Windows 11 x64 desktop, run all 40 scenarios in [interactive-uat-checklist.md](uat/interactive-uat-checklist.md) and record PASS, FAIL or BLOCKED for each.
2. Rerun `dotnet test Beam.slnx -c Release` there; the 3 skipped desktop tests must pass.
3. Benchmark hotkey-to-overlay latency and rendering FPS using the method in the [benchmark record](benchmarks/2026-12-11-beam-performance.md).
4. Repeat steps 1–2 on Windows 11 ARM64 hardware with the ARM64 ZIP and installer.
5. Validate multi-monitor setups with mixed DPI, negative coordinates and HDR.
6. Follow [r2-setup.md](cloud/r2-setup.md) with authorized test buckets to validate upload, expiry, delete and the gateway rate limit.
7. Decide the licence (DST-04), signing certificate and working-set budget. Enable branch protection with the CI checks required.
8. Open the pull request from `feature/beam-v3-implementation` into `main` at <https://github.com/wouterplanet/Beam/pull/new/feature/beam-v3-implementation>. The branch is pushed. The agent's `gh` account is an Enterprise Managed User with read-only access to this public repository, so `gh pr create` failed with "Unauthorized". Opening the PR starts CI for the first time; confirm the x64 + ARM64 jobs, CodeQL and dependency review are green. Then the release workflow can produce a draft release; publishing remains a separate, authorized step.
