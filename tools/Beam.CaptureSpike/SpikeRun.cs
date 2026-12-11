using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Beam.CaptureSpike;

/// <summary>Runs every capture variant, collects statistics and renders the markdown report.</summary>
internal sealed class SpikeRun(Options options, string dpiStatus, int roInitializeHr)
{
    private static readonly TimeSpan WgcFirstFrameTimeout = TimeSpan.FromSeconds(2);
    private const uint DxgiFirstImageTimeoutMs = 1000;

    private readonly List<VariantResult> _results = [];
    private readonly List<MemorySnapshot> _memory = [];
    private readonly List<ActivityResult> _activity = [];
    private readonly List<(string Name, PhaseTimer Timer)> _phases = [];
    private readonly List<string> _errors = [];
    private readonly DxgiFrameStats _dxgiColdStats = new();
    private readonly DxgiFrameStats _dxgiColdImageStats = new();
    private readonly DxgiFrameStats _dxgiColdAnimatedStats = new();
    private readonly DxgiFrameStats _dxgiWarmStats = new();
    private readonly List<(string Label, int Width, int Height, Summary? Stats)> _gdiScaling = [];
    private readonly WgcStats _wgcStats = new();
    private readonly WgcStats _wgcSharedStats = new();
    private readonly List<double> _wgcWarmArrivalMs = [];
    private readonly List<double> _alphaFixMs = [];
    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;
    private RECT _bounds;
    private List<MonitorDescription> _monitors = [];
    private List<DxgiOutputDescription> _dxgiOutputs = [];
    private SyntheticScene? _scene;
    private double? _dxgiWarmSetupMs;
    private double? _wgcWarmSetupMs;
    private string _wgcWarmAdapter = "-";
    private string _wgcSupport = "-";
    private string _cadence = "-";

    public string Execute()
    {
        _bounds = DesktopInfo.VirtualScreen();
        _monitors = DesktopInfo.Monitors();
        try
        {
            _dxgiOutputs = DxgiDuplicator.Enumerate();
        }
        catch (Exception ex)
        {
            _errors.Add($"DXGI enumeration failed: {Describe(ex)}");
        }

        try
        {
            _wgcSupport = $"GraphicsCaptureSession.IsSupported()={WgcCapturer.IsSupported()}; IsBorderRequired present={WgcCapturer.IsBorderRequiredPresent()}; IsCursorCaptureEnabled present={WgcCapturer.IsCursorCaptureEnabledPresent()}";
        }
        catch (Exception ex)
        {
            _wgcSupport = $"WGC support query failed: {Describe(ex)}";
        }

        _memory.Add(Analysis.Memory("startup (before scene)"));
        if (options.Scene)
        {
            try
            {
                _scene = SyntheticScene.Start(_bounds);
            }
            catch (Exception ex)
            {
                _errors.Add($"Synthetic scene failed: {Describe(ex)}; continuing with the live desktop.");
            }
        }

        try
        {
            _memory.Add(Analysis.Memory("scene shown, no capture resources"));
            MeasureCadence();
            var seconds = TimeSpan.FromSeconds(options.ActivitySeconds);
            _activity.Add(Analysis.MeasureActivity("no capture resources alive", _scene, seconds, ticking: false));
            _activity.Add(Analysis.MeasureActivity("no capture resources alive", _scene, seconds, ticking: true));

            RunGdi();
            RunDxgiCold();
            RunDxgiWarm(seconds);
            RunWgcCold();
            RunWgcWarm(seconds);
            RunAlphaFix();
            _memory.Add(Analysis.Memory("end of run"));
            return BuildReport();
        }
        finally
        {
            _scene?.Dispose();
        }
    }

    private static string Describe(Exception ex) => $"{ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}";

    /// <summary>Records how often DWM composes / the output signals vblank, which bounds frame-synchronised capture paths.</summary>
    private void MeasureCadence()
    {
        var parts = new List<string>();
        var flush = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            Native.DwmFlush();
            flush.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }

