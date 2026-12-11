using System.Collections.Immutable;
using Avalonia.Headless.XUnit;
using Beam.Core.Annotations;
using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.Core.Imaging;
using Beam.Core.Settings;
using Beam.UI.Rendering;

namespace Beam.UI.Tests.Rendering;

/// <summary>EDT-07: exported pixels are the region's source pixels plus annotations; redaction is irreversible.</summary>
public sealed class ImageFlattenerTests
{
    private static readonly ArgbColor RedactColor = ArgbColor.FromArgb(255, 16, 20, 24);

    [AvaloniaFact]
    public void Flatten_without_annotations_is_an_exact_crop()
    {
        var source = Gradient(64, 48);
        var region = new IntRect(5, 7, 30, 20);

        var result = Flatten(source, CaptureRegion.Rectangle(region), []);

        Assert.Equal(30, result.Width);
        Assert.Equal(20, result.Height);
        Assert.Equal(source.Crop(region).Data, result.Data);
    }

    [AvaloniaFact]
    public void Flatten_with_annotations_keeps_untouched_source_pixels_exact()
    {
        var source = Gradient(64, 48);
        var line = new SegmentAnnotation(Guid.NewGuid(), AnnotationKind.Line, new PointD(2, 2), new PointD(10, 2), Palette.Red, 2);

        var result = Flatten(source, CaptureRegion.Rectangle(source.Bounds), [line]);

        for (var y = 20; y < 48; y++)
        {
            for (var x = 20; x < 64; x++)
            {
                Assert.Equal(source.GetPixel(x, y), result.GetPixel(x, y));
            }
        }
    }

    [AvaloniaFact]
    public void Redaction_replaces_every_covered_pixel_with_the_opaque_color()
    {
        var source = Gradient(64, 48);
        var redact = new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Redact, new RectD(10.4, 8.6, 20.2, 10.1), RedactColor.WithAlpha(40), 0);

        var result = Flatten(source, CaptureRegion.Rectangle(source.Bounds), [redact]);

        // Fractional bounds are rounded outward so partially covered pixels are replaced too; alpha is forced opaque.
        AssertFilled(result, IntRect.FromLTRB(10, 8, 31, 19), RedactColor);
        Assert.Equal(source.GetPixel(9, 8), result.GetPixel(9, 8));
        Assert.Equal(source.GetPixel(31, 19), result.GetPixel(31, 19));
    }

    [AvaloniaFact]
    public void Blur_or_pixelate_created_after_redaction_never_reveal_redacted_pixels()
    {
        var source = Gradient(64, 48);
        var redact = new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Redact, new RectD(10, 10, 20, 20), RedactColor, 0);
        var blur = new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Blur, new RectD(0, 0, 64, 48), Palette.Red, 0);
        var pixelate = new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Pixelate, new RectD(5, 5, 30, 30), Palette.Red, 0);

        var result = Flatten(source, CaptureRegion.Rectangle(source.Bounds), [redact, blur, pixelate]);

        AssertFilled(result, new IntRect(10, 10, 20, 20), RedactColor);
    }

    [AvaloniaFact]
    public void Shapes_drawn_after_redaction_stay_on_top()
    {
        var source = Solid(40, 40, 0xFF808080);
        var redact = new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Redact, new RectD(0, 0, 40, 40), RedactColor, 0);
        var line = new SegmentAnnotation(Guid.NewGuid(), AnnotationKind.Line, new PointD(0, 20), new PointD(40, 20), Palette.White, 6);

        var result = Flatten(source, CaptureRegion.Rectangle(source.Bounds), [redact, line]);

        Assert.Equal(Palette.White.Value, result.GetPixel(20, 20));
        Assert.Equal(RedactColor.Value, result.GetPixel(20, 5));
    }

    [AvaloniaFact]
    public void Freeform_region_clears_pixels_outside_the_polygon()
    {
        var source = Solid(40, 40, 0xFF336699);
        var polygon = ImmutableArray.Create(new PointD(0, 0), new PointD(40, 0), new PointD(0, 40));

        var result = Flatten(source, new CaptureRegion(source.Bounds, polygon), []);

        Assert.Equal(0xFF336699u, result.GetPixel(3, 3));
        Assert.Equal(0u, result.GetPixel(38, 38) >> 24);
    }

    [AvaloniaFact]
    public void Watermark_is_drawn_into_the_export()
    {
        var source = Solid(200, 80, 0xFF000000);
        var watermark = new WatermarkSpec("Beam", Palette.White, 32, 1, WatermarkPosition.Center);

        var result = Flatten(source, CaptureRegion.Rectangle(source.Bounds), [], watermark);

        var changed = 0;
        for (var y = 0; y < result.Height; y++)
        {
            for (var x = 0; x < result.Width; x++)
            {
                if (result.GetPixel(x, y) != 0xFF000000)
                {
                    changed++;
                }
            }
        }

        Assert.True(changed > 50, $"Expected watermark text pixels, found {changed}.");
        Assert.Equal(0xFF000000u, result.GetPixel(0, 0));
    }

    [AvaloniaFact]
    public void Selection_outside_the_image_is_rejected()
    {
        var source = Solid(10, 10, 0xFFFFFFFF);

        Assert.Throws<InvalidOperationException>(() => Flatten(source, CaptureRegion.Rectangle(new IntRect(20, 20, 5, 5)), []));
    }

    private static PixelBuffer Flatten(PixelBuffer source, CaptureRegion region, ImmutableList<Annotation> annotations, WatermarkSpec? watermark = null)
    {
        using var bitmap = BitmapConversions.ToBitmap(source, isOpaque: true);
        var effects = new EffectCache(source, 1);
        return ImageFlattener.Flatten(source, bitmap, sourceIsOpaque: true, new EditorState(region, annotations), watermark, effects);
    }

    private static void AssertFilled(PixelBuffer image, IntRect rect, ArgbColor color)
    {
        for (var y = rect.Top; y < rect.Bottom; y++)
        {
            for (var x = rect.Left; x < rect.Right; x++)
            {
                Assert.True(image.GetPixel(x, y) == color.Value, $"Pixel ({x},{y}) is {image.GetPixel(x, y):X8}, expected {color.Value:X8}.");
            }
        }
    }

    private static PixelBuffer Solid(int width, int height, uint argb)
    {
        var buffer = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                buffer.SetPixel(x, y, argb);
            }
        }

        return buffer;
    }

    private static PixelBuffer Gradient(int width, int height)
    {
        var buffer = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                buffer.SetPixel(x, y, 0xFF000000u | ((uint)(x * 4 % 256) << 16) | ((uint)(y * 5 % 256) << 8) | (uint)((x + y) * 3 % 256));
            }
        }

        return buffer;
    }
}
