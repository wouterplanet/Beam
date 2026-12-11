# ADR 0003: Capture overlay and editor model

- Status: Accepted
- Date: 2026-12-11
- Scope: Frozen capture, overlay windows, selection modes, annotation editing, rendering and export fidelity

## Context

CAP-01..CAP-08 and EDT-01..EDT-08 require region/window/monitor/freeform/element capture of a frozen desktop across
mixed-DPI monitors, in-place editing with the approved toolbar layout (assets/capture-reference.jpg), undo/redo,
crop, irreversible redaction, and pixel-identical preview and export. The overlay must appear within 100 ms.

## Decision

- **Freeze first:** the hotkey handler captures the whole virtual desktop once (ADR 0002) on a worker thread and
  snapshots monitor and top-level window layout at the same moment (`DesktopSnapshot`). All selection happens on
  this still image; nothing moves underneath the user.
- **One borderless topmost overlay window per monitor**, positioned in physical pixels, each showing its slice of
  the   snapshot at 1:1 device pixels (no resampling, so mixed DPI stays sharp). Toolbars are Avalonia controls in a
  toolbar layer (`Canvas`) of the overlay window that hosts the selection, placed adaptively around the selection
  (`ToolbarLayout`, gap 8 px, kept on-screen), fixed tool order.
- **Single editor state machine in Core:** `CaptureEditor` owns phase (Selecting/Editing), mode, tool, color,
  thickness, region, annotations (immutable list), selection, hover candidate and an `UndoRedoStack` of immutable
  `EditorState`s. All windows forward input to the same editor in *image* coordinates, so selections can span
  monitors and the UI is a thin view.
- **Modes:** window bounds come from the frozen window list (z-order hit test); element mode adds a debounced
  (60 ms) UI Automation lookup rooted at the frozen top-level window; monitor mode preselects the monitor under the
  cursor; freeform uses a polygon mask applied at export.
- **Rendering:** one `AnnotationRenderer` is used for the live overlay and for export (`ImageFlattener`), and
  blur/pixelate patches are computed from the original captured pixels (`EffectCache`), so the exported PNG equals
  the preview. Overlay chrome (dimming, handles, toolbars) is never part of the export pipeline.
- **Re-edit (HIS-05):** a history PNG is opened as a synthetic snapshot in a single centered overlay and edited with
  the same editor.
- **New capture while editing (CAP-06):** while selecting, a new hotkey only switches mode; while editing, the user
  confirms discarding first.

## Consequences

- Core tests cover selection math, handles, crop, undo/redo and escape semantics without UI.
- Memory: the frozen desktop is held once (BGRA) plus one GPU bitmap; it is released when the session closes.
- Exports are always flattened PNGs; there is no layered file format in V1.
