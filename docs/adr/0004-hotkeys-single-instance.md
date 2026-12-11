# ADR 0004: Global hotkeys, tray lifetime and single instance

- Status: Accepted
- Date: 2026-12-11
- Scope: Hotkey registration, PrintScreen handling, background lifetime, second-launch behaviour

## Context

CAP-04 requires configurable global shortcuts (default PrintScreen for region) with conflict detection and
guidance; CAP-05 startup with Windows and a desktop shortcut; CAP-07 a single running instance where later launches
activate the existing one. Windows 11 binds PrintScreen to Snipping Tool by default.

## Decision

- Hotkeys use `RegisterHotKey` (thread hotkeys, `MOD_NOREPEAT`) on a dedicated message-loop thread
  (`MessageLoopThread`), independent of the UI thread, so a busy UI never drops a hotkey. Presses are marshalled to
  the UI dispatcher.
- Registration is per action and reports `Registered`, `Conflict` or `Invalid`. When plain PrintScreen cannot be
  registered (typically because the Windows "Use the Print screen key to open screen capture" setting is on), Beam
  shows specific guidance to turn that setting off; other conflicts show generic guidance. Settings offers
  recording, clearing and live probing.
  Defaults: Region = PrintScreen, Window = Alt+PrintScreen, Monitor = Ctrl+PrintScreen, Freeform/Element unbound.
- Beam is a tray application (`ShutdownMode.OnExplicitShutdown`). A plain launch opens Settings as the main window;
  `--background` (used by the Run key) stays in the tray. Tray left-click starts the default capture.
- Single instance: a per-user, per-data-directory `Local\` mutex plus a `CurrentUserOnly` named pipe. Secondary
  launches forward their arguments (`--capture <mode>`, `--delay N`, `--settings [section]`, `--history`,
  `--about`, `--exit`) and exit; a launch without arguments asks the primary to show Settings.
- Startup with Windows uses the HKCU Run value; the desktop shortcut uses `--capture region`.

## Consequences

- No elevated privileges or low-level keyboard hooks are needed.
- PrintScreen cannot be taken over while the Windows setting is on; Beam explains how to change it and the other
  shortcuts keep working.
- `BEAM_PROFILE_ROOT` isolates data and the single-instance scope for testing.
