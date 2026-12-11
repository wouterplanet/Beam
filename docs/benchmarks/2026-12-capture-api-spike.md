# Capture API spike (M1-02), 2026-12-11

This benchmark supports [ADR 0002: Screen capture API selection](../adr/0002-capture-api.md). It compares three ways to capture the whole virtual desktop as a frozen still into a CPU BGRA32 buffer, which is what Beam does at hotkey time before it shows the capture overlay:

- GDI `BitBlt`
- DXGI Desktop Duplication
- Windows.Graphics.Capture (WGC)

Every number below was measured by `tools/Beam.CaptureSpike` in a single run on the machine described here. Section "Raw tool output" is the tool's unedited report. Derived values, such as differences, percentages and extrapolations, are labelled **derived**. Captured pixels were never written to disk. The screen showed only a synthetic, non-sensitive test pattern drawn by the tool.

## How to reproduce

```powershell
dotnet build tools\Beam.CaptureSpike\Beam.CaptureSpike.csproj -c Release
dotnet run -c Release --project tools\Beam.CaptureSpike -- --warm 30 --cold 10 --activity-seconds 5 --out <report.md>
```

- The run took 62 s and exited with code 0.
- The raw report was generated at 2026-12-11 08:57:31 UTC.
- Options:
  - `--warm` sets N for steady-state variants (default 30).
  - `--cold` sets N for variants that create everything per capture (default 10).
  - `--activity-seconds` sets the length of each idle-cost window (default 2).
  - `--no-scene` captures the live desktop instead of the synthetic pattern. Avoid it on machines that show private content.
- The spike also compiles for ARM64: `dotnet build tools\Beam.CaptureSpike\Beam.CaptureSpike.csproj -c Release -r win-arm64 --self-contained false` exits 0 and produces a PE with machine type 0xAA64. It was **not run** on ARM64.

## Environment

| Item | Value |
|---|---|
| Date | 2026-12-11 |
| OS | Windows 11 Pro 25H2, build 26200.8037, x64 |
| Machine | Microsoft Corporation "Virtual Machine" (Hyper-V guest), no physical GPU |
| CPU | Intel Xeon Platinum 8370C @ 2.80 GHz, 4 cores / 8 logical processors (Win32_Processor), registry nominal clock 2793 MHz |
| RAM | 34,358,562,816 bytes (32 GiB) |
| GPU (Win32_VideoController) | Microsoft Hyper-V Video (driver 10.0.26100.1150, 1024x768, inactive); Microsoft Remote Display Adapter (driver 10.0.26100.7920, 1272x634, 32 Hz) |
| GPU (DXGI) | Three "Microsoft Basic Render Driver" adapters (0x1414:0x008C). Adapter #0 owns the only output, `\\.\DISPLAY17`. D3D11 runs on the WARP software rasteriser. |
| Display | 1 monitor, 1272x634 at (0,0), 100 % scaling (96 DPI), rotation Identity, SDR |
| Session | **Interactive RDP session** (`RDP-Tcp#0`, session id 2, `SM_REMOTESESSION=1`). The mouse cursor is rendered by the RDP client, not on the remote desktop. |
| Composition cadence | DWM composes at about 32 Hz: back-to-back `DwmFlush()` median 31.21 ms, `IDXGIOutput::WaitForVBlank` median 31.29 ms |
| Toolchain | .NET SDK 10.0.302, runtime .NET 10.0.10, Release build, `net10.0-windows10.0.19041.0`, Vortice.Direct3D11/DXGI 3.8.3, Windows SDK projections from the TFM (`Microsoft.Windows.SDK.NET.dll` file version 10.0.19041.55) |
| Process | x64, per-monitor-v2 DPI aware (app.manifest), MTA (`RoInitialize` returned S_FALSE because the runtime had already initialized MTA) |

> **The environment is not representative of user hardware.** There is no GPU, D3D runs on WARP, and the remote display adapter composes at 32 Hz. The absolute GPU-path numbers and the fixed costs that are synchronised to the composition rate will differ on physical machines. The relative behaviour (first-frame semantics, idle costs, correctness, protected-content handling) is the useful output of this run.

## Method

The tool shows a borderless, topmost, non-activating window over the whole virtual screen. It paints a deterministic BGRA pattern with `StretchDIBits`, in three bands:

- a gradient band;
- a 1-px checkerboard in eight colour bars, which detects any resampling or DPI virtualisation;
- a hash-noise band, which detects 1-px offsets or row-pitch errors.

The scene has three other elements:

