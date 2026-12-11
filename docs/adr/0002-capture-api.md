# ADR 0002: Screen capture API selection

- Status: Accepted
- Date: 2026-12-11
- Scope: How Beam obtains the frozen full-virtual-desktop still at capture activation (task M1-02)
- Evidence: [Capture API spike benchmark, 2026-12-11](../benchmarks/2026-12-capture-api-spike.md) (`tools/Beam.CaptureSpike`)

## Context

When the user presses the capture hotkey (or a delayed capture expires), Beam must freeze the whole virtual desktop *before* it shows its selection overlay. The overlay and every capture mode (region, monitor, window, UI element, freeform) then work on that frozen still. Relevant requirements and constraints:

- **CAP-02**: freeze the desktop immediately on capture activation; seamless selections across monitors. Beam therefore needs one still of the entire virtual desktop, including multi-monitor layouts with negative coordinates and mixed DPI. Physical pixels must be mapped to logical coordinates explicitly.
- **Performance targets (REQUIREMENTS.md)**:
  - hotkey to frozen overlay ≤ 100 ms warm;
  - idle working set ≤ 50 MB;
  - idle CPU < 1 %.

  Capture is only one part of the 100 ms. Overlay creation and first render must fit in the same budget.
- **ARCHITECTURE.md (capture spike)**: compare DXGI Desktop Duplication, Windows.Graphics.Capture (WGC) and GDI on real hardware. Avoid continuous capture unless measured latency and resource cost justify it.
- **GEN-02**: x64 and ARM64.
- **CAP-08 / protected content**: never bypass protected content. Black or missing regions are acceptable.
- **TEC-02**: select capture APIs from measured performance and fallback compatibility.
- The M1 product code (`GdiScreenCaptureService`) already captures with one GDI `BitBlt`. This ADR decides whether that choice is justified by measurement, and when another API must be used.

## Options considered

1. **GDI `BitBlt` on demand.**
   - Method: `GetDC(NULL)`, a top-down 32-bpp DIB section, then one `BitBlt(SRCCOPY | CAPTUREBLT)` over `SM_XVIRTUALSCREEN…SM_CYVIRTUALSCREEN`.
   - Advantages: no persistent state; one call spans all monitors, including negative origins; available on every Windows edition and architecture.
   - Known risks: on HDR or advanced-colour displays GDI returns SDR (tone-mapped or clipped) pixels. `CAPTUREBLT` can make the cursor flicker on some systems. The cost grows with the desktop area.
2. **DXGI Desktop Duplication, cold** (device and duplication created per capture).
   - Method: per output, `D3D11CreateDevice` on the owning adapter, `IDXGIOutput1::DuplicateOutput`, `AcquireNextFrame`, staging copy and `Map`.
   - Advantages: GPU path; `DuplicateOutput1` can deliver FP16 for HDR.
   - Disadvantages: one duplication per output; the image must be composed into virtual-desktop coordinates and rotated outputs need rotating; outputs on different adapters need different devices; `ACCESS_LOST` must be handled; first-frame semantics (below).
3. **DXGI Desktop Duplication, warm** (duplication kept alive between captures). Same API as option 2, held open permanently. The latest image is always cached on the GPU.
4. **WGC, cold**: `IGraphicsCaptureItemInterop::CreateForMonitor` per monitor, a free-threaded frame pool and a session created per capture, then waiting for the first frame.
   - Advantages: modern supported API; supports cursor and border control (`IsCursorCaptureEnabled`, `IsBorderRequired` on newer builds).
   - Disadvantages: per-monitor items; possible yellow capture border on builds without `IsBorderRequired`; WinRT activation cost.
5. **WGC, warm**: a continuous capture session per monitor, with frames drained into a GPU cache.

## Measurements

The full method, environment, raw tables and blocked configurations are in [the benchmark](../benchmarks/2026-12-capture-api-spike.md).

The only hardware available was an x64 Hyper-V VM: Xeon 8370C, 32 GiB RAM, no GPU (Basic Render Driver / WARP). It had one 1272x634 monitor at 100 % scaling, and the session was interactive RDP with about 32 Hz DWM composition. Full virtual desktop into a CPU BGRA32 `byte[]`, warm N = 30, cold N = 10:

| Path | median ms | p95 ms | Correct image | Resident cost |
|---|---|---|---|---|
| GDI `BitBlt` on demand | **38.64** | **39.29** | yes (100.00 % identical to the reference pattern) | none |
| GDI, DC+DIB reused | 37.99 | 38.90 | yes | DIB kept |
| DXGI cold, first frame as delivered | 8.75 | 9.26 | **no**: first frame after `DuplicateOutput` had `LastPresentTime = 0`, 100 % black (11/11) | none |
| DXGI cold, wait for a real image | 37.32 | 37.83 | yes | none |
| DXGI warm | 0.86 to 1.95 | 1.40 to 2.16 | yes | live duplication; +7.0 MB WS; no measurable idle CPU on a static desktop; DWM +0.5 % of a CPU while the desktop changes |
| WGC cold | 41.26 | 43.79 | yes | none; first use in a process took 141 ms |
| WGC warm | 3.12 | 3.73 | yes | live session; about 4.7 % of a CPU in-process plus about 3 % in DWM **with a static desktop** (about 22 frames/s delivered) |

