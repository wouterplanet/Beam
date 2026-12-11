# Beam performance measurements, 2026-12-11

This record compares Beam against the non-functional budgets in [REQUIREMENTS.md](../../REQUIREMENTS.md) (section "Non-functional requirements"):

- hotkey to frozen overlay ≤100 ms warm
- cold startup ≤1 s
- idle working set ≤50 MB
- idle CPU <1 %
- annotation rendering at 60 FPS
- 1080p clipboard export ≤150 ms

Every number below was measured on the machine described here, on the date shown. A budget is marked **met** only when a measurement covers it directly. Values that are not measured are marked **BLOCKED** or **not measured**, and are not claimed.

## Environment

| Item | Value |
|---|---|
| Machine | Hyper-V guest, no physical GPU; D3D11 runs on WARP ("Microsoft Basic Render Driver") |
| CPU | Intel Xeon Platinum 8370C @ 2.80 GHz, 4 cores / 8 logical processors |
| RAM | 32 GiB |
| OS | Windows 11 Pro 25H2, build 26200, x64 |
| Runtime | .NET 10.0.10, SDK 10.0.302 |
| Session | RDP session 2, **Disconnected** during these runs. Because there is no input desktop, `BitBlt` fails with error 5 and synthetic input cannot be delivered. |
| Build | Release. Startup and idle numbers come from the published single-file, self-contained, ReadyToRun `win-x64` EXE produced by `tools\Publish-Beam.ps1` (192.7 MB). |

> This environment is not representative of user hardware: there is no GPU, and the display is a remote adapter. Repeat every measurement on physical Windows 11 x64 and ARM64 hardware before release.

### Re-check on the final build (commit 417d2ed)

The main tables below were measured on an earlier build of `feature/beam-v3-implementation` (commit 1bc2c9f plus the benchmark tooling). The changes since then are mostly in the Settings and History UI. The main measurements were repeated on the same machine against commit 417d2ed and the final `win-x64` EXE (193.7 MB), using the same method:

| Measurement | Re-check result |
|---|---|
| `export.copy.total.1080p` (30 iterations, 3 warm-up) | median 66.11 ms, p95 89.78 ms; clipboard round trip pixel-identical |
| `export.copy.total.4K` | median 256.24 ms, p95 293.12 ms |
| Startup, launch to "Beam started" (runs 2–7 of 7) | median 287.5 ms, range 284–324 ms |
| Idle over 72.9 s | CPU 0.035 % of the machine; private working set 15.6 MB average; total working set 86.8 MB average |
| `capture.gdi.desktop` | BLOCKED: `BitBlt` error 5, no input desktop |

These agree with the original figures within run-to-run noise, so the verdicts below still apply.

## Summary against the budgets

| Budget | Result | Verdict |
|---|---|---|
| 1080p clipboard export ≤150 ms | copy total (flatten with 7 annotations, PNG encode, clipboard write) has a median of **66.0 ms** and p95 of **85.1 ms**; n=30 | **met** on this machine |
| Cold startup ≤1 s | launch to "Beam started" has a median of **286 ms**, range 279–453 ms, n=6, with a warm OS file cache | **met** for warm-cache launches; a first launch after reboot was **not measured** |
| Idle CPU <1 % | **0.035 %** of total machine CPU (0.28 % of one core) over 60.7 s | **met** |
| Idle working set ≤50 MB | private working set has an average of **15.6 MB** (max 16.1). Total working set has an average of **85.4 MB** (max 88.2) | **met** if the budget means the private working set, which is what Task Manager shows. **Not met** if it means total working set including shared pages; see the analysis below |
| Hotkey to frozen overlay ≤100 ms warm | not measurable without an input desktop | **BLOCKED** |
| Annotation rendering 60 FPS | not measurable without an interactive desktop | **BLOCKED** |

## Export pipeline (`tools/Beam.Benchmarks`)

The harness calls Beam's production code directly:

- `PixelBuffer` capture buffer
- `ImageFlattener` and `AnnotationRenderer`, the same code as Copy, Save and Upload
- `PngCodec`
- `Win32ClipboardService`

