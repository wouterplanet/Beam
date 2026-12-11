# Beam — Software requirements

Status: discovery complete; implementation not started. All requirements below are confirmed unless marked proposed or open. All milestones are authorized for implementation; BUILD-ALL.md resolves routine defaults and governs external blockers.

## Product
- GEN-01: Personal, speed-first Windows 11 screenshot utility; public source repository, not a commercial product requirement.
- GEN-02: Support x64 and ARM64, portable and installed operation, fully offline except network-dependent features (cloud, update checks, opt-in crash reporting).
- GEN-03: Minimize clicks and latency; no separate image editor.

## Capture and activation
- CAP-01: Rectangular region selection, current entire monitor, specific application window, automatically detected UI element and freeform selection.
- CAP-02: Freeze desktop immediately on capture activation (after delay if selected); seamless selections across monitors.
- CAP-03: Move and resize selection before export; delayed capture of 3, 5 or 10 seconds.
- CAP-04: Replace Print Screen where Windows permits; configurable global shortcuts and desktop shortcut; floating capture mode toolbar.
- CAP-05: Configurable Windows startup; always-present tray icon (subject to Windows tray visibility settings).
- CAP-06: If capture already active, ask before discarding it. Escape first deselects annotation tool, then cancels capture; if no tool is active, cancel.
- CAP-07: Second executable launch activates existing instance rather than starting another.
- CAP-08: UI element detection must gracefully fall back to manual selection when inaccessible. Do not bypass protected content.

## Inline annotation
- EDT-01: Inline toolbar around selection, following approved reference; no standalone editor.
- EDT-02: Straight arrows, rectangle outlines, straight lines, blur, pixelation, opaque solid rectangle redaction.
- EDT-03: Quick palette: red, blue, green, yellow, black, white; thin/medium/thick presets.
- EDT-04: Move, resize and delete individual annotations; undo and redo (toolbar and proposed Ctrl+Z/Ctrl+Y).
- EDT-05: Remember last tool, color and thickness; Shift constrains shapes/lines; zoom while editing; crop after capture.
- EDT-06: Custom text watermark with color, font size, opacity and position (corners or center). Activation behavior open; proposed manual, off by default.
- EDT-07: Export flattened pixels only, without toolbars, selection handles or original hidden pixels. Blur/pixelation are not secure redaction; opaque replacement is.

## Export and sharing
- EXP-01: Copy image to clipboard, save PNG to configured folder, Windows native share menu, upload and copy URL. PNG is the file format; provide compatible Windows clipboard bitmap representations as needed.
- EXP-02: Copy/save keep overlay open for further editing. Save automatically without Save As dialog.
- EXP-03: Cloudflare R2, direct integration using user-supplied scoped credentials; available once configured.
- EXP-04: Explicit upload confirmation with preview of final flattened image. HTTPS only; strip metadata; manual retry after failure.
- EXP-05: Anyone with an unguessable link may view; no public listing; 30-day expiration and manual remote deletion from history.
- EXP-06: Rate-limit upload API (open architectural conflict with direct R2; see ARCHITECTURE.md).
- EXP-07: Native notifications for clipboard copy, save, upload success/failure and history cleanup.

## History
- HIS-01: Retain all completed screenshots including clipboard-only captures; normal local files accessible to Windows account; no private capture mode.
- HIS-02: Retain 30 days and enforce configurable maximum count; oldest entries removed first (proposed). Explicitly saved files outside internal history should not be removed by cleanup (proposed).
- HIS-03: Toolbar button opens separate compact history window.
- HIS-04: Copy image, open file location, delete local screenshot, upload existing screenshot, copy existing cloud URL, delete remote screenshot.
- HIS-05: Reopen flattened screenshot for new annotations; no persistence of editable layers.
- HIS-06: Timestamp filename Screenshot_2026-12-10_094215.png; proposed collision suffix when necessary.
- HIS-07: JSON index; proposed atomic writes and recovery from missing/corrupt index.
- HIS-08: Open decision: define completed capture when multiple exports occur in one session. Proposed history entry per distinct exported image, deduplicate identical exports; canceled unexported selections not retained.

## UX and settings
- UX-01: Approved capture reference in assets/capture-reference.jpg; fixed toolbar layout; adaptive placement proposed to avoid inaccessible controls.
- UX-02: Light, dark and system theme; tooltips with shortcuts; right-click context menu; selection dimensions and resize handles.
- UX-03: Settings for startup, hotkeys, save folder, history count, cloud credentials, theme and watermark; reset defaults, detect conflicting hotkeys, test cloud connection.
- UX-04: Translation-ready architecture, English initially.
- UX-05: About menu with approved Beam logo, version and copyright / A tool by Wouter Planet.
- UX-06: Open settings decisions: storage format, import/export, portable data location, auto-apply versus Save/Cancel, default capture mode, watermark activation. Proposed defaults in ARCHITECTURE.md.

## Security and privacy
- SEC-01: Personal API key configured once; reconcile with R2 access key ID and secret (open); Windows credential protection; never embed secrets in binaries or repository.
- SEC-02: Optional anonymous crash reporting; proposed opt-in default off, sanitized reports without screenshots, clipboard contents or secrets. No provider selected.
- SEC-03: Only flattened image persists in history/export; original and annotation layers temporary in memory during editing (proposed). Existing earlier exports are not retroactively redacted.
- SEC-04: No automatic cloud upload; local workflow must not depend on network. Rate limits and private bucket/public delivery design must be resolved before cloud release.

## Engineering and distribution
- TEC-01: C# / Avalonia, modular monolith, separate UI/Core/Infrastructure projects, SOLID, MVVM, DI, clean extensible code.
- TEC-02: Agent selects capture APIs based on measured performance and fallback compatibility.
- TEC-03: Unit, integration and automated UI tests; structured local logging; static analysis.
- TEC-04: Public separate GitHub repository; GitHub Actions CI/CD, automated release builds, Release Drafter, vulnerability scanning, automated release notes. Tests and x64/ARM64 builds required before merge.
- DST-01: Self-contained standalone EXE, portable ZIP, Windows installer (MSI or setup.exe), Winget package; no separate .NET install.
- DST-02: Automatic update checks and notification, not automatic installation; semantic versioning.
- DST-03: Uninstall removes application-managed data, settings and history. Proposed safeguard: never delete explicitly exported user files or remote objects implicitly; apply BUILD-ALL.md safe uninstall scope.
- DST-04: Public source with copyright retained and redistribution restricted; exact license open, not OSI open source. Signing undecided; dedicated website later.
- DST-05: README with screenshots/features, installation, contribution guide, architecture, R2 setup, shortcut reference, changelog, roadmap and AGENTS.md.

## Proposed performance targets (not validated)
Hotkey to frozen overlay <=100 ms warm; cold startup <=1 s; idle working set <=50 MB; idle CPU <1%; annotation rendering 60 FPS; 1080p clipboard export <=150 ms. Benchmark on representative Windows 11 hardware, document hardware, percentiles and measurement method. Do not claim targets met until measured; managed runtime and multi-monitor capture may require revised budgets.