Other measured facts:

- **GDI cost against captured area:** the fit is about 32.75 ms fixed plus 7.08 ms per megapixel. The fixed part matches one DWM composition interval (31.2 ms) on this machine.
  - Reusing the DC/DIB saves about 0.65 ms.
  - Omitting `CAPTUREBLT` saved nothing measurable.
  - Forcing alpha = 255 costs 0.84 ms.
- **Cold DXGI waits about one composition for a real image:** the `AcquireNextFrame` phase was 28.3 ms, even on a static desktop. So cold DXGI is not faster than GDI on demand.
- **WGC cold phases:** frame pool and session creation 16 ms; first frame 12 to 15 ms.
- **Correctness:** every method that delivered an image was byte-identical on BGR to the synthetic reference and to GDI.
- **Protected content:** all three APIs blacked out `WDA_MONITOR` windows and omitted `WDA_EXCLUDEFROMCAPTURE` windows. None bypassed display affinity.

**Limitations of the evidence.** Absolute numbers come from a software-rendered RDP VM. The following were **not measured** and are listed as follow-up validation below:

- multi-monitor layouts, negative coordinates, mixed DPI;
- HDR, portrait outputs, DRM video, fullscreen-exclusive applications;
- a real GPU, hybrid GPUs;
- the ARM64 runtime (the spike only cross-compiles);
- a physical console, high-refresh displays;
- desktops larger than 0.8 MP.

Extrapolating the GDI fit (**derived, not measured**) gives about 47 ms for 1080p, about 91 ms for one 4K monitor and about 150 ms for two 4K monitors. Very large desktops are therefore the main risk for the 100 ms budget, and they must be measured on real hardware.

## Decision

1. **Primary path: GDI `BitBlt` on demand.** Keep the existing M1 implementation:
   - Use one `BitBlt(SRCCOPY | CAPTUREBLT)` over the whole virtual screen into a top-down 32-bpp DIB section, run in a per-monitor-v2 DPI-aware process.
   - Allocate the DC and DIB per capture and release them immediately; reuse saved under 1 ms, which does not justify holding about W×H×4 bytes.
   - Force alpha to 255.
   - Keep `CAPTUREBLT` so layered windows are included; it had no measured cost.

   GDI met the budget with margin on the measured configuration (p95 39.3 ms of 100 ms). It was pixel-exact, honours display affinity like the GPU APIs and keeps nothing alive between captures (no idle CPU, VRAM or working-set cost). It also handles every monitor, negative origin and DPI mix in one call with one coordinate system, and it is available on x64 and ARM64. Neither cold GPU path was faster: DXGI cold 37.3 ms once its empty first frame is handled correctly, WGC cold 41.3 ms. Both add per-output composition, rotation and multi-adapter complexity.

2. **Secondary path: DXGI Desktop Duplication, cold, per output.** Implement it behind the same `IScreenCaptureService` boundary, for use under the fallback conditions below:
   - Create the D3D11 device on the adapter that owns each output.
   - Discard frames whose `LastPresentTime` is 0 and keep calling `AcquireNextFrame` until a real image arrives. Bound the wait at 250 ms per output; release frames promptly.
   - Compose outputs at `DesktopCoordinates` relative to the virtual-screen origin, and rotate non-identity outputs.
   - On `DXGI_ERROR_ACCESS_LOST`, recreate once and then fail the capture.

3. **Tertiary path: WGC cold, per monitor.** Use it only when both GDI and DXGI fail:
   - Set `IsCursorCaptureEnabled = false`.
   - Set `IsBorderRequired = false` only where `ApiInformation` reports the property.
   - Bound the wait for the first frame, as for DXGI.

4. **No warm or continuous capture by default.**
   - WGC warm is rejected: its measured idle cost (about 4.7 % plus 3 % CPU on a static desktop) breaks the < 1 % idle-CPU target.
   - DXGI warm is the only justified latency optimisation: about 1 to 2 ms instead of about 38 ms, with no measurable idle CPU on a static desktop. It is *not* enabled now, for three reasons:
     - the on-demand path already fits the budget;
     - it holds two full-output GPU textures per monitor (about 66 MB of VRAM for one 4K monitor, derived);
     - it needs `ACCESS_LOST` recovery across desktop switches, UAC and mode changes, and its first frame is also empty until the desktop changes.