It runs these on a deterministic synthetic screen-like image (`SyntheticScreen`, seed 42), on Avalonia's headless platform with real Skia rendering. After the timing loop it reads the clipboard back through an independent Win32 reader, decodes the PNG format and compares every pixel with the flattened image.

How to reproduce (this overwrites the clipboard):

```powershell
dotnet build tools\Beam.Benchmarks\Beam.Benchmarks.csproj -c Release
<artifacts>\bin\Beam.Benchmarks\release\Beam.Benchmarks.exe --iterations 30 --warmup 3 --output export.json
```

- Each scenario runs `--warmup` untimed iterations, then `--iterations` timed iterations measured with `Stopwatch`.
- `export.png.optimal` uses `max(5, iterations/3)` iterations because it runs on the background save and upload path.
- p95 uses linear interpolation between order statistics.
- `--no-clipboard` skips the clipboard scenarios.

### Raw tool output (30 iterations, 3 warm-up)

```text
scenario                            median ms     p95 ms     min ms     max ms  notes
overlay.sourceBitmap.1080p               5.22       5.61       5.11       5.84  capture buffer → Avalonia bitmap on overlay open
editor.blurPatch.1080p                   4.50       4.59       4.45       4.62  cold blur patch 300x150 (scaled)
export.flatten.plain.1080p               2.32       4.50       1.25       5.38  no annotations (exact crop)
export.flatten.annotated.1080p           8.32      10.19       7.92      10.72  7 annotations, full-screen region, warm effect cache
export.png.fastest.1080p                32.92      35.19      32.07      38.37  1791 KiB
export.png.optimal.1080p                69.62      70.76      68.85      70.93  1328 KiB (save path, background)
export.clipboard.write.1080p            26.60      30.42      22.44      34.23  PNG + CF_DIBV5 + CF_DIB
export.copy.total.1080p                 66.00      85.12      62.86      90.51  flatten(annotated) + PNG fastest + clipboard; target ≤150 ms at 1080p
verify.clipboard.roundtrip.1080p         0.00       0.00       0.00       0.00  PNG decoded 1920x1080 pixel-identical=True; formats: PNG, CF_DIBV5, CF_DIB, CF_BITMAP
overlay.sourceBitmap.4K                 20.71      21.00      20.39      21.11  capture buffer → Avalonia bitmap on overlay open
editor.blurPatch.4K                     17.74      19.25      17.43      20.95  cold blur patch 300x150 (scaled)
export.flatten.plain.4K                  7.41      10.61       6.59      11.61  no annotations (exact crop)
export.flatten.annotated.4K             36.58      41.92      32.28      43.93  7 annotations, full-screen region, warm effect cache
export.png.fastest.4K                  132.05     138.31     128.93     151.39  7271 KiB
export.png.optimal.4K                  267.68     288.63     265.25     292.25  5408 KiB (save path, background)
export.clipboard.write.4K               92.84     110.80      84.25     111.38  PNG + CF_DIBV5 + CF_DIB
export.copy.total.4K                   255.99     278.36     245.38     303.39  flatten(annotated) + PNG fastest + clipboard; target ≤150 ms at 1080p
verify.clipboard.roundtrip.4K            0.00       0.00       0.00       0.00  PNG decoded 3840x2160 pixel-identical=True; formats: PNG, CF_DIBV5, CF_DIB, CF_BITMAP
capture.gdi.desktop                   BLOCKED  InvalidOperationException: BitBlt failed (error 5). (session: no input desktop (disconnected/locked))
```

The `verify.*` rows are correctness checks, not timings. The clipboard held PNG, CF_DIBV5 and CF_DIB, plus the CF_BITMAP that Windows synthesises. The decoded PNG was pixel-identical to the flattened export at both sizes.

### Observations

- **1080p copy** takes 66 ms median and 85 ms p95, well within the 150 ms budget. The largest single cost is PNG encoding at about 33 ms. A full-screen 1080p copy with 7 annotations needs only 8 ms to flatten.
- **4K copy** takes 256 ms median. The requirements set no 4K budget. PNG encoding (132 ms) and the clipboard write (93 ms) dominate, and both scale with pixel count. This is the main target if a 4K budget is added. Possible options include writing the DIB first and rendering PNG lazily with delayed clipboard rendering, or using a faster PNG encoder.
- **Overlay preparation** converts the frozen capture to an Avalonia bitmap in 5.2 ms at 1080p and 20.7 ms at 4K. That cost falls inside the hotkey-to-overlay budget.
- **Blur and pixelate patches** take 4.5 ms (1080p) and 17.7 ms (4K) the first time. They are cached per effect, so redraws that follow do not pay this cost.

