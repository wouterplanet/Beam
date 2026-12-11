# Benchmarks

Dated, reproducible performance evidence. Each record states its hardware, method, sample counts and percentiles. A budget is marked met only when a measurement covers it directly.

| Date | Record | Scope |
|---|---|---|
| 2026-12-11 | [Capture API spike](2026-12-capture-api-spike.md) | GDI vs DXGI Desktop Duplication vs Windows.Graphics.Capture (ADR 0002) |
| 2026-12-11 | [Beam performance](2026-12-11-beam-performance.md) | Export/clipboard pipeline (`tools/Beam.Benchmarks`), startup and idle resources of the published x64 build; hotkey latency and 60 FPS blocked (no interactive desktop) |

Tools:

- `tools/Beam.Benchmarks` measures Beam's production export code: flatten, PNG and clipboard. It verifies a clipboard round trip. Its capture scenario needs an interactive desktop. It overwrites the clipboard.
- `tools/Beam.CaptureSpike` compares capture APIs.
