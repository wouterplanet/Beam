using Avalonia;
using Beam.Core.Geometry;

namespace Beam.UI.Capture;

/// <summary>
/// Maps between an overlay window's logical coordinates and captured-image pixels, including zoom and pan while
/// editing (EDT-05). Device pixel d = logical * RenderScaling; image = (d - Pan) / Zoom + Origin.
/// </summary>
internal sealed class OverlayViewport
{
    public const double MaxZoom = 8;

    /// <param name="origin">Image pixel shown at the window's top-left device pixel when Zoom = 1 and Pan = 0.</param>
    /// <param name="content">Image rectangle this window is responsible for showing.</param>
    /// <param name="deviceSize">Window client size in physical pixels.</param>
    /// <param name="renderScaling">Window DPI scale.</param>
    public OverlayViewport(PointD origin, IntRect content, PixelSize deviceSize, double renderScaling)
    {
        Origin = origin;
        Content = content;
        DeviceSize = deviceSize;
        RenderScaling = renderScaling > 0 ? renderScaling : 1;
        MinZoom = Math.Min(1, FitZoom());
        Reset();
    }

    public PointD Origin { get; }

    public IntRect Content { get; }

    public PixelSize DeviceSize { get; }

    public double RenderScaling { get; private set; }

    public double Zoom { get; private set; } = 1;

    public double MinZoom { get; }

    /// <summary>Pan offset in device pixels.</summary>
    public Vector Pan { get; private set; }

    public bool IsZoomed => Zoom > MinZoom + 1e-9;

    /// <summary>Image pixels covered by one logical pixel (used for hit-test tolerances).</summary>
    public double ImagePixelsPerLogical => RenderScaling / Zoom;

    public Matrix ImageToLogical =>
        Matrix.CreateTranslation(-Origin.X, -Origin.Y)
        * Matrix.CreateScale(Zoom, Zoom)
        * Matrix.CreateTranslation(Pan.X, Pan.Y)
        * Matrix.CreateScale(1 / RenderScaling, 1 / RenderScaling);

    public void UpdateScaling(double renderScaling)
    {
        if (renderScaling > 0)
        {
            RenderScaling = renderScaling;
        }
    }

    public PointD ToImage(Point logical) => new(
        (((logical.X * RenderScaling) - Pan.X) / Zoom) + Origin.X,
        (((logical.Y * RenderScaling) - Pan.Y) / Zoom) + Origin.Y);

    public Point ToLogical(PointD image) => new(
        (((image.X - Origin.X) * Zoom) + Pan.X) / RenderScaling,
        (((image.Y - Origin.Y) * Zoom) + Pan.Y) / RenderScaling);

    public Rect ToLogical(RectD image) => new(ToLogical(image.TopLeft), ToLogical(image.BottomRight));

    /// <summary>Zoom keeping the image point under <paramref name="logical"/> fixed.</summary>
    public void ZoomAt(Point logical, double zoom)
    {
        var anchor = ToImage(logical);
        Zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        Pan = new Vector(
            (logical.X * RenderScaling) - ((anchor.X - Origin.X) * Zoom),
            (logical.Y * RenderScaling) - ((anchor.Y - Origin.Y) * Zoom));
        ClampPan();
    }

    public void PanBy(Vector logicalDelta)
    {
        Pan += logicalDelta * RenderScaling;
        ClampPan();
    }

    public void Reset()
    {
        Zoom = MinZoom;
        Pan = default;
        ClampPan();
    }

    private double FitZoom() =>
        Content.IsEmpty ? 1 : Math.Min(DeviceSize.Width / (double)Content.Width, DeviceSize.Height / (double)Content.Height);

    private void ClampPan() => Pan = new Vector(
        ClampAxis(Pan.X, Content.Left, Content.Right, Origin.X, DeviceSize.Width),
        ClampAxis(Pan.Y, Content.Top, Content.Bottom, Origin.Y, DeviceSize.Height));

    /// <summary>Center content smaller than the window; otherwise keep the window fully covered by content.</summary>
    private double ClampAxis(double pan, double c0, double c1, double origin, double device)
    {
        var size = (c1 - c0) * Zoom;
        if (size <= device + 1e-9)
        {
            return ((device - size) / 2) - ((c0 - origin) * Zoom);
        }

        var min = device - ((c1 - origin) * Zoom);
        var max = -((c0 - origin) * Zoom);
        return Math.Clamp(pan, min, max);
    }
}
