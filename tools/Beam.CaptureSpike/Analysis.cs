using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Beam.CaptureSpike;

internal sealed class VariantResult(string method, string variant, string notes)
{
    public string Method { get; } = method;

    public string Variant { get; } = variant;

    public string Notes { get; set; } = notes;

    public List<double> Samples { get; } = [];

    public int Attempts { get; set; }

    public List<string> Errors { get; } = [];

    public double? FirstCallMs { get; set; }

    public int FreshnessChecked { get; set; }

    public int StaleFrames { get; set; }

    public CaptureFrame? LastFrame { get; set; }
}

internal sealed record MemorySnapshot(string Label, long WorkingSet, long PrivateBytes, long ManagedHeap, ulong? VideoLocal);

internal sealed record ActivityResult(string State, string Load, double Seconds, int Ticks, double OwnMcycles, double? DwmMcycles, int? FramesDelivered);

internal sealed record PixelComparison(long Pixels, double IdenticalPct, double Within2Pct, double MeanAbsDiff, int MaxChannelDiff);

internal sealed record RegionAnalysis(double WindowColorPct, double BlackPct, double UnderlyingPatternPct);

internal static class Analysis
{
    public static MemorySnapshot Memory(string label, ulong? videoLocal = null)
    {
        // Aggressive mode compacts and decommits memory retained from the many 3.2 MB per-capture frames, so the
        // snapshots reflect live resources rather than GC-retained regions.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        return new MemorySnapshot(label, p.WorkingSet64, p.PrivateMemorySize64, GC.GetTotalMemory(false), videoLocal);
    }