- A 48x48 "ticker" square that changes colour when the harness wants a fresh desktop change. Each change waits for the paint and then for two `DwmFlush()` calls.
- A purple window with `SetWindowDisplayAffinity(WDA_MONITOR)`.
- A green window with `WDA_EXCLUDEFROMCAPTURE`.

Each variant runs one untimed first call (reported as "first call") and then N timed trials. Unless noted, the desktop changes before every trial. Timing covers the whole path into a managed `byte[]` of the full virtual desktop: API setup, wait, GPU copy, `Map` and the row copy that respects `RowPitch` and the output's virtual-desktop position.

1. **GDI**: `GetDC(NULL)`, `CreateCompatibleDC`, a top-down 32-bpp `CreateDIBSection`, then `BitBlt(SRCCOPY | CAPTUREBLT)` from `(SM_XVIRTUALSCREEN, SM_YVIRTUALSCREEN)` and `GdiFlush`. Variants:
   - resources allocated per capture;
   - desktop unchanged between captures;
   - without `CAPTUREBLT`;
   - memory DC and DIB reused;
   - captured area 1/4, 1/2 and full screen.
2. **DXGI Desktop Duplication**: `CreateDXGIFactory1`, one `D3D11CreateDevice` per adapter that owns an attached output, and `IDXGIOutput1::DuplicateOutput` per output. Then `AcquireNextFrame`, `CopyResource` to a staging texture, `Map`, and a row copy to `DesktopCoordinates`. Variants:
   - Cold, first frame used as-is: everything is created per capture and the first acquired frame is used.
   - Cold, wait for a real image: frames with `LastPresentTime == 0` are released and `AcquireNextFrame` is called again, up to 1000 ms. Run once on a static desktop and once while another thread repaints the ticker back-to-back.
   - Warm: the duplication is kept alive and every acquired frame is copied to a GPU cache texture. A capture calls `AcquireNextFrame(0)` and uses the cache when it returns `WAIT_TIMEOUT`. Measured with the desktop changed, the desktop unchanged, and after a burst of un-acquired updates.
3. **WGC**: `IGraphicsCaptureItemInterop::CreateForMonitor` per monitor and `Direct3D11CaptureFramePool.CreateFreeThreaded` (B8G8R8A8). Also `IsCursorCaptureEnabled = false`, and `IsBorderRequired = false` through `IGraphicsCaptureSession3`, guarded by `ApiInformation`. The tool waits for the first `FrameArrived`, then copies to staging, maps and reads back. Variants:
   - Cold: device, item, pool and session created per capture.
   - Cold with the D3D device kept.
   - Warm: continuous session; every frame is copied to a GPU cache and a capture reads the cache.

Correctness compares each variant's last frame with the painted pattern and with the GDI frame, on BGR channels. The ticker and the affinity windows are excluded from that comparison and analysed separately. "fresh ticker" checks that a frame shows the most recent ticker colour.

Idle cost is measured over 5 s windows while each capture technology is kept alive. CPU is read with `QueryProcessCycleTime`, for Beam's process and for the session's `dwm.exe`. Memory is read after an aggressive, compacting GC.

## Results summary

All values are in ms and are taken from the raw tables below. The fourth column shows whether the frame matched the pattern.

| Path | median | p95 | Correct frame? | Notes |
|---|---|---|---|---|
| GDI `BitBlt`, on-demand (per-capture DC/DIB) | **38.64** | 39.29 | yes, 100.00 % identical, 30/30 fresh | first call in process 42.38 |
| GDI, desktop unchanged since previous capture | 31.19 | 32.44 | yes | |
| GDI without `CAPTUREBLT` | 38.35 | 39.01 | yes | no measurable speed difference vs `CAPTUREBLT` |
| GDI, DC+DIB reused | 37.99 | 38.90 | yes | reuse saves about 0.65 ms (**derived**) |
| DXGI cold, first frame used as-is | 8.75 | 9.26 | **no: 100 % black, alpha 0, 0/10 fresh** | first frame after `DuplicateOutput` had `LastPresentTime = 0` in 11/11 captures |
| DXGI cold, wait for a real image, static desktop | **37.32** | 37.83 | yes, 10/10 fresh | `AcquireNextFrame` phase 28.30 ms, about one 31 ms composition interval; no timeouts |
| DXGI cold, wait for a real image, desktop animating | 31.27 | 32.68 | yes | |
| DXGI warm, desktop changed | **1.95** | 2.16 | yes, 30/30 fresh | one-time setup 8.18 ms |
| DXGI warm, desktop unchanged (`WAIT_TIMEOUT` → cache) | 0.86 | 1.40 | yes, 30/30 fresh | 31/31 cache hits |
| WGC cold, everything per capture | **41.26** | 43.79 | yes, 10/10 fresh | first call in process 141.06 (includes first WinRT activation and JIT); pool+session 15.95, first frame 11.93 |
| WGC cold, D3D device kept | 41.86 | 56.19 | yes | |
| WGC warm (continuous session) | **3.12** | 3.73 | yes, 30/30 fresh | one-time setup 101.61; desktop change → frame cached median 28.57, p95 51.48 |

