using System.Collections.Immutable;
using Beam.Core.Geometry;
using Beam.Core.Imaging;

namespace Beam.Core.Capture;

/// <summary>Capture modes (CAP-01). Region is the V3 default.</summary>
public enum CaptureMode
{
    Region,
    Window,
    Monitor,
    Element,
    Freeform,
}

/// <summary>A physical display. Bounds are physical pixels in virtual-desktop coordinates (may be negative).</summary>
public sealed record MonitorInfo(string Id, IntRect Bounds, IntRect WorkArea, double Scale, bool IsPrimary);

/// <summary>A visible top-level window captured at freeze time, in z-order (0 = topmost).</summary>
public sealed record WindowInfo(nint Handle, IntRect Bounds, int ZOrder, int ProcessId);

/// <summary>
/// Frozen desktop: the pixels of the whole virtual desktop plus the monitor and window layout at the same instant.
/// Image pixel (0,0) corresponds to <see cref="VirtualBounds"/>.TopLeft.
/// </summary>
public sealed class DesktopSnapshot
{
    public DesktopSnapshot(PixelBuffer image, IntRect virtualBounds, IReadOnlyList<MonitorInfo> monitors, IReadOnlyList<WindowInfo> windows, DateTimeOffset capturedAt, string source)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Width != virtualBounds.Width || image.Height != virtualBounds.Height)
        {
            throw new ArgumentException("Snapshot image size must match the virtual bounds.", nameof(image));
        }

        Image = image;
        VirtualBounds = virtualBounds;
        Monitors = monitors;
        Windows = windows;
        CapturedAt = capturedAt;
        Source = source;
    }

    public PixelBuffer Image { get; }
    public IntRect VirtualBounds { get; }
    public IReadOnlyList<MonitorInfo> Monitors { get; }
    public IReadOnlyList<WindowInfo> Windows { get; }
    public DateTimeOffset CapturedAt { get; }

    /// <summary>Capture backend name (for diagnostics only).</summary>
    public string Source { get; }

    public IntRect ImageBounds => new(0, 0, Image.Width, Image.Height);

    /// <summary>Convert a physical screen rectangle to image coordinates.</summary>
    public IntRect ScreenToImage(IntRect screen) => screen.Offset(-VirtualBounds.X, -VirtualBounds.Y);

    public IntPoint ScreenToImage(IntPoint screen) => new(screen.X - VirtualBounds.X, screen.Y - VirtualBounds.Y);

    public IntRect ImageToScreen(IntRect image) => image.Offset(VirtualBounds.X, VirtualBounds.Y);

    public MonitorInfo? MonitorAtScreenPoint(IntPoint p) => Monitors.FirstOrDefault(m => m.Bounds.Contains(p));

    /// <summary>Topmost captured window containing the screen point, if any.</summary>
    public WindowInfo? WindowAtScreenPoint(IntPoint p) =>
        Windows.Where(w => w.Bounds.Contains(p)).OrderBy(w => w.ZOrder).FirstOrDefault();

    /// <summary>Create a snapshot for re-editing an existing image (HIS-05): a single virtual monitor sized to the image.</summary>
    public static DesktopSnapshot FromImage(PixelBuffer image, DateTimeOffset now) =>
        new(image, new IntRect(0, 0, image.Width, image.Height),
            [new MonitorInfo("image", new IntRect(0, 0, image.Width, image.Height), new IntRect(0, 0, image.Width, image.Height), 1, true)],
            [], now, "image");
}

/// <summary>The region to export: a rectangle, optionally restricted to a freeform polygon (image coordinates).</summary>
public sealed record CaptureRegion(IntRect Bounds, ImmutableArray<PointD> Polygon)
{
    public static CaptureRegion Rectangle(IntRect bounds) => new(bounds, ImmutableArray<PointD>.Empty);

    public bool IsFreeform => !Polygon.IsDefaultOrEmpty;

    /// <summary>Move/resize the region; freeform polygons are transformed proportionally.</summary>
    public CaptureRegion WithBounds(IntRect bounds)
    {
        if (!IsFreeform || Bounds.Width == 0 || Bounds.Height == 0)
        {
            return this with { Bounds = bounds };
        }

        var sx = (double)bounds.Width / Bounds.Width;
        var sy = (double)bounds.Height / Bounds.Height;
        var poly = Polygon.Select(p => new PointD(bounds.X + ((p.X - Bounds.X) * sx), bounds.Y + ((p.Y - Bounds.Y) * sy))).ToImmutableArray();
        return new CaptureRegion(bounds, poly);
    }

    /// <summary>Build a freeform region from a polygon; null when it encloses no pixels.</summary>
    public static CaptureRegion? FromPolygon(IReadOnlyList<PointD> points, IntRect clip)
    {
        if (points.Count < 3)
        {
            return null;
        }

        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in points)
        {
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
        }

        var bounds = new RectD(minX, minY, maxX - minX, maxY - minY).ToOuterIntRect().Intersect(clip);
        if (bounds.Width < 2 || bounds.Height < 2 || Math.Abs(PolygonArea(points)) < 4)
        {
            return null;
        }

        return new CaptureRegion(bounds, [.. points]);
    }

    public static double PolygonArea(IReadOnlyList<PointD> points)
    {
        double area = 0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        return area / 2;
    }
}

/// <summary>Capture delays (CAP-03).</summary>
public static class CaptureDelays
{
    public static readonly IReadOnlyList<int> AllowedSeconds = [0, 3, 5, 10];

    public static bool IsValid(int seconds) => AllowedSeconds.Contains(seconds);
}
