using Avalonia;
using Beam.Core.Geometry;
using Beam.UI.Capture;

namespace Beam.UI.Tests.Capture;

/// <summary>EDT-05 zoom/pan math: logical ↔ image mapping must be exact and stable around the zoom anchor.</summary>
public sealed class OverlayViewportTests
{
    private const double Tolerance = 1e-6;

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void At_rest_logical_points_map_to_physical_image_pixels(double scaling)
    {
        var viewport = new OverlayViewport(new PointD(-1920, 0), new IntRect(-1920, 0, 1920, 1080), new PixelSize(1920, 1080), scaling);

        var image = viewport.ToImage(new Point(100, 50));

        Assert.Equal(1, viewport.Zoom);
        Assert.Equal(-1920 + (100 * scaling), image.X, Tolerance);
        Assert.Equal(50 * scaling, image.Y, Tolerance);
    }

    [Fact]
    public void ToLogical_is_the_inverse_of_ToImage_after_zoom_and_pan()
    {
        var viewport = new OverlayViewport(default, new IntRect(0, 0, 2560, 1440), new PixelSize(2560, 1440), 1.25);
        viewport.ZoomAt(new Point(400, 300), 3);
        viewport.PanBy(new Vector(-40, 25));

        var logical = new Point(812.5, 411.25);
        var roundTrip = viewport.ToLogical(viewport.ToImage(logical));

        Assert.Equal(logical.X, roundTrip.X, Tolerance);
        Assert.Equal(logical.Y, roundTrip.Y, Tolerance);
    }

    [Fact]
    public void ZoomAt_keeps_the_image_point_under_the_cursor_fixed()
    {
        var viewport = new OverlayViewport(default, new IntRect(0, 0, 1920, 1080), new PixelSize(1920, 1080), 1);
        var cursor = new Point(700, 400);
        var before = viewport.ToImage(cursor);

        viewport.ZoomAt(cursor, 4);

        var after = viewport.ToImage(cursor);
        Assert.Equal(4, viewport.Zoom);
        Assert.Equal(before.X, after.X, Tolerance);
        Assert.Equal(before.Y, after.Y, Tolerance);
        Assert.True(viewport.IsZoomed);
        Assert.Equal(0.25, viewport.ImagePixelsPerLogical, Tolerance);
    }

    [Fact]
    public void Zoom_is_clamped_and_pan_never_exposes_area_outside_the_content()
    {
        var viewport = new OverlayViewport(default, new IntRect(0, 0, 1000, 800), new PixelSize(1000, 800), 1);

        viewport.ZoomAt(new Point(500, 400), 100);
        viewport.PanBy(new Vector(1_000_000, 1_000_000));

        Assert.Equal(OverlayViewport.MaxZoom, viewport.Zoom);
        var topLeft = viewport.ToImage(new Point(0, 0));
        Assert.Equal(0, topLeft.X, Tolerance);
        Assert.Equal(0, topLeft.Y, Tolerance);

        viewport.PanBy(new Vector(-1_000_000, -1_000_000));
        var bottomRight = viewport.ToImage(new Point(1000, 800));
        Assert.Equal(1000, bottomRight.X, Tolerance);
        Assert.Equal(800, bottomRight.Y, Tolerance);
    }

    [Fact]
    public void Reset_returns_to_one_to_one_mapping()
    {
        var viewport = new OverlayViewport(default, new IntRect(0, 0, 800, 600), new PixelSize(800, 600), 1);
        viewport.ZoomAt(new Point(10, 10), 5);

        viewport.Reset();

        Assert.False(viewport.IsZoomed);
        Assert.Equal(new PointD(10, 10), viewport.ToImage(new Point(10, 10)));
    }

    [Fact]
    public void Content_larger_than_the_window_fits_and_is_centered()
    {
        // A crop/edit view of an image larger than the window starts zoomed out to fit.
        var viewport = new OverlayViewport(default, new IntRect(0, 0, 2000, 1000), new PixelSize(1000, 1000), 1);

        Assert.Equal(0.5, viewport.Zoom, Tolerance);
        var center = viewport.ToImage(new Point(500, 500));
        Assert.Equal(1000, center.X, Tolerance);
        Assert.Equal(500, center.Y, Tolerance);
    }
}
