# Changelog

All notable changes to Beam are documented here. Versions follow [Semantic Versioning](https://semver.org/). Release notes for each published version are drafted by Release Drafter from merged pull requests.

## [Unreleased] — 0.1.0

First complete implementation of milestones M1–M6. Nothing has been published yet.

### Added

- **Capture (M1–M2)**
  - Region, monitor, window, UI-element (UI Automation) and freeform capture.
  - The desktop is frozen instantly with GDI, and a selection can span monitors.
  - Optional 3, 5 or 10 s delay, and the selection can be moved and resized.
  - Configurable global hotkeys with conflict guidance for Print Screen.
  - Tray icon, start with Windows, single-instance activation, and command-line actions.
- **Inline editor (M2–M3)**
  - Floating toolbar that follows the approved capture reference.
  - Arrows, rectangles, lines, blur, pixelation and opaque redaction.
  - Six-colour palette and three stroke thicknesses; the last tool, colour and thickness are remembered.
  - Shift constrains shapes; move, resize and delete annotations; undo and redo; zoom; crop.
  - Text watermark.
- **Export (M1–M3)**
  - Copy to the clipboard as PNG, CF_DIBV5 and CF_DIB.
  - Save as a timestamped PNG with collision suffixes.
  - Share through the Windows share sheet.
  - Every export flattens only the pixels; redaction replaces source pixels.
- **History (M4)**
  - Local PNG history with an atomic, recoverable JSON index.
  - 30-day and maximum-count retention.
  - Compact history window: copy, open location, delete, re-annotate, upload, copy link and remote delete.
- **Cloud sharing (M5)**
  - Optional Cloudflare R2 sharing, either direct with presigned or public links, or through the optional Worker gateway.
  - Each upload is previewed and must be confirmed. Metadata is stripped, and credentials are kept in Windows Credential Manager.
- **Settings, About and updates (M4–M6)**
  - Settings window with General, Shortcuts, Saving and history, Watermark, Cloud and Privacy sections.
  - About window with third-party notices.
  - Update notifications from GitHub Releases, never installed automatically.
  - Local crash reports with paths redacted.
- **Distribution (M6)**
  - Self-contained single-file EXE, portable ZIP, and per-user Inno Setup installer with safe uninstall cleanup, for x64 and ARM64.
  - winget manifest templates.
- **Engineering**
  - CI on x64 and ARM64 runners, CodeQL, vulnerable-package and dependency review, and Release Drafter.
  - PR release drafting and automatic versioned x64/ARM64 release publication on merge to `main`, separate from build/test-only CI.
  - Benchmarks and ADRs 0001–0011.

### Fixed

- Fixed accessibility and validation defects found during independent UI Automation acceptance testing (D-01–D-08):
  - The About window includes the full third-party notices, in an Expander with an accessible name.
  - Numeric settings reject out-of-range values without clamping them silently.
  - The save folder rejects invalid path characters.
  - Hotkeys that were unavailable can be retried.
  - The secret box never exposes its value through UI Automation.
  - The cloud status and upload dialog describe gateway-managed link lifetimes.
  - Unnamed controls have accessible names.
  - History hides entries whose files are missing.
- Shutdown is now logged.

### Security

- Blur and pixelate never reveal pixels under an overlapping opaque redaction, whatever order they were created in. Effects are drawn first, and redactions and shapes are drawn afterwards.