## Startup (published `win-x64` EXE)

Method:

1. Use a fresh, isolated profile per run (`BEAM_PROFILE_ROOT`).
2. Start `Beam.exe --background`.
3. Record the interval from `Process.StartTime` to the timestamp of the `AppRuntime: Beam started` log line. The log flushes per line with millisecond timestamps.
4. Stop the instance with `Beam.exe --exit`.

The OS file cache was warm because the EXE had been run before. The single-file native libraries were already extracted to `%TEMP%\.net\Beam`.

| Run | Launch → Beam started (ms) | Launch → first log line (ms) | First log line → started (ms) |
|---|---|---|---|
| 1 | 453 | 139 | 314 |
| 2 | 281 | 99 | 182 |
| 3 | 279 | 102 | 177 |
| 4 | 288 | 105 | 183 |
| 5 | 284 | 102 | 182 |
| 6 | 442 | 176 | 266 |

The median is 286 ms; min 279 ms, max 453 ms; n=6. A true cold start after a reboot, with an empty file cache and native extraction, was **not measured**.

## Idle resource use (published `win-x64` EXE)

Method:

1. Start `Beam.exe --background` with a fresh profile and wait 10 s.
2. Sample once per second:
   - `Process.WorkingSet64` and `PrivateMemorySize64` over 60 s
   - the performance counters `\Process(Beam)\Working Set - Private` and `\Process(Beam)\Working Set` over a separate 30 s window
3. Compute CPU as the `TotalProcessorTime` delta divided by wall time × 8 logical processors.

| Metric | Average | Min | Max |
|---|---|---|---|
| Private working set (Task Manager "Memory") | 15.6 MB | 14.6 MB | 16.1 MB |
| Total working set | 85.4 MB | 79.5 MB | 88.2 MB |
| Private bytes (commit) | 30.6 MB | 29.6 MB | 31.1 MB |
| CPU | 171.9 ms over 60.7 s: 0.035 % of the machine, 0.28 % of one core | | |

At idle the process had 22 threads and 678 handles.

**Working-set analysis.** About 65–70 MB of the total working set is shareable image pages, not Beam-private memory. The largest mapped modules are:

| Module | Size (MB) |
|---|---|
| `Beam.exe` single-file bundle, R2R code | 9.8 |
| `libSkiaSharp` | 9.0 |
| `windows.storage` | 8.4 |
| `shell32` | 7.4 |
| `d3d10warp` | 5.7 |
| ANGLE `libGLESv2` | 5.2 |

Smaller system DLLs make up the rest, 55 modules in total. Most of these pages are shared with other processes and the OS can trim them.

Options to reduce the total figure, not applied, and each has trade-offs against capture latency:

- trimming the working set after start
- a software renderer instead of ANGLE
- removing shell integration

The budget should state which working-set definition applies. This is recorded as an open item in the final report.

## Capture and hotkey latency

Measuring hotkey to frozen overlay needs an input desktop. This run had none, so `capture.gdi.desktop` failed with `BitBlt` error 5 and it is **BLOCKED**.

The only capture timings available come from the M1 capture spike, [2026-12-capture-api-spike.md](2026-12-capture-api-spike.md), taken while the RDP session was interactive. A GDI full-desktop capture took a median of 38.6 ms at 1272x634 with 32 Hz composition. Adding the 5.2 ms overlay preparation measured here does not give a measured end-to-end latency. Window creation and first present are still unmeasured.

To measure on an interactive desktop:

1. Start Beam.
2. Press the region hotkey 30 times, pressing Esc between captures.
3. Read the `Capture overlay shown: freeze X ms, total Y ms` lines from `%LOCALAPPDATA%\Beam\Logs`, or `<profile>\Local\Logs` with `BEAM_PROFILE_ROOT`.

The 60 FPS annotation-rendering check needs an interactive desktop and a frame-time trace, for example with PresentMon. It is **BLOCKED** for the same reason.