GDI cost against captured area: 34.12 ms for 1/4 of the screen, 35.70 ms for 1/2 and 38.43 ms for the full screen. The tool's least-squares fit is **t ≈ 32.75 ms fixed + 7.08 ms per megapixel**. The fixed part matches the 31.2 ms composition interval, which suggests that GDI screen reads synchronise with DWM composition here.

**Derived, not measured:** extrapolating this VM's fit gives about 47 ms for one 1920x1080 desktop, about 91 ms for one 3840x2160 desktop and about 150 ms for two 4K monitors. Both coefficients come from a 32 Hz, software-rendered RDP session, so these figures only indicate risk. They must be re-measured on real hardware.

### Pixel correctness and protected content

- Every variant that delivered a real desktop image matched the synthetic pattern exactly: 100.00 % identical pixels, mean absolute difference 0, maximum difference 0. The ticker and affinity windows were excluded from this check.
  - Covered: GDI (all variants), DXGI cold after waiting for a real image, DXGI warm (all variants) and WGC (all variants).
  - Consequences: no DPI virtualisation, scaling, colour conversion or row-pitch error was detected. GDI, DXGI and WGC output are byte-identical on BGR for this SDR desktop.
- GDI frames had alpha = 255 for 100 % of pixels on this system. Forcing alpha = 255 for safety costs 0.84 ms median for 1272x634 with a scalar loop.
- `WDA_MONITOR` window: **black (100 %)** in every method.
- `WDA_EXCLUDEFROMCAPTURE` window: **omitted** in every method; the desktop beneath was captured (100 % pattern match).
- None of the three APIs bypassed display affinity, and the masking was identical across methods.
- DXGI reported `ProtectedContentMaskedOut` on every full-image frame (11/11 in both cold-wait variants). In the warm run only 1 of 33 acquired frames carried it: incremental frames where only the ticker changed did not set the flag.

### Cost of keeping a capture technology alive

CPU (5 s windows, one sample each):

| State | Static desktop: Beam process | Static desktop: dwm.exe | Changing desktop: Beam process | Changing desktop: dwm.exe |
|---|---|---|---|---|
| no capture resources (baseline) | 32.4 Mcycles | 96.2 | 138.0 | 402.8 |
| DXGI duplication alive, not polled | 36.1 | 90.3 | 66.9 | 466.7 |
| WGC session alive (frames drained into a GPU cache) | 688.6 | 521.6 | 928.3 | 898.4 |

**Derived** from these rows at 2793 MHz:

- **DXGI duplication alive:**
  - No measurable extra CPU in Beam's process.
  - No measurable extra DWM CPU on a static desktop.
  - About 16 % more DWM CPU while the desktop changed: +64 Mcycles ≈ +23 ms per 5 s ≈ 0.5 % of one logical CPU.
- **WGC session alive:**
  - Beam's process: +656 Mcycles static (≈ 4.7 % of one logical CPU) and +790 Mcycles changing (≈ 5.7 %).
  - DWM: +425 Mcycles static (≈ 3.0 %) and +496 Mcycles changing (≈ 3.5 %).
  - WGC delivered 21.6 frames/s **on a static desktop** and 26.2 frames/s while it changed. This may be specific to RDP or WARP, but it was measured here.

Memory (working set / private bytes, MB; **derived** differences between consecutive snapshots):

- DXGI warm alive (duplication, cache and staging texture, one 1272x634 output): +7.0 / +3.3 MB.
- WGC warm alive (session, 2-buffer pool, cache and staging): +3.9 / −0.7 MB.
  - The process local video memory counter (`IDXGIAdapter3::QueryVideoMemoryInfo`) reported 0.0 MB on Basic Render Driver.
  - On a real GPU, both warm designs hold at least two full-output textures per monitor: 2 × W × H × 4 bytes, for example about 66 MB of VRAM for one 4K output (**derived arithmetic**).
- GDI keeps nothing alive between captures. With DC and DIB reuse, the DIB (W × H × 4 bytes) stays resident.

## Observations