        var f = Summary.From(flush)!;
        parts.Add($"back-to-back DwmFlush(): median {Markdown.F(f.Median)} ms (min {Markdown.F(f.Min)}, max {Markdown.F(f.Max)}, N={f.Count})");
        try
        {
            using var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>();
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            {
                using (adapter)
                {
                    if (adapter.EnumOutputs(0, out var output).Failure)
                    {
                        continue;
                    }

                    using (output)
                    {
                        var vblank = new List<double>();
                        output.WaitForVBlank();
                        for (var i = 0; i < 20; i++)
                        {
                            var t0 = Stopwatch.GetTimestamp();
                            output.WaitForVBlank();
                            vblank.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                        }

                        var v = Summary.From(vblank)!;
                        parts.Add($"IDXGIOutput::WaitForVBlank interval on {output.Description.DeviceName}: median {Markdown.F(v.Median)} ms (min {Markdown.F(v.Min)}, max {Markdown.F(v.Max)}, N={v.Count})");
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            parts.Add($"WaitForVBlank failed: {Describe(ex)}");
        }

        _cadence = string.Join("; ", parts);
    }

    private VariantResult Measure(string method, string variant, string notes, int n, Func<CaptureFrame> capture, Action? beforeEach = null, PhaseTimer? phases = null, bool checkFreshness = true)
    {
        var r = new VariantResult(method, variant, notes);
        _results.Add(r);
        try
        {
            beforeEach?.Invoke();
            var t0 = Stopwatch.GetTimestamp();
            r.LastFrame = capture();
            r.FirstCallMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        catch (Exception ex)
        {
            r.Errors.Add($"first call: {Describe(ex)}");
        }

        phases?.DiscardTrial();
        for (var i = 0; i < n; i++)
        {
            r.Attempts++;
            try
            {
                beforeEach?.Invoke();
                var t0 = Stopwatch.GetTimestamp();
                var frame = capture();
                var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                r.Samples.Add(ms);
                phases?.CommitTrial();
                r.LastFrame = frame;
                if (_scene is not null && checkFreshness)
                {
                    r.FreshnessChecked++;
                    if (!Analysis.TickerIsFresh(frame, _scene))
                    {
                        r.StaleFrames++;
                    }
                }
            }
            catch (Exception ex)
            {
                phases?.DiscardTrial();
                if (r.Errors.Count < 5)
                {
                    r.Errors.Add($"trial {i + 1}: {Describe(ex)}");
                }
            }
        }

        Console.Error.WriteLine($"  {method} / {variant}: {r.Samples.Count}/{r.Attempts} ok");
        return r;
    }

    private void RunGdi()
    {
        Console.Error.WriteLine("GDI...");
        _memory.Add(Analysis.Memory("before GDI"));
        Measure("GDI BitBlt", "on-demand, DC+DIB allocated per capture", "SRCCOPY|CAPTUREBLT, top-down 32bpp DIB", options.Warm, () => GdiCapturer.CaptureFresh(_bounds), Tick);
        Measure("GDI BitBlt", "on-demand, desktop unchanged since previous capture", "as above, no repaint between captures", options.Warm, () => GdiCapturer.CaptureFresh(_bounds));
        Measure("GDI BitBlt", "on-demand, SRCCOPY without CAPTUREBLT", "layered windows may be missing; cursor-flicker free", options.Warm, () => GdiCapturer.CaptureFresh(_bounds, captureBlt: false), Tick);
        using (var gdi = new GdiCapturer())
        {
            Measure("GDI BitBlt", "memory DC+DIB reused", "GetDC(NULL) per capture, DIB kept", options.Warm, () => gdi.CaptureReuse(_bounds), Tick);
            _memory.Add(Analysis.Memory("GDI reuse: DC+DIB alive"));
        }

        // Cost versus captured area (on-demand path), to estimate cost per megapixel for larger desktops.
        foreach (var (label, fraction) in new[] { ("1/4 of the virtual screen", 0.5), ("1/2 of the virtual screen", Math.Sqrt(0.5)), ("full virtual screen", 1.0) })
        {
            var w = Math.Max(1, (int)Math.Round(_bounds.Width * fraction));
            var h = Math.Max(1, (int)Math.Round(_bounds.Height * fraction));
            var rect = new RECT(_bounds.Left, _bounds.Top, _bounds.Left + w, _bounds.Top + h);
            var samples = new List<double>();
            try
            {
                GdiCapturer.CaptureFresh(rect);
                for (var i = 0; i < options.Warm; i++)
                {
                    Tick();
                    var t0 = Stopwatch.GetTimestamp();
                    GdiCapturer.CaptureFresh(rect);
                    samples.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
            }
            catch (Exception ex)
            {
                _errors.Add($"GDI area scaling ({label}) failed: {Describe(ex)}");
            }

            _gdiScaling.Add((label, w, h, Summary.From(samples)));
        }

        _memory.Add(Analysis.Memory("after GDI"));
    }

    private void RunDxgiCold()
    {
        Console.Error.WriteLine("DXGI cold...");
        _memory.Add(Analysis.Memory("before DXGI cold"));
        var phases = new PhaseTimer();
        _phases.Add(("DXGI Desktop Duplication, cold (all objects created per capture), first frame accepted", phases));
        Measure(
            "DXGI Desktop Duplication",
            "cold: factory+device+DuplicateOutput per capture, first frame used as-is",
            "AcquireNextFrame timeout 500 ms; first frame after DuplicateOutput",
            options.Cold,
            () =>
            {
                using var dup = DxgiDuplicator.Create(keepCache: false, phases);
                return dup.Capture("DXGI cold", _bounds, 500, phases, _dxgiColdStats);
            },
            Tick,
            phases);

        var imagePhases = new PhaseTimer();
        _phases.Add(("DXGI Desktop Duplication, cold, waiting for LastPresentTime != 0 (static desktop)", imagePhases));
        Measure(
            "DXGI Desktop Duplication",
            "cold, wait for a real desktop image, static desktop",
            $"frames with LastPresentTime=0 released; AcquireNextFrame retried until {DxgiFirstImageTimeoutMs} ms",
            options.Cold,
            () =>
            {
                using var dup = DxgiDuplicator.Create(keepCache: false, imagePhases);
                return dup.Capture("DXGI cold image", _bounds, DxgiFirstImageTimeoutMs, imagePhases, _dxgiColdImageStats, requireImage: true);
            },
            Tick,
            imagePhases);

        if (_scene is not null)
        {
            var animatedPhases = new PhaseTimer();
            _phases.Add(("DXGI Desktop Duplication, cold, waiting for LastPresentTime != 0 (desktop animating)", animatedPhases));
            using var animation = new BackgroundTicker(_scene);
            var animated = Measure(
                "DXGI Desktop Duplication",
                "cold, wait for a real desktop image, desktop animating",
                $"as above while the ticker repaints back-to-back on another thread (timeout {DxgiFirstImageTimeoutMs} ms)",
                options.Cold,
                () =>
                {
                    using var dup = DxgiDuplicator.Create(keepCache: false, animatedPhases);
                    return dup.Capture("DXGI cold image animated", _bounds, DxgiFirstImageTimeoutMs, animatedPhases, _dxgiColdAnimatedStats, requireImage: true);
                },
                null,
                animatedPhases,
                checkFreshness: false);
            animated.Notes += $" ({animation.Stop()} ticker updates during the variant)";
        }

        _memory.Add(Analysis.Memory("after DXGI cold"));
    }

    private void RunDxgiWarm(TimeSpan activitySeconds)
    {
        Console.Error.WriteLine("DXGI warm...");
        _memory.Add(Analysis.Memory("before DXGI warm setup"));
        DxgiDuplicator? dup = null;
        try
        {
            var t0 = Stopwatch.GetTimestamp();
            dup = DxgiDuplicator.Create(keepCache: true, phases: null);
            dup.Capture("DXGI warm prime", _bounds, 500, null, _dxgiWarmStats);
            _dxgiWarmSetupMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            _memory.Add(Analysis.Memory("DXGI warm: duplication + cache + staging alive", dup.QueryVideoMemory().Local));

            var warm = dup;
            Measure("DXGI Desktop Duplication", "warm, desktop changed before capture", "AcquireNextFrame(0); new frame -> GPU cache -> staging", options.Warm, () => warm.Capture("DXGI warm", _bounds, 0, null, _dxgiWarmStats), Tick);
            var hitsBefore = _dxgiWarmStats.CacheHits;
            var unchanged = Measure("DXGI Desktop Duplication", "warm, desktop unchanged", "AcquireNextFrame(0) -> WAIT_TIMEOUT -> GPU cache -> staging", options.Warm, () => warm.Capture("DXGI warm", _bounds, 0, null, _dxgiWarmStats));
            unchanged.Notes += $" (cache hits: {_dxgiWarmStats.CacheHits - hitsBefore}/{unchanged.Attempts + 1})";

            _activity.Add(Analysis.MeasureActivity("DXGI duplication alive (not polled)", _scene, activitySeconds, ticking: false));
            _activity.Add(Analysis.MeasureActivity("DXGI duplication alive (not polled)", _scene, activitySeconds, ticking: true));

            // After a burst of un-acquired updates the next AcquireNextFrame must return the latest image.
            Measure("DXGI Desktop Duplication", "warm, first capture after ticking burst", "AcquireNextFrame(0) after un-acquired updates", 1, () => warm.Capture("DXGI warm", _bounds, 0, null, _dxgiWarmStats));
        }
        catch (Exception ex)
        {
            _errors.Add($"DXGI warm failed: {Describe(ex)}");
        }
        finally
        {
            dup?.Dispose();
        }

        _memory.Add(Analysis.Memory("after DXGI warm disposed"));
    }

    private void RunWgcCold()
    {
        Console.Error.WriteLine("WGC cold...");
        _memory.Add(Analysis.Memory("before WGC cold"));
        var phases = new PhaseTimer();
        _phases.Add(("Windows.Graphics.Capture, cold (device + item + pool + session per capture)", phases));
        Measure(
            "Windows.Graphics.Capture",
            "cold: D3D device+item+pool+session per capture",
            "CreateFreeThreaded(1 buffer); wait for first FrameArrived",
            options.Cold,
            () => WgcCapturer.CaptureCold("WGC cold", _bounds, _monitors, null, phases, _wgcStats, WgcFirstFrameTimeout),
            Tick,
            phases);

        WgcDevice? shared = null;
        try
        {
            shared = WgcDevice.Create();
            var device = shared;
            var sharedPhases = new PhaseTimer();
            _phases.Add(("Windows.Graphics.Capture, cold session with a pre-created D3D device", sharedPhases));
            Measure(
                "Windows.Graphics.Capture",
                "cold session, D3D device kept",
                "item+pool+session per capture; device reused",
                options.Cold,
                () => WgcCapturer.CaptureCold("WGC cold (shared device)", _bounds, _monitors, device, sharedPhases, _wgcSharedStats, WgcFirstFrameTimeout),
                Tick,
                sharedPhases);
        }
        catch (Exception ex)
        {
            _errors.Add($"WGC shared-device run failed: {Describe(ex)}");
        }
        finally
        {
            shared?.Dispose();
        }

        _memory.Add(Analysis.Memory("after WGC cold"));
    }

    private void RunWgcWarm(TimeSpan activitySeconds)
    {
        Console.Error.WriteLine("WGC warm...");
        _memory.Add(Analysis.Memory("before WGC warm setup"));
        WgcDevice? device = null;
        WgcWarmSession? session = null;
        try
        {
            var t0 = Stopwatch.GetTimestamp();
            device = WgcDevice.Create();
            _wgcWarmAdapter = device.AdapterName;
            session = new WgcWarmSession(device, _monitors, new WgcStats());
            if (!session.WaitForFrames(0, WgcFirstFrameTimeout))
            {
                throw new TimeoutException("WGC warm session produced no frame.");
            }

            _wgcWarmSetupMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            _memory.Add(Analysis.Memory("WGC warm: sessions + cache + staging alive", device.QueryLocalVideoMemory()));

            var warm = session;
            Measure(
                "Windows.Graphics.Capture",
                "warm (continuous session), read GPU cache",
                "every FrameArrived copied to a GPU cache; capture = cache -> staging -> CPU",
                options.Warm,
                () => warm.Capture("WGC warm", _bounds),
                () =>
                {
                    var before = warm.FrameCount;
                    var tickStart = Stopwatch.GetTimestamp();
                    _scene?.Tick();
                    if (_scene is not null && warm.WaitForFrames(before, TimeSpan.FromSeconds(1)))
                    {
                        _wgcWarmArrivalMs.Add(Math.Max(0, Stopwatch.GetElapsedTime(tickStart, warm.LastArrivalTimestamp).TotalMilliseconds));
                    }
                });

            _activity.Add(Analysis.MeasureActivity("WGC session alive (continuous)", _scene, activitySeconds, ticking: false, () => warm.FrameCount));
            _activity.Add(Analysis.MeasureActivity("WGC session alive (continuous)", _scene, activitySeconds, ticking: true, () => warm.FrameCount));
            if (session.Errors > 0)
            {
                _errors.Add($"WGC warm FrameArrived handler errors: {session.Errors}");
            }
        }
        catch (Exception ex)
        {
            _errors.Add($"WGC warm failed: {Describe(ex)}");
        }
        finally
        {
            session?.Dispose();
            device?.Dispose();
        }

        _memory.Add(Analysis.Memory("after WGC warm disposed"));
    }

    private void RunAlphaFix()
    {
        var gdi = _results.FirstOrDefault(r => r.Method == "GDI BitBlt" && r.LastFrame is not null)?.LastFrame;
        if (gdi is null)
        {
            return;
        }

        var copy = (byte[])gdi.Pixels.Clone();
        for (var i = 0; i < options.Warm; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            var pixels = MemoryMarshal.Cast<byte, uint>(copy.AsSpan());
            for (var p = 0; p < pixels.Length; p++)
            {
                pixels[p] |= 0xFF000000u;
            }

            _alphaFixMs.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
    }

    private void Tick() => _scene?.Tick();

    private string BuildReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Beam capture API spike — raw results").AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Generated by `tools/Beam.CaptureSpike` at {_started:yyyy-MM-dd HH:mm:ss} UTC. All numbers below were measured by this run; captured pixels were never written to disk.").AppendLine();

        AppendEnvironment(sb);
        AppendTimings(sb);
        AppendPhases(sb);
        AppendFirstFrame(sb);
        AppendCorrectness(sb);
        AppendProtected(sb);
        AppendMemory(sb);
        AppendActivity(sb);

        sb.AppendLine("## Errors").AppendLine();
        var any = false;
        foreach (var e in _errors)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- {e}");
            any = true;
        }

        foreach (var r in _results.Where(r => r.Errors.Count > 0))
        {
            foreach (var e in r.Errors)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {r.Method} / {r.Variant}: {e}");
                any = true;
            }
        }

        if (!any)
        {
            sb.AppendLine("- None.");
        }

        return sb.ToString();
    }

    private void AppendEnvironment(StringBuilder sb)
    {
        sb.AppendLine("## Environment (as seen by the process)").AppendLine();
        Native.ProcessIdToSessionId((uint)Environment.ProcessId, out var sessionId);
        var remote = Native.GetSystemMetrics(Native.SM_REMOTESESSION) != 0;
        var cpu = "?";
        var build = Environment.OSVersion.Version.ToString();
        using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            cpu = (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "?";
        }

        using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
        {
            if (key is not null)
            {
                build = $"{key.GetValue("CurrentBuild")}.{key.GetValue("UBR")} ({key.GetValue("DisplayVersion")})";
            }
        }

        var gcInfo = GC.GetGCMemoryInfo();
        var rows = new List<string[]>
        {
            new[] { "OS build", build },
            new[] { "OS / process architecture", $"{RuntimeInformation.OSArchitecture} / {RuntimeInformation.ProcessArchitecture}" },
            new[] { ".NET runtime", RuntimeInformation.FrameworkDescription },
            new[] { "CPU", $"{cpu} ({Environment.ProcessorCount} logical processors)" },
            new[] { "Physical memory visible to GC", $"{Markdown.Mb(gcInfo.TotalAvailableMemoryBytes)} MB" },
            new[] { "Session", $"id {sessionId}, SM_REMOTESESSION={remote}, SESSIONNAME={Environment.GetEnvironmentVariable("SESSIONNAME") ?? "?"}" },
            new[] { "DPI awareness", dpiStatus },
            new[] { "System DPI", Native.GetDpiForSystem().ToString(CultureInfo.InvariantCulture) },
            new[] { "RoInitialize(MTA)", $"0x{roInitializeHr:X8}" },
            new[] { "Virtual screen (SM_*VIRTUALSCREEN)", _bounds.ToString() },
            new[] { "Monitors (SM_CMONITORS)", Native.GetSystemMetrics(Native.SM_CMONITORS).ToString(CultureInfo.InvariantCulture) },
            new[] { "WGC", _wgcSupport },
            new[] { "Composition cadence", _cadence },
            new[] { "Synthetic scene", _scene is null ? "not shown (live desktop captured)" : $"shown over {_scene.Bounds}; ticker {_scene.TickerRect}" },
            new[] { "Trials", $"steady-state variants N={options.Warm}, cold variants N={options.Cold}, plus one untimed first call per variant" },
        };
        Markdown.Table(sb, ["Item", "Value"], rows);

        sb.AppendLine("### Monitors (EnumDisplayMonitors, physical pixels)").AppendLine();
        Markdown.Table(
            sb,
            ["Device", "Bounds", "Work area", "Primary", "Effective DPI", "Raw DPI"],
            _monitors.Select(m => new[]
            {
                m.DeviceName, m.Bounds.ToString(), m.WorkArea.ToString(), m.Primary.ToString(),
                $"{m.EffectiveDpiX}x{m.EffectiveDpiY} ({m.EffectiveDpiX * 100 / 96}%)", $"{m.RawDpiX}x{m.RawDpiY}",
            }));

        sb.AppendLine("### DXGI adapters and outputs").AppendLine();
        Markdown.Table(
            sb,
            ["Adapter", "Vendor:Device", "Software", "Output", "Device name", "DesktopCoordinates", "Attached", "Rotation"],
            _dxgiOutputs.Select(o => new[]
            {
                $"#{o.AdapterIndex} {o.AdapterName}", $"0x{o.VendorId:X4}:0x{o.DeviceId:X4}", o.SoftwareAdapter.ToString(),
                o.OutputIndex.ToString(CultureInfo.InvariantCulture), o.DeviceName, o.OutputIndex < 0 ? "-" : o.Desktop.ToString(), o.AttachedToDesktop.ToString(), o.Rotation,
            }));
    }

    private void AppendTimings(StringBuilder sb)
    {
        sb.AppendLine("## Capture latency: full virtual desktop into a managed BGRA32 byte[] (ms)").AppendLine();
        sb.AppendLine("`first call` is the untimed warm-up call of each variant in this process (the GDI and DXGI/WGC first calls include JIT and first DLL loads); it is excluded from the statistics. `fresh ticker` counts frames whose ticker square shows the most recently painted colour.").AppendLine();
        Markdown.Table(
            sb,
            ["Method", "Variant", "OK/N", "min", "median", "p95", "max", "mean", "first call", "fresh ticker", "notes"],
            _results.Select(r =>
            {
                var s = Summary.From(r.Samples);
                return new[]
                {
                    r.Method, r.Variant, $"{r.Samples.Count}/{r.Attempts}",
                    s is null ? "-" : Markdown.F(s.Min), s is null ? "-" : Markdown.F(s.Median), s is null ? "-" : Markdown.F(s.P95),
                    s is null ? "-" : Markdown.F(s.Max), s is null ? "-" : Markdown.F(s.Mean),
                    r.FirstCallMs is null ? "failed" : Markdown.F(r.FirstCallMs.Value),
                    r.FreshnessChecked == 0 ? "-" : $"{r.FreshnessChecked - r.StaleFrames}/{r.FreshnessChecked}",
                    r.Notes,
                };
            }));

        if (_alphaFixMs.Count > 0)
        {
            var a = Summary.From(_alphaFixMs)!;
            sb.AppendLine(CultureInfo.InvariantCulture, $"Forcing alpha=255 on a GDI frame ({_bounds.Width}x{_bounds.Height}, scalar loop): median {Markdown.F(a.Median)} ms, p95 {Markdown.F(a.P95)} ms (N={a.Count}).").AppendLine();
        }

        if (_gdiScaling.Count > 0)
        {
            sb.AppendLine("GDI BitBlt on-demand cost versus captured area (top-left sub-rectangle of the virtual screen, DC+DIB allocated per capture):").AppendLine();
            Markdown.Table(
                sb,
                ["Area", "Pixels", "N", "median ms", "p95 ms"],
                _gdiScaling.Select(g => g.Stats is null
                    ? new[] { g.Label, $"{g.Width}x{g.Height}", "0", "-", "-" }
                    : new[] { g.Label, $"{g.Width}x{g.Height}", g.Stats.Count.ToString(CultureInfo.InvariantCulture), Markdown.F(g.Stats.Median), Markdown.F(g.Stats.P95) }));
            var points = _gdiScaling.Where(g => g.Stats is not null).Select(g => (X: g.Width * (double)g.Height / 1_000_000.0, Y: g.Stats!.Median)).ToList();
            if (points.Count >= 2)
            {
                var mx = points.Average(p => p.X);
                var my = points.Average(p => p.Y);
                var slope = points.Sum(p => (p.X - mx) * (p.Y - my)) / points.Sum(p => (p.X - mx) * (p.X - mx));
                var intercept = my - (slope * mx);
                sb.AppendLine(CultureInfo.InvariantCulture, $"Least-squares fit of the medians: t ≈ {Markdown.F(intercept)} ms fixed + {Markdown.F(slope)} ms per megapixel.").AppendLine();
            }
        }

        if (_dxgiWarmSetupMs is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"DXGI warm one-time setup (factory+device+DuplicateOutput+first frame): {Markdown.F(_dxgiWarmSetupMs.Value)} ms.").AppendLine();
        }

        if (_wgcWarmSetupMs is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"WGC warm one-time setup (device+item+pool+session+first frame): {Markdown.F(_wgcWarmSetupMs.Value)} ms on {_wgcWarmAdapter}.").AppendLine();
        }