    /// <summary>Nominal processor clock from the registry (~MHz), used only to express cycle counts as approximate milliseconds.</summary>
    public static int? NominalMhz => Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null) as int?;

    /// <summary>
    /// Measures CPU cycles (QueryProcessCycleTime, not tick-quantized) consumed by this process and by the session's dwm.exe
    /// while the given capture state is kept alive for <paramref name="duration"/>.
    /// </summary>
    public static ActivityResult MeasureActivity(string state, SyntheticScene? scene, TimeSpan duration, bool ticking, Func<int>? frameCounter = null)
    {
        using var self = Process.GetCurrentProcess();
        var dwmHandle = OpenDwm(self.SessionId);
        try
        {
            var frames0 = frameCounter?.Invoke();
            Native.QueryProcessCycleTime(Native.GetCurrentProcess(), out var own0);
            ulong dwm0 = 0;
            var dwmOk = dwmHandle != 0 && Native.QueryProcessCycleTime(dwmHandle, out dwm0);
            var sw = Stopwatch.StartNew();
            var ticks = 0;
            while (sw.Elapsed < duration)
            {
                if (ticking && scene is not null)
                {
                    var t0 = sw.Elapsed;
                    scene.Tick();
                    ticks++;
                    var remaining = TimeSpan.FromMilliseconds(33) - (sw.Elapsed - t0);
                    if (remaining > TimeSpan.Zero)
                    {
                        Thread.Sleep(remaining);
                    }
                }
                else
                {
                    Thread.Sleep(50);
                }
            }

            var seconds = sw.Elapsed.TotalSeconds;
            Native.QueryProcessCycleTime(Native.GetCurrentProcess(), out var own1);
            ulong dwm1 = 0;
            dwmOk = dwmOk && Native.QueryProcessCycleTime(dwmHandle, out dwm1);
            return new ActivityResult(
                state,
                ticking ? "desktop changing (ticker repainted back-to-back)" : "static desktop",
                seconds,
                ticks,
                (own1 - own0) / 1e6,
                dwmOk ? (dwm1 - dwm0) / 1e6 : null,
                frameCounter is null ? null : frameCounter() - frames0);
        }
        finally
        {
            if (dwmHandle != 0)
            {
                Native.CloseHandle(dwmHandle);
            }
        }
    }

    public static PixelComparison Compare(byte[] a, byte[] b, RECT bounds, IReadOnlyList<RECT> exclude)
    {
        long pixels = 0;
        long identical = 0;
        long within2 = 0;
        long absSum = 0;
        var maxDiff = 0;
        var width = bounds.Width;
        for (var y = 0; y < bounds.Height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (IsExcluded(bounds.Left + x, bounds.Top + y, exclude))
                {
                    continue;
                }

                var i = ((y * width) + x) * 4;
                var db = Math.Abs(a[i] - b[i]);
                var dg = Math.Abs(a[i + 1] - b[i + 1]);
                var dr = Math.Abs(a[i + 2] - b[i + 2]);
                var m = Math.Max(db, Math.Max(dg, dr));
                pixels++;
                if (m == 0)
                {
                    identical++;
                }

                if (m <= 2)
                {
                    within2++;
                }

                absSum += db + dg + dr;
                maxDiff = Math.Max(maxDiff, m);
            }
        }

        return pixels == 0
            ? new PixelComparison(0, 0, 0, 0, 0)
            : new PixelComparison(pixels, 100.0 * identical / pixels, 100.0 * within2 / pixels, absSum / (3.0 * pixels), maxDiff);
    }

    public static RegionAnalysis AnalyzeRegion(CaptureFrame frame, RECT region, uint windowColorRef, byte[] pattern)
    {
        var r = (byte)(windowColorRef & 0xFF);
        var g = (byte)((windowColorRef >> 8) & 0xFF);
        var b = (byte)((windowColorRef >> 16) & 0xFF);
        long total = 0;
        long window = 0;
        long black = 0;
        long underlying = 0;
        var px = frame.Pixels;
        for (var y = region.Top; y < region.Bottom; y++)
        {
            for (var x = region.Left; x < region.Right; x++)
            {
                if (!frame.Bounds.Contains(x, y))
                {
                    continue;
                }

                var i = (((y - frame.Bounds.Top) * frame.Bounds.Width) + (x - frame.Bounds.Left)) * 4;
                total++;
                if (px[i] == b && px[i + 1] == g && px[i + 2] == r)
                {
                    window++;
                }

                if (px[i] == 0 && px[i + 1] == 0 && px[i + 2] == 0)
                {
                    black++;
                }

                if (px[i] == pattern[i] && px[i + 1] == pattern[i + 1] && px[i + 2] == pattern[i + 2])
                {
                    underlying++;
                }
            }
        }

        return total == 0 ? new RegionAnalysis(0, 0, 0) : new RegionAnalysis(100.0 * window / total, 100.0 * black / total, 100.0 * underlying / total);
    }

    /// <summary>True when the frame's ticker square shows the colour most recently painted by the scene.</summary>
    public static bool TickerIsFresh(CaptureFrame frame, SyntheticScene scene)
    {
        var cx = ((scene.TickerRect.Left + scene.TickerRect.Right) / 2) - frame.Bounds.Left;
        var cy = ((scene.TickerRect.Top + scene.TickerRect.Bottom) / 2) - frame.Bounds.Top;
        var i = ((cy * frame.Bounds.Width) + cx) * 4;
        var p = scene.Pattern;
        var f = frame.Pixels;
        return f[i] == p[i] && f[i + 1] == p[i + 1] && f[i + 2] == p[i + 2];
    }

    public static (double Alpha255Pct, double Alpha0Pct) AlphaStats(CaptureFrame frame)
    {
        long a255 = 0;
        long a0 = 0;
        var px = frame.Pixels;
        for (var i = 3; i < px.Length; i += 4)
        {
            if (px[i] == 255)
            {
                a255++;
            }
            else if (px[i] == 0)
            {
                a0++;
            }
        }

        var n = px.Length / 4.0;
        return (100.0 * a255 / n, 100.0 * a0 / n);
    }

    public static double BlackPct(CaptureFrame frame)
    {
        long black = 0;
        var px = frame.Pixels;
        for (var i = 0; i < px.Length; i += 4)
        {
            if (px[i] == 0 && px[i + 1] == 0 && px[i + 2] == 0)
            {
                black++;
            }
        }

        return 100.0 * black / (px.Length / 4.0);
    }

    private static bool IsExcluded(int x, int y, IReadOnlyList<RECT> exclude)
    {
        foreach (var r in exclude)
        {
            if (r.Contains(x, y))
            {
                return true;
            }
        }

        return false;
    }

    private static nint OpenDwm(int sessionId)
    {
        nint handle = 0;
        foreach (var p in Process.GetProcessesByName("dwm"))
        {
            using (p)
            {
                if (handle == 0 && p.SessionId == sessionId)
                {
                    handle = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)p.Id);
                }
            }
        }

        return handle;
    }
}

internal static class Markdown
{
    public static string F(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    public static string F1(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    public static string Mb(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);

    public static string Mb(ulong bytes) => (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);

    public static void Table(StringBuilder sb, string[] header, IEnumerable<string[]> rows)
    {
        sb.Append("| ").AppendJoin(" | ", header).AppendLine(" |");
        sb.Append('|').AppendJoin('|', header.Select(_ => "---")).AppendLine("|");
        foreach (var row in rows)
        {
            sb.Append("| ").AppendJoin(" | ", row.Select(c => c.Replace("|", "\\|", StringComparison.Ordinal))).AppendLine(" |");
        }

        sb.AppendLine();
    }
}