1. **GDI on-demand is correct and fits the budget here.** Median 38.6 ms and p95 39.3 ms for the full desktop, no persistent resources, and one call covers the whole virtual desktop. Reusing the DC/DIB, or dropping `CAPTUREBLT`, gave no meaningful speed-up (< 1 ms).
2. **The first DXGI frame after `DuplicateOutput` is not a desktop image in this environment.** It had `LastPresentTime = 0`, every pixel was black and alpha was 0, in 11 of 11 captures. A cold DXGI capture must discard such frames and wait. The real image arrived on the next composition, about 28 ms later, even on a static desktop. That makes cold DXGI (37.3 ms) no faster than GDI (38.6 ms).
3. **WGC cold is the slowest on-demand path** at 41.3 ms median. The cost is mostly frame-pool/session creation (about 16 ms) plus first-frame latency (about 12–15 ms). The first WGC capture in a process took 141 ms, which includes the first WinRT activation and JIT.
   - Cursor capture can be disabled.
   - `IsBorderRequired = false` returned S_OK for this unpackaged process on build 26200. Whether a border flashes on screen cannot be verified from pixels, because the border is never part of captured frames.
4. **Warm paths are about 12–45× faster than the on-demand paths, but they need a live capture object.**
   - DXGI warm takes 0.9–2.0 ms.
   - WGC warm takes 3.1 ms, but it burns about 5 % of a CPU in Beam plus about 3 % in DWM, even when the desktop is static.
   - DXGI warm needed no polling and had no measurable idle CPU cost. It keeps the last image correct because `AcquireNextFrame(0)` returns the accumulated latest image, or `WAIT_TIMEOUT` when nothing changed.
   - Like the cold path, the warm duplication's first frame had `LastPresentTime = 0`. Until the desktop changes, the cache would hold an empty image unless the warm setup also waits for a real image.
5. **Protected content is masked consistently by all three APIs,** so none of them is a bypass. Beam can show black regions as required.
6. **DPI:** with per-monitor-v2 awareness, all three APIs returned physical pixels at the monitor's 1272x634 bounds, with no scaling. Mixed-DPI behaviour is untested (see below).

## Blocked configurations (not measured locally)

The following could not be tested on this single-monitor, GPU-less RDP virtual machine. The ADR lists them as follow-up validation.

| Configuration | Status | Why |
|---|---|---|
| Multiple monitors | **BLOCKED** | only one monitor (`SM_CMONITORS = 1`) |
| Negative virtual-desktop coordinates | **BLOCKED** | virtual screen origin is (0,0). The code paths use `SM_XVIRTUALSCREEN`/`DesktopCoordinates`/monitor rects but were not exercised with negative values. |
| Mixed DPI / non-100 % scaling | **BLOCKED** | single 96-DPI monitor |
| HDR / advanced colour (GDI tone-mapping or clipping, FP16 duplication, WGC FP16 pools) | **BLOCKED** | SDR remote display; no HDR-capable output |
| Portrait / rotated outputs | **BLOCKED** | rotation Identity; DXGI images of rotated outputs need rotating, which the spike detects but does not implement |
| DRM / hardware-protected video, fullscreen exclusive or independent-flip games | **BLOCKED** | only `SetWindowDisplayAffinity` was tested |
| ARM64 runtime | **BLOCKED** | x64 VM; the spike compiles for win-arm64, but nothing ran |
| Real (discrete or integrated) GPU, hybrid-GPU laptops (cross-adapter duplication) | **BLOCKED** | Basic Render Driver / WARP only |
| Physical console session and high-refresh displays (60–240 Hz) | **BLOCKED** | RDP session composes at 32 Hz; cursor is client-side, so cursor inclusion and `CAPTUREBLT` cursor flicker could not be observed |
| Desktops larger than 0.8 MP (e.g. 4K, multi-4K) | **BLOCKED** | maximum available area 1272x634; only the extrapolation above |
| Secure desktop, UAC, lock screen, display-mode changes (DXGI `ACCESS_LOST`, WGC item closed) | **Not exercised** | `ACCESS_LOST` count was 0 during the run |
| Windows 10 / Windows 11 builds before `IsBorderRequired` (WGC border) | **BLOCKED** | only build 26200 available |

## Raw tool output

The following is the report written by `--out`, with its headings demoted by two levels.

### Beam capture API spike — raw results

Generated by `tools/Beam.CaptureSpike` at 2026-12-11 08:57:31 UTC. All numbers below were measured by this run; captured pixels were never written to disk.

#### Environment (as seen by the process)