        var arrival = Summary.From(_wgcWarmArrivalMs);
        if (arrival is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"WGC warm: desktop change (ticker paint start) -> frame copied to cache: min {Markdown.F(arrival.Min)}, median {Markdown.F(arrival.Median)}, p95 {Markdown.F(arrival.P95)}, max {Markdown.F(arrival.Max)} ms (N={arrival.Count}).").AppendLine();
        }

        sb.AppendLine("DXGI frame statistics:").AppendLine();
        Markdown.Table(
            sb,
            ["Run", "frames acquired", "cache hits (WAIT_TIMEOUT)", "first frames with LastPresentTime=0", "empty frames released while waiting", "no image within timeout", "ProtectedContentMaskedOut", "ACCESS_LOST", "rotated outputs"],
            new[] { ("cold, first frame used as-is", _dxgiColdStats), ("cold, wait for image, static", _dxgiColdImageStats), ("cold, wait for image, animating", _dxgiColdAnimatedStats), ("warm", _dxgiWarmStats) }.Select(x => new[]
            {
                x.Item1, x.Item2.FramesAcquired.ToString(CultureInfo.InvariantCulture), x.Item2.CacheHits.ToString(CultureInfo.InvariantCulture),
                x.Item2.FirstFramesWithZeroPresentTime.ToString(CultureInfo.InvariantCulture), x.Item2.EmptyFramesSkipped.ToString(CultureInfo.InvariantCulture),
                x.Item2.FirstImageTimeouts.ToString(CultureInfo.InvariantCulture), x.Item2.ProtectedContentMaskedOut.ToString(CultureInfo.InvariantCulture),
                x.Item2.AccessLost.ToString(CultureInfo.InvariantCulture), x.Item2.RotatedOutputs.ToString(CultureInfo.InvariantCulture),
            }));
    }

    private void AppendPhases(StringBuilder sb)
    {
        sb.AppendLine("## Phase breakdown of cold captures (ms per capture, summed over monitors)").AppendLine();
        foreach (var (name, timer) in _phases)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"**{name}**").AppendLine();
            Markdown.Table(
                sb,
                ["Phase", "N", "median", "p95", "max"],
                timer.Order.Select(p =>
                {
                    var s = Summary.From(timer.Samples[p]);
                    return s is null
                        ? new[] { p, "0", "-", "-", "-" }
                        : new[] { p, s.Count.ToString(CultureInfo.InvariantCulture), Markdown.F(s.Median), Markdown.F(s.P95), Markdown.F(s.Max) };
                }));
        }
    }

    private void AppendFirstFrame(StringBuilder sb)
    {
        sb.AppendLine("## WGC first-frame latency per monitor (StartCapture -> FrameArrived, ms)").AppendLine();
        var rows = new List<string[]>();
        foreach (var (label, stats) in new[] { ("device per capture", _wgcStats), ("device reused", _wgcSharedStats) })
        {
            var s = Summary.From(stats.FirstFrameLatencyMs);
            rows.Add(s is null
                ? [label, "0", "-", "-", "-", "-"]
                : [label, s.Count.ToString(CultureInfo.InvariantCulture), Markdown.F(s.Min), Markdown.F(s.Median), Markdown.F(s.P95), Markdown.F(s.Max)]);
        }

        Markdown.Table(sb, ["Cold variant", "N (monitor captures, incl. first call)", "min", "median", "p95", "max"], rows);
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Cursor: {_wgcStats.CursorResult}").AppendLine(CultureInfo.InvariantCulture, $"- Border: {_wgcStats.BorderResult}").AppendLine();
    }

    private void AppendCorrectness(StringBuilder sb)
    {
        sb.AppendLine("## Pixel correctness (last successful frame of each variant)").AppendLine();
        var frames = _results.Where(r => r.LastFrame is not null).ToList();
        if (frames.Count == 0)
        {
            sb.AppendLine("No frames captured.").AppendLine();
            return;
        }

        var exclude = new List<RECT>();
        if (_scene is not null)
        {
            exclude.Add(_scene.TickerRect);
            exclude.Add(_scene.MonitorAffinityRect);
            exclude.Add(_scene.ExcludeAffinityRect);
            sb.AppendLine("Excluded from comparison: the changing ticker square and the two display-affinity windows (analysed separately below). BGR channels compared; alpha ignored.").AppendLine();
        }

        var reference = frames[0];
        Markdown.Table(
            sb,
            ["Variant", "vs synthetic pattern: identical %", "within ±2 %", "mean abs diff", "max diff", $"vs {reference.Method} ({reference.Variant}): identical %", "black %", "alpha=255 %", "alpha=0 %"],
            frames.Select(r =>
            {
                var f = r.LastFrame!;
                var vsPattern = _scene is not null ? Analysis.Compare(f.Pixels, _scene.Pattern, f.Bounds, exclude) : null;
                var vsRef = Analysis.Compare(f.Pixels, reference.LastFrame!.Pixels, f.Bounds, exclude);
                var (a255, a0) = Analysis.AlphaStats(f);
                return new[]
                {
                    $"{r.Method} — {r.Variant}",
                    vsPattern is null ? "-" : Markdown.F(vsPattern.IdenticalPct),
                    vsPattern is null ? "-" : Markdown.F(vsPattern.Within2Pct),
                    vsPattern is null ? "-" : Markdown.F(vsPattern.MeanAbsDiff),
                    vsPattern is null ? "-" : vsPattern.MaxChannelDiff.ToString(CultureInfo.InvariantCulture),
                    Markdown.F(vsRef.IdenticalPct),
                    Markdown.F(Analysis.BlackPct(f)),
                    Markdown.F(a255),
                    Markdown.F(a0),
                };
            }));
    }

    private void AppendProtected(StringBuilder sb)
    {
        sb.AppendLine("## Protected content (SetWindowDisplayAffinity windows inside the scene)").AppendLine();
        if (_scene is null)
        {
            sb.AppendLine("Scene not shown; not tested.").AppendLine();
            return;
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"- WDA_MONITOR window (purple #C83C8C) at {_scene.MonitorAffinityRect}: {_scene.MonitorAffinityStatus}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- WDA_EXCLUDEFROMCAPTURE window (green #5AA028) at {_scene.ExcludeAffinityRect}: {_scene.ExcludeAffinityStatus}").AppendLine();
        sb.AppendLine("The pattern beneath both windows is the 1-px checkerboard band, so about 50 % of the pixels beneath are black: `black % = 100` means the window area was blacked out, `pattern beneath % = 100` means the window was omitted and the desktop beneath was captured, `window colour % = 100` means the window was captured normally.").AppendLine();
        Markdown.Table(
            sb,
            ["Variant", "WDA_MONITOR: window colour %", "black %", "pattern beneath %", "WDA_EXCLUDEFROMCAPTURE: window colour %", "black %", "pattern beneath %"],
            _results.Where(r => r.LastFrame is not null).Select(r =>
            {
                var m = Analysis.AnalyzeRegion(r.LastFrame!, _scene.MonitorAffinityRect, SyntheticScene.MonitorWindowColorRef, _scene.Pattern);
                var e = Analysis.AnalyzeRegion(r.LastFrame!, _scene.ExcludeAffinityRect, SyntheticScene.ExcludeWindowColorRef, _scene.Pattern);
                return new[]
                {
                    $"{r.Method} — {r.Variant}",
                    Markdown.F1(m.WindowColorPct), Markdown.F1(m.BlackPct), Markdown.F1(m.UnderlyingPatternPct),
                    Markdown.F1(e.WindowColorPct), Markdown.F1(e.BlackPct), Markdown.F1(e.UnderlyingPatternPct),
                };
            }));
    }

    private void AppendMemory(StringBuilder sb)
    {
        sb.AppendLine("## Process memory (after an aggressive, compacting full GC)").AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"The managed heap includes the last frame of every variant (kept for the correctness analysis, {_bounds.Width}x{_bounds.Height}x4 bytes each). Compare `... alive` rows with the `before ...` row immediately preceding them.").AppendLine();
        Markdown.Table(
            sb,
            ["Checkpoint", "Working set MB", "Private bytes MB", "Managed heap MB", "Adapter local video memory (process) MB"],
            _memory.Select(m => new[]
            {
                m.Label, Markdown.Mb(m.WorkingSet), Markdown.Mb(m.PrivateBytes), Markdown.Mb(m.ManagedHeap), m.VideoLocal is null ? "-" : Markdown.Mb(m.VideoLocal.Value),
            }));
    }

    private void AppendActivity(StringBuilder sb)
    {
        sb.AppendLine("## Cost of keeping capture alive (CPU time consumed during the window)").AppendLine();
        var mhz = Analysis.NominalMhz;
        sb.AppendLine(CultureInfo.InvariantCulture, $"CPU is measured with `QueryProcessCycleTime` (all threads of the process; not tick-quantized). Approximate milliseconds divide cycles by the nominal clock from the registry ({(mhz is null ? "unknown" : $"{mhz} MHz")}); with turbo/virtualization this is an approximation. Own-process CPU includes the synthetic scene's painting and runtime background work (JIT tiering, GC); compare rows against the `no capture resources alive` baseline.").AppendLine();
        string Cycles(double? mcycles) => mcycles is null
            ? "n/a"
            : mhz is null ? Markdown.F1(mcycles.Value) : $"{Markdown.F1(mcycles.Value)} (≈ {Markdown.F1(mcycles.Value * 1000.0 / mhz.Value)} ms)";
        Markdown.Table(
            sb,
            ["State", "Desktop", "Seconds", "Ticker updates (per s)", "Own process Mcycles (≈ CPU ms)", "dwm.exe Mcycles (≈ CPU ms)", "WGC frames delivered (per s)"],
            _activity.Select(a => new[]
            {
                a.State, a.Load, Markdown.F(a.Seconds), $"{a.Ticks.ToString(CultureInfo.InvariantCulture)} ({Markdown.F1(a.Ticks / a.Seconds)})",
                Cycles(a.OwnMcycles), Cycles(a.DwmMcycles),
                a.FramesDelivered is null ? "-" : $"{a.FramesDelivered.Value.ToString(CultureInfo.InvariantCulture)} ({Markdown.F1(a.FramesDelivered.Value / a.Seconds)})",
            }));
    }
}
