using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Beam.Core.Capture;
using Beam.Core.Imaging;

namespace Beam.UI.Rendering;

/// <summary>
/// Produces the export image (EDT-07): source pixels of the region, annotation layer and optional watermark,
/// with the freeform mask applied. Overlay chrome is never part of this pipeline.
/// Must run on the UI thread (uses Avalonia's renderer).
/// </summary>
internal static class ImageFlattener
{
    private static readonly Vector Dpi96 = new(96, 96);

    public static PixelBuffer Flatten(PixelBuffer source, Bitmap sourceBitmap, bool sourceIsOpaque, EditorState state, WatermarkSpec? watermark, EffectCache effects)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(state);
        var b = state.Region.Bounds.Intersect(source.Bounds);
        if (b.IsEmpty)
        {
            throw new InvalidOperationException("The selection is outside the captured image.");
        }

        PixelBuffer result;
        if (state.Annotations.IsEmpty && watermark is null)
        {
            // Fast path: an exact copy of the captured pixels.
            result = source.Crop(b);
        }
        else
        {
            using var target = new RenderTargetBitmap(new PixelSize(b.Width, b.Height), Dpi96);
            using (var context = target.CreateDrawingContext(true))
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            using (context.PushTransform(Matrix.CreateTranslation(-b.X, -b.Y)))
            {
                var area = AnnotationRenderer.ToRect(b);
                context.DrawImage(sourceBitmap, area, area);
                AnnotationRenderer.DrawAnnotations(context, state.Annotations, effects);
                if (watermark is not null)
                {
                    AnnotationRenderer.DrawWatermark(context, watermark, b);
                }
            }

            result = BitmapConversions.ReadPixels(target);
            if (sourceIsOpaque)
            {
                ForceOpaque(result);
            }
        }

        if (state.Region.IsFreeform)
        {
            ImageEffects.ApplyPolygonMask(result, state.Region.Polygon, b.TopLeft.ToPointD());
        }

        return result;
    }

    /// <summary>Screen captures are opaque; remove rounding noise in the alpha channel after the premultiplied round trip.</summary>
    private static void ForceOpaque(PixelBuffer buffer)
    {
        var d = buffer.Data;
        for (var i = 3; i < d.Length; i += 4)
        {
            d[i] = 255;
        }
    }
}