| Item | Value |
|---|---|
| OS build | 26200.8037 (25H2) |
| OS / process architecture | X64 / X64 |
| .NET runtime | .NET 10.0.10 |
| CPU | Intel(R) Xeon(R) Platinum 8370C CPU @ 2.80GHz (8 logical processors) |
| Physical memory visible to GC | 32766.9 MB |
| Session | id 2, SM_REMOTESESSION=True, SESSIONNAME=RDP-Tcp#0 |
| DPI awareness | Per-monitor v2 (from app.manifest) |
| System DPI | 96 |
| RoInitialize(MTA) | 0x00000001 |
| Virtual screen (SM_*VIRTUALSCREEN) | (0,0)-(1272,634) 1272x634 |
| Monitors (SM_CMONITORS) | 1 |
| WGC | GraphicsCaptureSession.IsSupported()=True; IsBorderRequired present=True; IsCursorCaptureEnabled present=True |
| Composition cadence | back-to-back DwmFlush(): median 31.21 ms (min 13.49, max 31.59, N=20); IDXGIOutput::WaitForVBlank interval on \\.\DISPLAY17: median 31.29 ms (min 30.93, max 31.75, N=20) |
| Synthetic scene | shown over (0,0)-(1272,634) 1272x634; ticker (8,8)-(56,56) 48x48 |
| Trials | steady-state variants N=30, cold variants N=10, plus one untimed first call per variant |

##### Monitors (EnumDisplayMonitors, physical pixels)

| Device | Bounds | Work area | Primary | Effective DPI | Raw DPI |
|---|---|---|---|---|---|
| \\.\DISPLAY17 | (0,0)-(1272,634) 1272x634 | (0,0)-(1272,586) 1272x586 | True | 96x96 (100%) | 0x0 |

##### DXGI adapters and outputs

| Adapter | Vendor:Device | Software | Output | Device name | DesktopCoordinates | Attached | Rotation |
|---|---|---|---|---|---|---|---|
| #0 Microsoft Basic Render Driver | 0x1414:0x008C | True | 0 | \\.\DISPLAY17 | (0,0)-(1272,634) 1272x634 | True | Identity |
| #1 Microsoft Basic Render Driver | 0x1414:0x008C | False | -1 | (no outputs) | - | False | - |
| #2 Microsoft Basic Render Driver | 0x1414:0x008C | False | -1 | (no outputs) | - | False | - |

#### Capture latency: full virtual desktop into a managed BGRA32 byte[] (ms)

`first call` is the untimed warm-up call of each variant in this process (the GDI and DXGI/WGC first calls include JIT and first DLL loads); it is excluded from the statistics. `fresh ticker` counts frames whose ticker square shows the most recently painted colour.

| Method | Variant | OK/N | min | median | p95 | max | mean | first call | fresh ticker | notes |
|---|---|---|---|---|---|---|---|---|---|---|
| GDI BitBlt | on-demand, DC+DIB allocated per capture | 30/30 | 37.04 | 38.64 | 39.29 | 39.71 | 38.55 | 42.38 | 30/30 | SRCCOPY\|CAPTUREBLT, top-down 32bpp DIB |
| GDI BitBlt | on-demand, desktop unchanged since previous capture | 30/30 | 28.89 | 31.19 | 32.44 | 32.54 | 31.24 | 32.40 | 30/30 | as above, no repaint between captures |
| GDI BitBlt | on-demand, SRCCOPY without CAPTUREBLT | 30/30 | 37.38 | 38.35 | 39.01 | 39.54 | 38.29 | 38.38 | 30/30 | layered windows may be missing; cursor-flicker free |
| GDI BitBlt | memory DC+DIB reused | 30/30 | 37.07 | 37.99 | 38.90 | 40.40 | 38.04 | 40.20 | 30/30 | GetDC(NULL) per capture, DIB kept |
| DXGI Desktop Duplication | cold: factory+device+DuplicateOutput per capture, first frame used as-is | 10/10 | 8.48 | 8.75 | 9.26 | 9.54 | 8.79 | 22.14 | 0/10 | AcquireNextFrame timeout 500 ms; first frame after DuplicateOutput |
| DXGI Desktop Duplication | cold, wait for a real desktop image, static desktop | 10/10 | 36.86 | 37.32 | 37.83 | 37.85 | 37.38 | 38.05 | 10/10 | frames with LastPresentTime=0 released; AcquireNextFrame retried until 1000 ms |
| DXGI Desktop Duplication | cold, wait for a real desktop image, desktop animating | 10/10 | 29.80 | 31.27 | 32.68 | 33.18 | 31.29 | 30.61 | - | as above while the ticker repaints back-to-back on another thread (timeout 1000 ms) (6 ticker updates during the variant) |
| DXGI Desktop Duplication | warm, desktop changed before capture | 30/30 | 1.37 | 1.95 | 2.16 | 2.64 | 1.93 | 2.16 | 30/30 | AcquireNextFrame(0); new frame -> GPU cache -> staging |
| DXGI Desktop Duplication | warm, desktop unchanged | 30/30 | 0.79 | 0.86 | 1.40 | 1.48 | 0.98 | 1.25 | 30/30 | AcquireNextFrame(0) -> WAIT_TIMEOUT -> GPU cache -> staging (cache hits: 31/31) |
| DXGI Desktop Duplication | warm, first capture after ticking burst | 1/1 | 0.96 | 0.96 | 0.96 | 0.96 | 0.96 | 1.98 | 1/1 | AcquireNextFrame(0) after un-acquired updates |
| Windows.Graphics.Capture | cold: D3D device+item+pool+session per capture | 10/10 | 40.67 | 41.26 | 43.79 | 44.89 | 41.62 | 141.06 | 10/10 | CreateFreeThreaded(1 buffer); wait for first FrameArrived |
| Windows.Graphics.Capture | cold session, D3D device kept | 10/10 | 40.50 | 41.86 | 56.19 | 65.87 | 44.38 | 41.07 | 10/10 | item+pool+session per capture; device reused |
| Windows.Graphics.Capture | warm (continuous session), read GPU cache | 30/30 | 2.56 | 3.12 | 3.73 | 3.99 | 3.15 | 3.82 | 30/30 | every FrameArrived copied to a GPU cache; capture = cache -> staging -> CPU |