5. **HDR is not decided by this spike**, because no HDR display was available. Until it is validated in M3, GDI's SDR output is used on HDR displays and the limitation is documented. The candidate design for M3 is:
   - DXGI `IDXGIOutput5::DuplicateOutput1` with `DXGI_FORMAT_R16G16B16A16_FLOAT`, or a WGC FP16 frame pool, on outputs whose `IDXGIOutput6` colour space is HDR;
   - followed by explicit tone mapping to SDR BGRA32 using the output's SDR white level.

   M3 selects or rejects it based on side-by-side measurement against GDI.

## Fallback conditions

| Condition | Action |
|---|---|
| `GetDC(NULL)` returns null, `CreateDIBSection` fails or `BitBlt` returns FALSE | Retry the capture once with DXGI cold. If that fails, use WGC cold. If all fail, cancel the capture with a logged, actionable error. Never show a stale or partial frame. |
| DXGI `DuplicateOutput`/`AcquireNextFrame` returns `E_ACCESSDENIED`, `DXGI_ERROR_UNSUPPORTED`, `DXGI_ERROR_NOT_CURRENTLY_AVAILABLE` or `DXGI_ERROR_SESSION_DISCONNECTED`, or no real image arrives within the bounded wait | Use WGC cold for the affected monitors. |
| WGC unavailable (`GraphicsCaptureSession.IsSupported()` is false, item creation fails, or there is no first frame within the bounded wait) | Fail the capture. Do not fall back to an empty or black frame. |
| Output is HDR / advanced colour | GDI (SDR) until the M3 HDR validation selects the FP16 path above. |
| Secure desktop, lock screen or UAC prompt active | No capture is possible from the user session. Cancel safely. |
| Protected content (display affinity, DRM) | Accept black or omitted regions as returned by the API. Never attempt a workaround. |
| Measured hotkey-to-overlay p95 above 100 ms on a target configuration, with capture as the dominant share (expected first on large multi-4K desktops) | Re-evaluate an **opt-in** DXGI warm mode. Measure its idle CPU, VRAM and recovery behaviour on that hardware first, then amend this ADR. |

## Consequences

- Capture stays a simple, stateless Infrastructure service. Beam holds no capture resources while idle, which protects the idle CPU and memory targets.
- One coordinate system (the virtual screen, in physical pixels) feeds the overlay. Logical-coordinate mapping for mixed DPI stays in the overlay geometry layer, as ARCHITECTURE.md requires.
- Capture latency scales with the desktop area and, on this machine, includes about one composition interval. The DXGI and WGC fallbacks add code paths: per-output composition, rotation, multi-adapter and `ACCESS_LOST` handling. These paths need integration tests on an interactive session.
- HDR screenshots will look SDR or clipped until the M3 HDR path is validated. The product must not claim HDR fidelity before then.
- `tools/Beam.CaptureSpike` remains the reproducible benchmark. Re-run it on each new class of hardware and append the results to `docs/benchmarks/`.

## Follow-up validation

This ADR is accepted on the evidence available. Each item below must be measured on real hardware with the spike, and with the product's end-to-end hotkey-to-overlay benchmark. The decision must be revisited if any result contradicts it.

1. **Multi-monitor with negative coordinates** (secondary monitor left of or above the primary): GDI virtual-screen origin, DXGI and WGC per-output composition, seamless pixels across boundaries.
2. **Mixed DPI** (for example 100 % + 150 %, and 175 %/200 %): physical-pixel capture without virtualisation; overlay logical mapping.
3. **HDR / advanced colour**: GDI clipping and tone mapping against DXGI `DuplicateOutput1` FP16 and WGC FP16 plus tone mapping (M3).
4. **Portrait and rotated outputs**: GDI orientation; DXGI rotation handling.
5. **Protected content beyond display affinity**: DRM video playback (for example a browser using hardware DRM) and fullscreen-exclusive or independent-flip games. Expect black regions, not failures.
6. **ARM64 native runtime** on Windows 11 ARM64 hardware: all three paths, plus timings.
7. **Real GPUs**: integrated, discrete and hybrid (cross-adapter duplication, outputs on different adapters).
8. **Physical console session at 60–240 Hz**: GDI fixed cost against the composition interval, and cursor flicker with `CAPTUREBLT`.
9. **Large desktops** (single 4K, dual 4K, ultrawide): confirm or refute the derived about 91 ms and about 150 ms GDI extrapolation against the 100 ms budget.
10. **Desktop switches**: lock screen, UAC/secure desktop, display-mode changes and monitor hot-plug during and between captures (`ACCESS_LOST`, closed WGC items).
11. **Windows builds without `IsBorderRequired`**: whether the WGC border flashes during tertiary-path captures.
