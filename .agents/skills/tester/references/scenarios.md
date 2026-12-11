# Scenario catalog
Execute only implemented, in-scope features. Add exploratory cases for changed behavior.

## M1 core capture
- Launch Beam; find tray icon; press Print Screen from another app. Check frozen screen, responsiveness and no Beam UI in capture.
- Drag a rectangle in each direction, including tiny regions and screen edges. Check exact image boundaries and selection dimensions when implemented.
- Copy, paste into Paint or another local image-capable app; verify actual pixels and dimensions, no overlay or handles. Check repeated copy and capture, focus restoration, and keep-open behavior where required.
- Cancel with Escape; verify no accidental clipboard overwrite or persistent overlay. Repeat capture after cancellation.
- Test across monitors, negative coordinates, mixed DPI and portrait displays where hardware permits. Record untested combinations as blocked.
- Try rapid repeated hotkeys, locked clipboard, hotkey conflicts and second launch when in scope. Check recovery and absence of duplicate instances.

## Later milestones
- Annotation: draw, move, resize, delete, undo/redo; verify colors, thickness, crop, zoom, redaction and flattened export. Check toolbar near edges and theme contrast.
- Advanced capture: window/UI element/freeform/delay; check fallback and cancellation.
- Local productivity: save PNG, reopen history, cleanup, watermark, notifications, settings persistence and native share. Ensure explicitly saved files are not removed by history cleanup.
- Cloud: preview and cancel, authorized test upload, link in separate browser, failure/retry, remote deletion and expiration evidence. Never upload real private content. Check offline capture.
- Distribution: install, portable launch, update notification, uninstall in disposable environment; verify x64 and ARM64 separately.
