# Task queue
All milestones authorized. Expand each row into requirement-linked tasks as needed. Verification blockers do not prevent independent implementation.

| Task | Scope | State | Dependency |
|---|---|---|---|
| M1-01 | Scaffold solution, tests, CI and document capture spike plan | Ready | None |
| M1-02 | Compare capture APIs and document decision | Pending | M1-01 |
| M1-03 | Tray, single instance, global hotkey | Pending | M1-01 |
| M1-04 | Frozen overlay, region selection, DPI and monitor mapping | Pending | M1-02 |
| M1-05 | Clipboard export, cancellation and repeated capture | Pending | M1-03, M1-04 |
| M1-06 | Runtime acceptance tests and benchmark evidence | Pending | M1-05 |
| M2-01 | Inline toolbar, editable shapes, colors and thickness | Pending | M1 capture |
| M2-02 | Blur, pixelation, redaction, undo/redo, zoom/crop | Pending | M2-01 |
| M3-01 | Monitor/window/UI element/freeform capture and fallback | Pending | M1 capture |
| M3-02 | Delays, mode toolbar and hotkeys | Pending | M3-01 |
| M4-01 | PNG export, history JSON, cleanup and re-edit | Pending | M2 |
| M4-02 | Settings, themes, watermark, notifications, native share, About | Pending | M4-01 |
| M5-01 | R2 providers, credential protection, gateway and expiry | Pending | M4 export |
| M5-02 | Upload preview, links, retry, deletion and integration tests | Pending | M5-01 |
| M6-01 | Packaging, installer, Winget, update notifications | Pending | M1–M5 implementation |
| M6-02 | Release Drafter, release workflows, documentation | Pending | M6-01 |
| FINAL | Full regression, UAT, benchmarks, traceability and report | Pending | All implementation |

States: Ready, In progress, Blocked, Implemented (unverified), Verified. Link requirement IDs and evidence when changing state. See ROADMAP.md and BUILD-ALL.md.