Forcing alpha=255 on a GDI frame (1272x634, scalar loop): median 0.84 ms, p95 0.98 ms (N=30).

GDI BitBlt on-demand cost versus captured area (top-left sub-rectangle of the virtual screen, DC+DIB allocated per capture):

| Area | Pixels | N | median ms | p95 ms |
|---|---|---|---|---|
| 1/4 of the virtual screen | 636x317 | 30 | 34.12 | 34.51 |
| 1/2 of the virtual screen | 899x448 | 30 | 35.70 | 36.32 |
| full virtual screen | 1272x634 | 30 | 38.43 | 39.48 |

Least-squares fit of the medians: t ≈ 32.75 ms fixed + 7.08 ms per megapixel.

DXGI warm one-time setup (factory+device+DuplicateOutput+first frame): 8.18 ms.

WGC warm one-time setup (device+item+pool+session+first frame): 101.61 ms on Microsoft Basic Render Driver (Hardware).

WGC warm: desktop change (ticker paint start) -> frame copied to cache: min 12.63, median 28.57, p95 51.48, max 60.30 ms (N=31).

DXGI frame statistics:

| Run | frames acquired | cache hits (WAIT_TIMEOUT) | first frames with LastPresentTime=0 | empty frames released while waiting | no image within timeout | ProtectedContentMaskedOut | ACCESS_LOST | rotated outputs |
|---|---|---|---|---|---|---|---|---|
| cold, first frame used as-is | 11 | 0 | 11 | 0 | 0 | 0 | 0 | 0 |
| cold, wait for image, static | 11 | 0 | 11 | 11 | 0 | 11 | 0 | 0 |
| cold, wait for image, animating | 11 | 0 | 11 | 11 | 0 | 11 | 0 | 0 |
| warm | 33 | 32 | 1 | 0 | 0 | 1 | 0 | 0 |

#### Phase breakdown of cold captures (ms per capture, summed over monitors)

**DXGI Desktop Duplication, cold (all objects created per capture), first frame accepted**

| Phase | N | median | p95 | max |
|---|---|---|---|---|
| factory+enum | 10 | 1.17 | 1.56 | 1.83 |
| D3D11CreateDevice | 10 | 2.54 | 2.68 | 2.71 |
| DuplicateOutput | 10 | 0.54 | 0.55 | 0.56 |
| AcquireNextFrame | 10 | 0.05 | 0.07 | 0.07 |
| copy+map+readback | 10 | 3.38 | 3.71 | 3.86 |

**DXGI Desktop Duplication, cold, waiting for LastPresentTime != 0 (static desktop)**

| Phase | N | median | p95 | max |
|---|---|---|---|---|
| factory+enum | 10 | 1.13 | 1.41 | 1.60 |
| D3D11CreateDevice | 10 | 2.41 | 2.68 | 2.73 |
| DuplicateOutput | 10 | 0.55 | 0.58 | 0.59 |
| AcquireNextFrame | 10 | 28.30 | 28.85 | 28.87 |
| copy+map+readback | 10 | 4.10 | 4.56 | 4.69 |

**DXGI Desktop Duplication, cold, waiting for LastPresentTime != 0 (desktop animating)**

