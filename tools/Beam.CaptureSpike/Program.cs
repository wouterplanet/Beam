using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Beam.CaptureSpike;

/// <summary>
/// M1-02 capture API spike: measures full-virtual-desktop still capture into a CPU BGRA32 buffer with
/// GDI BitBlt, DXGI Desktop Duplication and Windows.Graphics.Capture, and cross-checks the pixels.
/// Captured images are never written to disk; only timings and comparison statistics are reported.
/// </summary>
internal static class Program
{
    [MTAThread]
    private static int Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine("Usage: Beam.CaptureSpike [--out <file>] [--warm <n>] [--cold <n>] [--activity-seconds <s>] [--no-scene]");
            return 2;
        }

        var dpiStatus = EnsurePerMonitorV2();
        var roHr = Native.RoInitialize(Native.RO_INIT_MULTITHREADED);

        var run = new SpikeRun(options, dpiStatus, roHr);
        var markdown = run.Execute();

        Console.WriteLine(markdown);
        if (options.OutFile is not null)
        {
            var full = Path.GetFullPath(options.OutFile);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, markdown, new UTF8Encoding(false));
            Console.Error.WriteLine($"Report written to {full}");
        }

        return 0;
    }

    private static string EnsurePerMonitorV2()
    {
        var current = Native.GetThreadDpiAwarenessContext();
        if (Native.AreDpiAwarenessContextsEqual(current, Native.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
        {
            return "Per-monitor v2 (from app.manifest)";
        }

        var ok = Native.SetProcessDpiAwarenessContext(Native.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        var err = ok ? 0 : Marshal.GetLastPInvokeError();
        current = Native.GetThreadDpiAwarenessContext();
        var v2 = Native.AreDpiAwarenessContextsEqual(current, Native.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        return v2
            ? "Per-monitor v2 (SetProcessDpiAwarenessContext at startup)"
            : $"NOT per-monitor v2 (awareness={Native.GetAwarenessFromDpiAwarenessContext(current)}, SetProcessDpiAwarenessContext error {err})";
    }
}

internal sealed class Options
{
    public string? OutFile { get; private set; }

    public int Warm { get; private set; } = 30;

    public int Cold { get; private set; } = 10;

    public double ActivitySeconds { get; private set; } = 2;

    public bool Scene { get; private set; } = true;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--out":
                    o.OutFile = Next(args, ref i);
                    break;
                case "--warm":
                    o.Warm = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--cold":
                    o.Cold = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--activity-seconds":
                    o.ActivitySeconds = double.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--no-scene":
                    o.Scene = false;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[i]}'.");
            }
        }

        if (o.Warm < 1 || o.Cold < 1)
        {
            throw new ArgumentException("--warm and --cold must be >= 1.");
        }

        return o;
    }

    private static string Next(string[] args, ref int i) =>
        ++i < args.Length ? args[i] : throw new ArgumentException($"Missing value for {args[i - 1]}.");
}
