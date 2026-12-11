# ADR 0008: Annotations, obfuscation and redaction

- Status: Accepted
- Date: 2026-12-11
- Scope: Annotation model, blur/pixelate/redact semantics, watermark, export flattening

## Context

EDT-01..EDT-08 require arrow, rectangle, line, blur, pixelate, redact and crop tools, six colors and three
thicknesses, selection/move/resize/delete, unlimited undo/redo within a session, an optional watermark, and that
redaction is irreversible in exported images.

## Decision

- Annotations are immutable records (`SegmentAnnotation` for arrow/line, `BoxAnnotation` for rectangle, blur,
  pixelate, redact) stored in image pixel coordinates; edits produce new `EditorState`s pushed on the undo stack.
- Blur (three-pass box blur approximating Gaussian) and pixelation are computed from the **original captured
  pixels**, never from other annotations, and are labelled obfuscation; **Redact** replaces pixels with an opaque
  solid fill and is the recommended way to hide secrets.
- Effect rectangles are rounded outward to whole pixels so no partially covered pixel survives.
- Export flattens source pixels, effects, shapes and the optional watermark into a new bitmap; the original pixels
  under redactions are not present in the output, and no layers or metadata are written.
- Crop changes the region (undoable) and never resamples.
- Watermark (WM-*) is off by default, configured in Settings (text, color, size, opacity, position) and toggled per
  capture from the toolbar.
- The last tool, color and thickness are remembered (`EditorPreferences`); crop is never restored as the start tool.

## Consequences

- Tests verify that pixels under redaction in the exported image equal the fill color and that blur/pixelate do not
  depend on overlapping annotations.
- Users are told that blur and pixelate are not secure redaction.
