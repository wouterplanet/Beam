using Avalonia.Media.Imaging;
using Beam.Core.Annotations;
using Beam.Core.Geometry;
using Beam.Core.Imaging;

namespace Beam.UI.Rendering;

/// <summary>
/// Computes blur and pixelation patches from the original captured pixels (never from other annotations), so
/// preview and export are identical. Patches are cached per annotation value and evicted when no longer drawn.
/// </summary>
internal sealed class EffectCache
{
    private readonly PixelBuffer _source;
    private readonly Dictionary<BoxAnnotation, EffectPatch> _cache = [];

    public EffectCache(PixelBuffer source, double imageScale)
    {
        _source = source;
        var scale = Math.Max(1, imageScale);
        BlurRadius = (int)Math.Round(ImageEffects.DefaultBlurRadius * scale);
        PixelBlock = (int)Math.Round(ImageEffects.DefaultPixelBlock * scale);
    }

    public int BlurRadius { get; }

    public int PixelBlock { get; }

    public int Count => _cache.Count;

    /// <summary>Integer pixel rectangle an effect covers; rounded outward so redaction never leaves partial pixels.</summary>
    public IntRect TargetRect(BoxAnnotation annotation) => annotation.Rect.ToOuterIntRect().Intersect(_source.Bounds);

    public EffectPatch? Get(BoxAnnotation annotation)
    {
        if (annotation.BoxKind is not (AnnotationKind.Blur or AnnotationKind.Pixelate))
        {
            return null;
        }

        if (_cache.TryGetValue(annotation, out var cached))
        {
            return cached;
        }

        var rect = TargetRect(annotation);
        if (rect.IsEmpty)
        {
            return null;
        }

        var pixels = annotation.BoxKind == AnnotationKind.Blur
            ? ImageEffects.Blur(_source, rect, BlurRadius)
            : ImageEffects.Pixelate(_source, rect, PixelBlock);
        var patch = new EffectPatch(BitmapConversions.ToBitmap(pixels), rect);
        _cache[annotation] = patch;
        return patch;
    }

    /// <summary>Drop patches for annotations that no longer exist (or were superseded while dragging). Bitmaps are
    /// left to the GC because a queued render pass may still reference them.</summary>
    public void Retain(IEnumerable<Annotation> live)
    {
        ArgumentNullException.ThrowIfNull(live);
        if (_cache.Count == 0)
        {
            return;
        }

        var keep = live.OfType<BoxAnnotation>().ToHashSet();
        foreach (var key in _cache.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _cache.Remove(key);
        }
    }
}

internal sealed record EffectPatch(Bitmap Bitmap, IntRect Rect);
