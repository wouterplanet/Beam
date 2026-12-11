# Beam

![Beam logo](assets/beam-logo.png)

**Capture it. Beam it.** A tool by Wouter Planet.

Beam is a speed-first screenshot utility for Windows 11 x64 and ARM64, built with C# and Avalonia. Press a hotkey and the desktop freezes instantly. Select a region, window, monitor, UI element or freeform shape, then annotate it in place. Copy, save or share it without opening a separate editor.

![Capture interface](assets/capture-reference.jpg)

> Status: all six roadmap milestones are implemented on the `feature/beam-v3-implementation` branch, and no release has been published yet. Interactive acceptance testing on a physical desktop, ARM64 hardware and multi-monitor/HDR setups is still outstanding; see [STATUS.md](STATUS.md) and the [final report](docs/final-report.md).

## Features

- **Capture modes:** rectangular region, whole monitor, application window, automatically detected UI element (UI Automation, with fallback to manual selection) and freeform.
  - The desktop freezes the moment capture starts, and a selection can span monitors.
  - Optional 3, 5 or 10 second delay.
  - You can move and resize the selection before export.
- **Inline editing** on a floating toolbar that follows the selection.
  - Shapes: arrows, rectangles and lines.
  - Effects: blur, pixelation, and opaque redaction that replaces the pixels.
  - Six-colour palette and thin, medium or thick strokes.
  - Move, resize and delete annotations; undo and redo; zoom; crop.
  - Optional text watermark.
- **Export:** copy to the clipboard as PNG plus DIB, save as PNG, or use the Windows share sheet.
  - Exports contain only the flattened pixels: no toolbars or handles, and no hidden original pixels under redactions.
- **History:** every completed screenshot is kept locally as a normal PNG, for 30 days and up to a configurable count.
  - The compact history window can copy an entry, open its file location, delete it, re-annotate it, upload it, copy its link or delete it remotely.
- **Optional Cloudflare R2 sharing:** off until you configure it.
  - Beam shows a preview and asks for confirmation before every upload, strips metadata, then copies the share link.
  - Credentials are stored in Windows Credential Manager.
- **Always available:**
  - tray icon and configurable global hotkeys
  - start with Windows
  - single instance: a second launch activates the running one
  - update notifications (Beam never installs updates automatically)
  - crash reports kept local, with paths redacted

## Installation

Beam is self-contained, so it does not need a separate .NET installation. Each version provides:

| Package | Description |
|---|---|
| `Beam-<version>-win-x64-portable.zip` / `-win-arm64-portable.zip` | Unzip and run `Beam.exe`. Settings and history live in `%LOCALAPPDATA%\Beam` and `%APPDATA%\Beam`. |
| `Beam-<version>-x64-setup.exe` / `Beam-<version>-arm64-setup.exe` | Per-user installer, no administrator rights needed. Adds a Start menu entry and an optional "Beam Capture" desktop shortcut. Uninstall removes Beam-managed settings, history and logs. It never removes files you exported elsewhere or objects you uploaded. |
| winget | The manifest templates are in [packaging/winget](packaging/winget). They will be submitted once a release is published. |

PRs update a draft release. Merging into `main` runs the separate Release workflow, which builds and publishes versioned x64/ARM64 installer EXEs and portable ZIPs after verification. CI only builds and tests; it does not package or upload executables. Details are in [docs/distribution.md](docs/distribution.md).

To let Beam own the **Print Screen** key, turn off *Settings → Accessibility → Keyboard → Use the Print screen key to open screen capture* in Windows. If the key is taken, Beam explains the conflict, and you can pick another shortcut in Beam Settings.

## Keyboard shortcuts

Global hotkeys (configurable in Settings → Shortcuts):

| Shortcut | Action |
|---|---|
| Print Screen | Region capture |
| Alt+Print Screen | Window capture |
| Ctrl+Print Screen | Monitor capture |
| (unassigned) | Freeform capture, UI element capture |

Shortcuts in the capture overlay (also available in the right-click menu):

