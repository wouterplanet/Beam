# ADR 0001: Technology stack and modular architecture

- Status: Accepted
- Date: 2026-12-11
- Scope: Runtime, UI framework, project structure, dependency injection, static analysis

## Context

REQUIREMENTS.md TEC-01..TEC-03 and BUILD-ALL.md require C#, Avalonia, SOLID, MVVM, dependency injection and a modular
UI/Core/Infrastructure split, a self-contained x64 and ARM64 Windows 11 build, and fast local capture (hotkey to overlay
≤ 100 ms, cold start ≤ 1 s, idle ≤ 50 MB / < 1 % CPU). BUILD-ALL.md authorizes .NET 10 LTS when compatible.

## Decision

- **Runtime:** .NET 10 (LTS), `net10.0` for Core and `net10.0-windows10.0.19041.0` for Infrastructure/UI, published
  self-contained for `win-x64` and `win-arm64` with ReadyToRun and tiered PGO.
- **UI:** Avalonia 11.3 with the Fluent theme, compiled bindings by default (`AvaloniaUseCompiledBindingsByDefault`),
  CommunityToolkit.Mvvm source generators for observable properties and commands.
- **Projects** (strict dependency direction UI → Infrastructure → Core):
  - `Beam.Core` — platform-neutral domain: capture editor state machine, annotations, geometry, imaging (PNG codec,
    effects), export/history/settings/cloud services, platform interfaces (`IScreenCaptureService`,
    `IClipboardService`, `IHotkeyService`, …). No Avalonia or Win32 references, so it is fully unit-testable.
  - `Beam.Infrastructure` — Windows implementations of the Core interfaces (GDI capture, Win32 clipboard/hotkeys,
    UI Automation, Credential Manager, toasts, share sheet, shell integration, JSON stores, file logging, IPC) and
    `AddBeamInfrastructure` registration.
  - `Beam.UI` (assembly `Beam`) — Avalonia views, view models, overlay rendering and the composition root
    (`Services/AppServices.cs`).
- **DI:** Microsoft.Extensions.DependencyInjection with `ValidateOnBuild`/`ValidateScopes`; singletons for
  services, transients for window view models.
- **Logging:** Microsoft.Extensions.Logging with a local, asynchronous file provider (no network sinks).
- **Static analysis:** `AnalysisMode=Recommended`, nullable enabled, warnings as errors in Release, CodeQL in CI,
  Dependabot and `dotnet list package --vulnerable` for dependencies. Suppressions are limited to rules that do
  not fit an application (listed with reasons in `.editorconfig`, e.g. CA1303 because UI text comes from resx and
  literals in code are diagnostics, CA2007 because UI flows need the synchronization context).

## Consequences

- Core logic (selection, annotation, undo/redo, cropping, export decisions, retention, settings validation, cloud
  signing) is covered by fast unit tests without a desktop.
- Win32 interop is isolated behind interfaces; replacing GDI capture or adding a packaged (MSIX) identity only
  touches Infrastructure.
- Avalonia's Skia renderer adds ~30–40 MB of baseline working set; meeting the 50 MB idle target needs measurement
  of private bytes vs working set (see docs/benchmarks).

## Alternatives considered

- WinUI 3 / WPF: rejected by the requirement to use Avalonia.
- A single project: rejected; it would mix Win32 interop with domain logic and block headless testing.
