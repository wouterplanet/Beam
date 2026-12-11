using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Beam.Core.Annotations;
using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Infrastructure.Capture;
using Beam.Infrastructure.Clipboard;
using Beam.UI.Rendering;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace Beam.Benchmarks;

/// <summary>
/// Measures Beam's production capture/export code on this machine. Usage:
/// <c>Beam.Benchmarks [--iterations N] [--warmup N] [--no-clipboard] [--output file.json]</c>.
/// The clipboard scenarios overwrite the current clipboard contents.
/// </summary>
internal static class Program
{
    private static readonly List<Result> Results = [];

    [STAThread]
    private static int Main(string[] args)
    {
        var iterations = IntArg(args, "--iterations", 30);
        var warmup = IntArg(args, "--warmup", 3);
        var useClipboard = !args.Contains("--no-clipboard", StringComparer.OrdinalIgnoreCase);
        var output = StringArg(args, "--output");

        AppBuilder.Configure<Application>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();

        var environment = DescribeEnvironment();
        Console.WriteLine($"Beam benchmarks — {environment["cpu"]}, {environment["logicalProcessors"]} logical CPUs, {environment["os"]}, .NET {environment["runtime"]}, {environment["configuration"]}");
        Console.WriteLine($"iterations={iterations} warmup={warmup}");
        Console.WriteLine();

        foreach (var (name, width, height) in new[] { ("1080p", 1920, 1080), ("4K", 3840, 2160) })
        {
            var source = SyntheticScreen.Create(width, height, seed: 42);
            RunExport(name, source, iterations, warmup, useClipboard);
        }

        RunCapture(iterations, warmup);

        Console.WriteLine();
        Console.WriteLine($"{"scenario",-34} {"median ms",10} {"p95 ms",10} {"min ms",10} {"max ms",10}  notes");
        foreach (var r in Results)
        {
            Console.WriteLine(r.Error is null
                ? $"{r.Name,-34} {r.Median,10:F2} {r.P95,10:F2} {r.Min,10:F2} {r.Max,10:F2}  {r.Notes}"
                : $"{r.Name,-34} {"BLOCKED",10}  {r.Error}");
        }

        if (output is not null)
        {
            var options = new JsonSerializerOptions { WriteIndented = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
            var json = JsonSerializer.Serialize(new { environment, iterations, warmup, timestampUtc = DateTimeOffset.UtcNow, results = Results }, options);
            File.WriteAllText(output, json);
            Console.WriteLine($"\nWrote {output}");
        }

        return Results.Any(r => r.Error is not null && r.Name.StartsWith("export", StringComparison.Ordinal)) ? 1 : 0;
    }

    private static void RunExport(string label, PixelBuffer source, int iterations, int warmup, bool useClipboard)
    {
        using var sourceBitmap = BitmapConversions.ToBitmap(source, isOpaque: true);
        var region = CaptureRegion.Rectangle(source.Bounds);
        var scale = source.Width / 1920.0;
        var annotated = new EditorState(region, SampleAnnotations(scale));
        var plain = new EditorState(region, []);
        var effects = new EffectCache(source, scale);

        Measure($"overlay.sourceBitmap.{label}", iterations, warmup, () => BitmapConversions.ToBitmap(source, isOpaque: true).Dispose(), "capture buffer → Avalonia bitmap on overlay open");
        Measure($"editor.blurPatch.{label}", iterations, warmup, () => new EffectCache(source, scale).Get(Blur(scale)), "cold blur patch 300x150 (scaled)");
        Measure($"export.flatten.plain.{label}", iterations, warmup, () => ImageFlattener.Flatten(source, sourceBitmap, true, plain, null, effects), "no annotations (exact crop)");
        var flattened = ImageFlattener.Flatten(source, sourceBitmap, true, annotated, null, effects);
        Measure($"export.flatten.annotated.{label}", iterations, warmup, () => ImageFlattener.Flatten(source, sourceBitmap, true, annotated, null, effects), "7 annotations, full-screen region, warm effect cache");
        var fastPng = PngCodec.Encode(flattened, PngCompression.Fastest);
        Measure($"export.png.fastest.{label}", iterations, warmup, () => PngCodec.Encode(flattened, PngCompression.Fastest), $"{fastPng.Length / 1024} KiB");
        var optimalPng = PngCodec.Encode(flattened, PngCompression.Optimal);
        Measure($"export.png.optimal.{label}", Math.Max(5, iterations / 3), 1, () => PngCodec.Encode(flattened, PngCompression.Optimal), $"{optimalPng.Length / 1024} KiB (save path, background)");

        if (!useClipboard)
        {
            return;
        }

        using var clipboard = new Win32ClipboardService(NullLogger<Win32ClipboardService>.Instance);
        try
        {
            // Like ExportService: encode and clipboard work run off the UI thread. Blocking the Avalonia UI thread on
            // an await that captured its synchronization context would deadlock this harness.
            Measure($"export.clipboard.write.{label}", iterations, warmup, () => Task.Run(() => clipboard.SetImageAsync(flattened, fastPng)).GetAwaiter().GetResult(), "PNG + CF_DIBV5 + CF_DIB");
            Measure(
                $"export.copy.total.{label}",
                iterations,
                warmup,
                () =>
                {
                    var image = ImageFlattener.Flatten(source, sourceBitmap, true, annotated, null, effects);
                    Task.Run(async () =>
                    {
                        var png = PngCodec.Encode(image, PngCompression.Fastest);
                        await clipboard.SetImageAsync(image, png).ConfigureAwait(false);
                    }).GetAwaiter().GetResult();
                },
                "flatten(annotated) + PNG fastest + clipboard; target ≤150 ms at 1080p");
            VerifyClipboard(label, flattened);
        }
        catch (Exception ex) when (ex is ClipboardUnavailableException or InvalidOperationException or COMException)
        {
            Results.Add(Result.Blocked($"export.clipboard.{label}", ex.Message));
        }
    }

    private static void RunCapture(int iterations, int warmup)
    {
        var service = new GdiScreenCaptureService(new SystemClock(), NullLogger<GdiScreenCaptureService>.Instance);
        try
        {
            var first = service.CaptureDesktop();
            Measure("capture.gdi.desktop", iterations, warmup, () => service.CaptureDesktop(), $"{first.Image.Width}x{first.Image.Height}, {first.Monitors.Count} monitor(s), includes layout/window enumeration");
        }
        catch (Exception ex)
        {
            Results.Add(Result.Blocked("capture.gdi.desktop", $"{ex.GetType().Name}: {ex.Message} (session: {SessionState()})"));
        }
    }

    private static void VerifyClipboard(string label, PixelBuffer expected)
    {
        var name = $"verify.clipboard.roundtrip.{label}";
        var png = ClipboardReader.ReadFormat("PNG", out var formats);
        if (png is null)
        {
            Results.Add(Result.Blocked(name, "PNG format not found on the clipboard"));
            return;
        }

        var decoded = PngCodec.Decode(png);
        var identical = decoded.Width == expected.Width && decoded.Height == expected.Height && decoded.Data.AsSpan().SequenceEqual(expected.Data);
        var note = $"PNG decoded {decoded.Width}x{decoded.Height} pixel-identical={identical}; formats: {string.Join(", ", formats)}";
        Console.WriteLine($"{name}: {note}");
        if (!identical)
        {
            Results.Add(Result.Blocked(name, "clipboard PNG differs from the exported pixels"));
        }
        else
        {
            Results.Add(new Result(name, 0, 0, 0, 0, note, null));
        }
    }

    private static void Measure(string name, int iterations, int warmup, Action action, string notes)
    {
        for (var i = 0; i < warmup; i++)
        {
            action();
        }

        var samples = new double[iterations];
        for (var i = 0; i < iterations; i++)
        {
            var start = Stopwatch.GetTimestamp();
            action();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(samples);
        var result = new Result(name, Percentile(samples, 0.5), Percentile(samples, 0.95), samples[0], samples[^1], notes, null);
        Results.Add(result);
        Console.WriteLine($"{name}: median {result.Median:F2} ms, p95 {result.P95:F2} ms");
    }

    private static double Percentile(double[] sorted, double p)
    {
        var rank = p * (sorted.Length - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        return sorted[lo] + ((sorted[hi] - sorted[lo]) * (rank - lo));
    }

    private static BoxAnnotation Blur(double s) => new(Guid.NewGuid(), AnnotationKind.Blur, new RectD(900 * s, 120 * s, 300 * s, 150 * s), Palette.Red, 0);

    private static ImmutableList<Annotation> SampleAnnotations(double s) =>
    [
        new SegmentAnnotation(Guid.NewGuid(), AnnotationKind.Arrow, new PointD(200 * s, 200 * s), new PointD(600 * s, 420 * s), Palette.Red, 4 * s),
        new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Rectangle, new RectD(640 * s, 400 * s, 420 * s, 260 * s), Palette.Red, 4 * s),
        new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Rectangle, new RectD(80 * s, 700 * s, 300 * s, 120 * s), Palette.Blue, 2 * s),
        new SegmentAnnotation(Guid.NewGuid(), AnnotationKind.Line, new PointD(1200 * s, 800 * s), new PointD(1700 * s, 820 * s), Palette.Green, 6 * s),
        Blur(s),
        new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Pixelate, new RectD(1300 * s, 300 * s, 200 * s, 100 * s), Palette.Red, 0),
        new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Redact, new RectD(400 * s, 900 * s, 250 * s, 40 * s), Palette.Black, 0),
    ];

    private static Dictionary<string, string> DescribeEnvironment()
    {
        using var cpuKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        return new Dictionary<string, string>
        {
            ["cpu"] = (cpuKey?.GetValue("ProcessorNameString") as string)?.Trim() ?? "unknown",
            ["logicalProcessors"] = Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture),
            ["os"] = RuntimeInformation.OSDescription,
            ["architecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
            ["runtime"] = Environment.Version.ToString(),
            ["configuration"] = configuration,
            ["session"] = SessionState(),
        };
    }

    private static string SessionState() => ClipboardReader.IsInputDesktopAvailable() ? "interactive desktop" : "no input desktop (disconnected/locked)";

    private static int IntArg(string[] args, string name, int fallback) =>
        StringArg(args, name) is { } v && int.TryParse(v, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : fallback;

    private static string? StringArg(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private sealed record Result(string Name, double Median, double P95, double Min, double Max, string Notes, string? Error)
    {
        public static Result Blocked(string name, string error) => new(name, double.NaN, double.NaN, double.NaN, double.NaN, string.Empty, error);
    }
}