| Phase | N | median | p95 | max |
|---|---|---|---|---|
| factory+enum | 10 | 0.87 | 1.23 | 1.39 |
| D3D11CreateDevice | 10 | 2.22 | 2.51 | 2.69 |
| DuplicateOutput | 10 | 0.56 | 0.63 | 0.64 |
| AcquireNextFrame | 10 | 22.67 | 23.70 | 23.80 |
| copy+map+readback | 10 | 4.11 | 4.85 | 5.21 |

**Windows.Graphics.Capture, cold (device + item + pool + session per capture)**

| Phase | N | median | p95 | max |
|---|---|---|---|---|
| D3D11 device + IDirect3DDevice | 10 | 2.54 | 2.82 | 2.97 |
| CreateForMonitor | 10 | 3.23 | 3.58 | 3.61 |
| FramePool+Session | 10 | 15.95 | 18.19 | 18.26 |
| StartCapture->FrameArrived | 10 | 11.93 | 14.05 | 14.22 |
| copy+map+readback | 10 | 4.22 | 5.15 | 5.35 |

**Windows.Graphics.Capture, cold session with a pre-created D3D device**

| Phase | N | median | p95 | max |
|---|---|---|---|---|
| CreateForMonitor | 10 | 3.27 | 4.80 | 4.92 |
| FramePool+Session | 10 | 16.08 | 24.00 | 24.23 |
| StartCapture->FrameArrived | 10 | 14.82 | 27.50 | 36.48 |
| copy+map+readback | 10 | 4.29 | 6.65 | 7.11 |

#### WGC first-frame latency per monitor (StartCapture -> FrameArrived, ms)

| Cold variant | N (monitor captures, incl. first call) | min | median | p95 | max |
|---|---|---|---|---|---|
| device per capture | 11 | 9.90 | 11.97 | 14.03 | 14.21 |
| device reused | 11 | 5.98 | 14.73 | 26.50 | 36.48 |

- Cursor: IsCursorCaptureEnabled=false ok (read back False)
- Border: put_IsBorderRequired(false) hr=0x00000000; get hr=0x00000000 value=0

#### Pixel correctness (last successful frame of each variant)

Excluded from comparison: the changing ticker square and the two display-affinity windows (analysed separately below). BGR channels compared; alpha ignored.

| Variant | vs synthetic pattern: identical % | within ±2 % | mean abs diff | max diff | vs GDI BitBlt (on-demand, DC+DIB allocated per capture): identical % | black % | alpha=255 % | alpha=0 % |
|---|---|---|---|---|---|---|---|---|
| GDI BitBlt — on-demand, DC+DIB allocated per capture | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| GDI BitBlt — on-demand, desktop unchanged since previous capture | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| GDI BitBlt — on-demand, SRCCOPY without CAPTUREBLT | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| GDI BitBlt — memory DC+DIB reused | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| DXGI Desktop Duplication — cold: factory+device+DuplicateOutput per capture, first frame used as-is | 15.31 | 15.31 | 108.82 | 255 | 15.31 | 100.00 | 0.00 | 100.00 |
| DXGI Desktop Duplication — cold, wait for a real desktop image, static desktop | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| DXGI Desktop Duplication — cold, wait for a real desktop image, desktop animating | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| DXGI Desktop Duplication — warm, desktop changed before capture | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| DXGI Desktop Duplication — warm, desktop unchanged | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| DXGI Desktop Duplication — warm, first capture after ticking burst | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| Windows.Graphics.Capture — cold: D3D device+item+pool+session per capture | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| Windows.Graphics.Capture — cold session, D3D device kept | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |
| Windows.Graphics.Capture — warm (continuous session), read GPU cache | 100.00 | 100.00 | 0.00 | 0 | 100.00 | 17.63 | 100.00 | 0.00 |

#### Protected content (SetWindowDisplayAffinity windows inside the scene)

