# ADR 0006: Clipboard and export pipeline

- Status: Accepted
- Date: 2026-12-11
- Scope: Clipboard formats, encoding, threading, save and share

## Context

EXP-01 requires copying the edited image to the clipboard as the primary, fastest action (1080p ≤ 150 ms target),
pasting correctly into common Windows apps (Office, Teams, browsers, Paint). EXP-02 requires save without a dialog
and native Windows sharing. EXP-04 requires metadata-free images.

## Decision

- Flatten once on the UI thread with the shared renderer (ADR 0003), then do everything else off the UI thread.
- The clipboard is written by a dedicated message-loop thread that owns a message-only window, in one
  `OpenClipboard` transaction with three formats:
  - `PNG` (registered format) — lossless with alpha, preferred by browsers and Office;
  - `CF_DIBV5` (BITMAPV5HEADER with BI_BITFIELDS masks, straight alpha);
  - `CF_DIB` (32-bit, for legacy consumers such as Paint).
  PNG for the clipboard uses the fastest compression level.
- Clipboard contention (another app holding the clipboard) is retried briefly and then reported as
  `ClipboardUnavailableException` with a clear message; the capture stays open so the user can retry.
- `CopyAsync` returns as soon as the clipboard holds the image; the history entry is recorded in the background.
- Save writes a PNG with default compression to the configured folder using collision-free names; share writes a
  temporary PNG and opens the Windows share sheet (`IDataTransferManagerInterop`) owned by a capture-excluded
  helper window.
- The PNG encoder in Core writes only IHDR, IDAT and IEND chunks, so exports never carry metadata.

## Consequences

- No WinForms/WPF clipboard dependency; works identically on x64 and ARM64.
- Clipboard and save timings are measured in docs/benchmarks; release gates use the measured numbers.
