# ADR 0005: Storage of settings, history and credentials

- Status: Accepted
- Date: 2026-12-11
- Scope: Data locations, portable mode, settings format, history retention, secret storage

## Context

BUILD-ALL.md defaults: JSON settings with protected credentials kept separately, no import/export in V1, portable
settings beside the EXE with an explicit writable fallback, history in per-user AppData, installed settings in
AppData, auto-apply of validated settings, maximum history 500 (configurable), collision suffixes, atomic JSON
writes, one history entry per distinct successful export, and cleanup/uninstall that preserves explicit exports.

## Decision

- **Locations** (`AppPaths`): an `installed.marker` file beside `Beam.exe` (written by the installer) marks an
  installed build, whose settings live in `%AppData%\Beam\settings.json`. Otherwise the build is portable and uses
  `Beam.settings.json` beside the EXE, falling back to `%AppData%\Beam` when that folder is not writable (shown in
  Settings). History, logs, crash reports and temporary files always live in `%LocalAppData%\Beam`. Default save
  folder: `Pictures\Beam`.
- **Settings:** a versioned `BeamSettings` record serialized with System.Text.Json source generation. `SettingsService`
  validates and normalizes every change (clamped ranges, HTTPS-only URLs, hotkey syntax and duplicates), applies it
  immediately and persists it debounced with `AtomicFile` (write temp, flush, replace). A corrupt file is kept as
  `*.corrupt-<timestamp>` and defaults are used.
- **Credentials:** the R2 secret access key and gateway API key are stored only in Windows Credential Manager
  (generic credentials, DPAPI-protected per user, `Beam:` target prefix). They never appear in settings JSON, logs
  or crash reports.
- **History:** PNG copies plus an atomic JSON index; a missing or corrupt index is rebuilt from the files. One entry
  per distinct exported image within a capture session (repeated identical exports update the entry; cancelled
  captures create none). Retention (`HistoryRetentionPolicy`) removes the oldest entries beyond the configured count
  (default 500, 10–10000) after each addition and at startup, with an informational notification (EXP-07).
  Explicit exports (`SavedPath`) are never deleted by cleanup.
- **File names:** `Screenshot_yyyy-MM-dd_HHmmss.png` with `_2`, `_3`, … on collision.
- **Uninstall** (`--uninstall-cleanup`, run by the installer): removes Beam-owned settings, history copies and index,
  logs, crash reports, temporary files, `Beam:` credentials, the Run value, the notification identity and the
  desktop shortcut; explicit exports and remote objects are kept.

## Consequences

- Portable and installed builds behave identically apart from the settings location.
- No settings import/export in V1.