- WDA_MONITOR window (purple #C83C8C) at (100,267)-(260,367) 160x100: SetWindowDisplayAffinity(0x1) ok, read back 0x1
- WDA_EXCLUDEFROMCAPTURE window (green #5AA028) at (1012,267)-(1172,367) 160x100: SetWindowDisplayAffinity(0x11) ok, read back 0x11

The pattern beneath both windows is the 1-px checkerboard band, so about 50 % of the pixels beneath are black: `black % = 100` means the window area was blacked out, `pattern beneath % = 100` means the window was omitted and the desktop beneath was captured, `window colour % = 100` means the window was captured normally.

| Variant | WDA_MONITOR: window colour % | black % | pattern beneath % | WDA_EXCLUDEFROMCAPTURE: window colour % | black % | pattern beneath % |
|---|---|---|---|---|---|---|
| GDI BitBlt — on-demand, DC+DIB allocated per capture | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| GDI BitBlt — on-demand, desktop unchanged since previous capture | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| GDI BitBlt — on-demand, SRCCOPY without CAPTUREBLT | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| GDI BitBlt — memory DC+DIB reused | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| DXGI Desktop Duplication — cold: factory+device+DuplicateOutput per capture, first frame used as-is | 0.0 | 100.0 | 50.0 | 0.0 | 100.0 | 50.0 |
| DXGI Desktop Duplication — cold, wait for a real desktop image, static desktop | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| DXGI Desktop Duplication — cold, wait for a real desktop image, desktop animating | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| DXGI Desktop Duplication — warm, desktop changed before capture | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| DXGI Desktop Duplication — warm, desktop unchanged | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| DXGI Desktop Duplication — warm, first capture after ticking burst | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| Windows.Graphics.Capture — cold: D3D device+item+pool+session per capture | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| Windows.Graphics.Capture — cold session, D3D device kept | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |
| Windows.Graphics.Capture — warm (continuous session), read GPU cache | 0.0 | 100.0 | 50.0 | 0.0 | 50.0 | 100.0 |

#### Process memory (after an aggressive, compacting full GC)

The managed heap includes the last frame of every variant (kept for the correctness analysis, 1272x634x4 bytes each). Compare `... alive` rows with the `before ...` row immediately preceding them.

| Checkpoint | Working set MB | Private bytes MB | Managed heap MB | Adapter local video memory (process) MB |
|---|---|---|---|---|
| startup (before scene) | 37.0 | 8.1 | 0.3 | - |
| scene shown, no capture resources | 43.8 | 11.0 | 3.4 | - |
| before GDI | 45.1 | 11.1 | 3.4 | - |
| GDI reuse: DC+DIB alive | 63.9 | 27.2 | 15.7 | - |
| after GDI | 61.2 | 24.3 | 15.7 | - |
| before DXGI cold | 61.2 | 24.2 | 15.7 | - |
| after DXGI cold | 78.3 | 38.9 | 24.9 | - |
| before DXGI warm setup | 78.3 | 39.0 | 24.9 | - |
| DXGI warm: duplication + cache + staging alive | 85.3 | 42.3 | 24.9 | 0.0 |
| after DXGI warm disposed | 91.2 | 52.0 | 34.2 | - |
| before WGC cold | 91.2 | 52.0 | 34.2 | - |
| after WGC cold | 106.5 | 60.4 | 40.4 | - |
| before WGC warm setup | 106.5 | 60.6 | 40.4 | - |
| WGC warm: sessions + cache + staging alive | 110.4 | 59.9 | 40.4 | 0.0 |
| after WGC warm disposed | 110.2 | 63.9 | 43.5 | - |
| end of run | 110.2 | 63.9 | 43.5 | - |

#### Cost of keeping capture alive (CPU time consumed during the window)

CPU is measured with `QueryProcessCycleTime` (all threads of the process; not tick-quantized). Approximate milliseconds divide cycles by the nominal clock from the registry (2793 MHz); with turbo/virtualization this is an approximation. Own-process CPU includes the synthetic scene's painting and runtime background work (JIT tiering, GC); compare rows against the `no capture resources alive` baseline.

| State | Desktop | Seconds | Ticker updates (per s) | Own process Mcycles (≈ CPU ms) | dwm.exe Mcycles (≈ CPU ms) | WGC frames delivered (per s) |
|---|---|---|---|---|---|---|
| no capture resources alive | static desktop | 5.02 | 0 (0.0) | 32.4 (≈ 11.6 ms) | 96.2 (≈ 34.5 ms) | - |
| no capture resources alive | desktop changing (ticker repainted back-to-back) | 5.00 | 80 (16.0) | 138.0 (≈ 49.4 ms) | 402.8 (≈ 144.2 ms) | - |
| DXGI duplication alive (not polled) | static desktop | 5.06 | 0 (0.0) | 36.1 (≈ 12.9 ms) | 90.3 (≈ 32.3 ms) | - |
| DXGI duplication alive (not polled) | desktop changing (ticker repainted back-to-back) | 5.06 | 81 (16.0) | 66.9 (≈ 24.0 ms) | 466.7 (≈ 167.1 ms) | - |
| WGC session alive (continuous) | static desktop | 5.05 | 0 (0.0) | 688.6 (≈ 246.5 ms) | 521.6 (≈ 186.8 ms) | 109 (21.6) |
| WGC session alive (continuous) | desktop changing (ticker repainted back-to-back) | 5.00 | 80 (16.0) | 928.3 (≈ 332.4 ms) | 898.4 (≈ 321.7 ms) | 131 (26.2) |

#### Errors

- None.
