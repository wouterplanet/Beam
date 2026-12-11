# Development roadmap (V3 full delivery sequence)

## M1 — Core capture MVP (implement first)
Avalonia shell, tray, single instance, Print Screen and basic configurable shortcut, frozen desktop, rectangular selection, move/resize, multi-monitor/DPI, copy to clipboard, cancel and minimal approved visual styling. Keep overlay open after copy. No cloud, history, advanced annotations or installer work blocking this milestone. Acceptance: select exact pixels across mixed-DPI displays, paste into Paint/Teams-compatible target, cancel without export, repeated captures without leaks, detect shortcut conflicts, benchmark latency. Build x64/ARM64 and establish tests/CI.

## M2 — Inline annotation
Implement approved toolbar, arrows/lines/rectangles, blur/pixelation/opaque redaction, palette, thickness, object manipulation, undo/redo, Shift constraints, zoom and crop. Acceptance: exported PNG/clipboard pixels match preview, no overlay chrome, opaque redaction irreversible in exported image, preferences remembered.

## M3 — Advanced capture
Current monitor, application window, UI element detection, freeform, delayed capture, floating mode toolbar and configurable hotkeys. Acceptance: unsupported elements fall back; mixed DPI, negative coordinates, portrait, HDR, disconnect and protected content handled; delays cancelable.

## M4 — Local productivity
PNG saving, history JSON/index, history window and re-edit, cleanup, watermark, themes/settings, native sharing and notifications, About, localization resources. Acceptance: clipboard-only exports retained, age/count limits tested, explicit exports preserved, history reopens flattened image, disk errors recoverable, offline operation. Apply BUILD-ALL.md defaults.

## M5 — Cloud
Apply BUILD-ALL.md cloud decision and document ADR. R2 setup, credential protection, upload preview/confirmation, link copy, expiry, remote deletion, failure/manual retry, metadata stripping and no public listing. Acceptance: no unconfirmed uploads, no secret leakage, expired/deleted links unavailable according to agreed policy, offline local features unaffected.

## M6 — Distribution and maintenance
Self-contained x64/ARM64 EXE, ZIP, installer, Winget; update notification, uninstall behavior, SemVer, documentation, release automation. Implement packaging; defer license and signing decisions to public release. Release Drafter maintains a draft on PR events; the separate Release workflow builds/tests/packages and publishes on merge to `main`, as authorized in [ADR 0012](docs/adr/0012-merge-release-automation.md). CI only builds/tests/scans and does not package EXEs. Verify installer cleanup and preserve explicit user exports. Winget publication subject to manifest validation and acceptance. Dedicated website later.

## Cross-cutting gates
Benchmark warm/cold startup, idle CPU/memory, rendering and clipboard; targets in REQUIREMENTS.md. Tests: mixed resolutions/DPI, HDR, portrait, negative coordinates, fullscreen, protected content, clipboard lock, monitor disconnect, disk full, offline, conflicting hotkeys, second instance. Report untested hardware and failures. No milestone considered done solely because code compiles.