| Shortcut | Action |
|---|---|
| Ctrl+C | Copy to clipboard |
| Ctrl+S | Save as PNG |
| Ctrl+E | Share (Windows share sheet) |
| Ctrl+U | Upload to cloud (after confirmation) |
| Ctrl+H | Open history |
| Ctrl+Z / Ctrl+Y (or Ctrl+Shift+Z) | Undo / redo |
| Ctrl+Plus / Ctrl+Minus / Ctrl+0 | Zoom in / out / reset |
| Delete or Backspace | Delete selected annotation |
| V, A, R, L, B, P, X, C | Select, Arrow, Rectangle, Line, Blur, Pixelate, Redact, Crop |
| W | Watermark |
| 1–6 | Red, blue, green, yellow, black, white |
| [ and ] | Thinner / thicker stroke |
| Shift (while drawing) | Constrain lines/arrows to 45° and rectangles to squares |
| Enter | Select the highlighted window or element |
| Esc | Deselect the active tool first; press again to cancel the capture |

Command line options (these are forwarded to a running instance):

```text
Beam.exe --capture [region|window|monitor|freeform|element] [--delay 3|5|10]
Beam.exe --settings [section] | --history | --about | --background | --exit
```

## Cloud sharing setup

See [docs/cloud/r2-setup.md](docs/cloud/r2-setup.md). There are two providers: direct R2 with presigned or public-domain links, or the optional Cloudflare Worker gateway in [cloud/worker](cloud/worker/README.md), which enforces 30-day links and server-side rate limits. Beam never creates or changes Cloudflare resources for you.

## Architecture

Beam is a .NET 10 solution ([Beam.slnx](Beam.slnx)) using MVVM and dependency injection, with three layers:

| Project | Responsibility |
|---|---|
| `src/Beam.Core` | Platform-independent domain: capture modes and geometry, annotation model and editor commands, export pipeline, history, settings, and the cloud-sharing abstractions |
| `src/Beam.Infrastructure` | Windows implementations: GDI capture, window and UI Automation detection, Win32 clipboard, global hotkeys, single-instance IPC, DPAPI credentials, JSON storage, R2 and gateway clients, and the update check |
| `src/Beam.UI` | Avalonia application: capture overlay and inline toolbar, renderer, Settings, History and About windows, tray icon, and composition root |

Design decisions are recorded as ADRs in [docs/adr](docs/adr/README.md). The full design is in [ARCHITECTURE.md](ARCHITECTURE.md) and [DESIGN.md](DESIGN.md). Performance evidence is in [docs/benchmarks](docs/benchmarks/README.md).

## Building and testing

```powershell
dotnet build Beam.slnx -c Release
dotnet test Beam.slnx -c Release
.\tools\Publish-Beam.ps1 -Runtime win-x64     # portable EXE + ZIP in artifacts\publish
```

Some tests need an interactive desktop: GDI capture and real hotkey presses. They are skipped automatically when the session has no input desktop.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). AI coding agents must follow [AGENTS.md](AGENTS.md). For project state, see [STATUS.md](STATUS.md), [TASKS.md](TASKS.md) and [HANDOFF.md](HANDOFF.md).

## Changelog and roadmap

- [CHANGELOG.md](CHANGELOG.md). Release notes for each version are drafted automatically by Release Drafter.
- [ROADMAP.md](ROADMAP.md) lists milestones M1–M6. Possible later work includes a dedicated website and a licence decision.

## Project documentation

[Requirements](REQUIREMENTS.md) · [Architecture](ARCHITECTURE.md) · [Roadmap](ROADMAP.md) · [Design](DESIGN.md) · [Distribution](docs/distribution.md) · [Benchmarks](docs/benchmarks/README.md) · [ADRs](docs/adr/README.md) · [Third-party notices](THIRD-PARTY-NOTICES.md) · [Agent instructions](AGENTS.md)

## Licence

Copyright © Wouter Planet. The source is intended to be public, with redistribution restricted, and the exact licence has not been selected yet. Public visibility alone does not grant redistribution rights. Do not represent this project as open source until an appropriate licence is chosen.

## Agent harness V3

[Full implementation mandate](BUILD-ALL.md). See the [portable agent harness](docs/harness/README.md).
