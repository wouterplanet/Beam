# Architecture

Confirmed: C# / Avalonia, Windows 11 x64 and ARM64, modular monolith, SOLID, MVVM, DI, JSON history, direct R2 preferred. Use a supported .NET LTS (proposed .NET 10); verify Avalonia compatibility and packaging. No unnecessary CQRS, microservices or event bus.

## Proposed layout
- src/Beam.Core: capture session state, annotation model, commands, interfaces, history policy; no Avalonia or Windows dependency.
- src/Beam.UI: Avalonia views/view models, overlay, tray, settings/history, composition root.
- src/Beam.Infrastructure: native capture adapters, hotkeys, clipboard, Windows share/notifications, JSON/files, credentials, R2.
- tests/Beam.Core.Tests, Beam.Integration.Tests, Beam.UI.Tests.
- assets/, docs/, .github/workflows/, Directory.Build.props, Directory.Packages.props.

UI and Infrastructure depend on Core; composition root wires implementations. Keep capture, rendering, clipboard and storage independently replaceable. Prefer simple interfaces at genuine boundaries.

## Capture spike (M1)
Compare DXGI Desktop Duplication, Windows Graphics Capture and GDI fallback on real hardware. Evaluate first-frame latency, DPI, mixed monitors, negative coordinates, HDR tone mapping, portrait monitors, fullscreen and protected content, ARM64 compatibility, resource disposal. Document chosen APIs and fallback conditions. Capture before showing overlay; map physical pixels to logical coordinates explicitly. No network or history loading on capture path. Use background work for encoding/storage when possible; respect UI/clipboard thread requirements. Handle clipboard contention with bounded retry, hotkey conflicts with actionable guidance, monitor changes by safe cancellation. Single instance IPC activates existing UI. Avoid continuous capture unless justified by measured latency and resource cost.

## Annotation and storage
Keep immutable source pixels and editable annotation objects during session; undo/redo via commands or snapshots with bounded memory. Flatten selected region at native pixel resolution for export. Zoom is view-only. Opaque redaction replaces pixels, not just overlays metadata. Never persist unredacted source solely to enable undo. JSON index with schema version, atomic replacement, serialized writes and recovery; store PNGs separately. Cleanup by age/count, preserve explicit exports. Do not log image content or secrets.

## Cloud: implementation decision (see BUILD-ALL.md)
Direct R2 is user preference. R2 S3-compatible authentication normally requires access key ID and secret, not a single arbitrary API key. Use a dedicated bucket, minimum permissions, Windows-protected credentials, random >=128-bit object identifiers, no listing for public viewers. Evaluate private bucket plus signed read URLs versus public delivery via custom domain; public bucket access and URL lifetime need explicit review. Signed URLs may expire before 30 days; lifecycle deletion may not occur at an exact instant. Enforce access expiration separately if exact deadline required. Direct R2 cannot guarantee application-specific server-side upload rate limits; client throttling is not equivalent. If necessary propose a Worker/API for authenticated uploads and controlled reads, following the V3 cloud decision in BUILD-ALL.md. Confirm remote deletion and cached content behavior. Never commit credentials. Document setup and rotation. Upload only previewed flattened PNG; retry manually; preserve local functionality on failure.

## V3 implementation defaults (see BUILD-ALL.md)
JSON settings, protected secrets separate; no import/export in V1; portable settings beside executable, history in AppData; installed data in per-user AppData; auto-apply settings; rectangle default; watermark off/manual. Validate portable directory writability and explain credentials remain machine/user-bound. Proposed history max 500, as the V3 implementation default. Update checks async and nonblocking. Crash reporting opt-in, provider TBD.

## Testing and quality
Unit tests for geometry, annotation commands, history cleanup, naming and settings. Integration tests for capture/clipboard/storage, credential protection and R2 using isolated test resources. Automated UI tests for overlay selection, hotkeys, editing, export, settings and history; use actual interactive Windows sessions where necessary. CI builds both architectures; distinguish cross-compilation from native ARM64 runtime validation. Required merge checks: tests, both builds, dependency vulnerability scan; static analyzers. Do not claim native validation from cross-builds alone.
