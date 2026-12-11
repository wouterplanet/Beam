using Beam.Core.Geometry;

namespace Beam.Core.Imaging;

/// <summary>
/// Pixel effects used by blur, pixelation and opaque redaction annotations. Each method returns a new
/// patch the size of the (clipped) target rectangle, computed only from the supplied source pixels.
/// Blur and pixelation are obfuscation, not secure redaction; <see cref="SolidFill"/> fully replaces pixels.
/// </summary>
public static class ImageEffects
{
    public const int DefaultBlurRadius = 8;
    public const int DefaultPixelBlock = 12;

    public static PixelBuffer SolidFill(int width, int height, uint argb)
    {
        var patch = new PixelBuffer(width, height);
        byte b = (byte)argb, g = (byte)(argb >> 8), r = (byte)(argb >> 16), a = (byte)(argb >> 24);
        var d = patch.Data;
        for (var i = 0; i < d.Length; i += 4)
        {
            d[i] = b;
            d[i + 1] = g;
            d[i + 2] = r;
            d[i + 3] = a;
        }

        return patch;
    }

    public static PixelBuffer Pixelate(PixelBuffer source, IntRect rect, int blockSize = DefaultPixelBlock)
    {
        ArgumentNullException.ThrowIfNull(source);
        blockSize = Math.Max(2, blockSize);
        var r = rect.Intersect(source.Bounds);
        if (r.IsEmpty)
        {
            throw new ArgumentException("Effect rectangle is outside the image.", nameof(rect));
        }

        var patch = new PixelBuffer(r.Width, r.Height);
        for (var by = 0; by < r.Height; by += blockSize)
        {
            var bh = Math.Min(blockSize, r.Height - by);
            for (var bx = 0; bx < r.Width; bx += blockSize)
            {
                var bw = Math.Min(blockSize, r.Width - bx);
                long sb = 0, sg = 0, sr = 0, sa = 0;
                for (var y = 0; y < bh; y++)
                {
                    var row = source.Row(r.Y + by + y);
                    for (var x = 0; x < bw; x++)
                    {
                        var i = (r.X + bx + x) * 4;
                        sb += row[i];
                        sg += row[i + 1];
                        sr += row[i + 2];
                        sa += row[i + 3];
                    }
                }

                var n = bw * bh;
                byte ab = (byte)(sb / n), ag = (byte)(sg / n), ar = (byte)(sr / n), aa = (byte)(sa / n);
                for (var y = 0; y < bh; y++)
                {
                    var row = patch.Row(by + y);
                    for (var x = 0; x < bw; x++)
                    {
                        var i = (bx + x) * 4;
                        row[i] = ab;
                        row[i + 1] = ag;
                        row[i + 2] = ar;
                        row[i + 3] = aa;
                    }
                }
            }
        }

        return patch;
    }

    /// <summary>Approximate Gaussian blur: three separable box-blur passes, sampling outside the rectangle for smooth edges.</summary>
    public static PixelBuffer Blur(PixelBuffer source, IntRect rect, int radius = DefaultBlurRadius)
    {
        ArgumentNullException.ThrowIfNull(source);
        radius = Math.Max(1, radius);
        var r = rect.Intersect(source.Bounds);
        if (r.IsEmpty)
        {
            throw new ArgumentException("Effect rectangle is outside the image.", nameof(rect));
        }

        var region = r.Inflate(radius * 3).Intersect(source.Bounds);
        var work = source.Crop(region);
        var tmp = new byte[work.Data.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            BoxHorizontal(work.Data, tmp, work.Width, work.Height, radius);
            BoxVertical(tmp, work.Data, work.Width, work.Height, radius);
        }

        return work.Crop(r.Offset(-region.X, -region.Y));
    }

    /// <summary>Make pixels whose centers fall outside the polygon fully transparent (even-odd rule).</summary>
    public static void ApplyPolygonMask(PixelBuffer image, IReadOnlyList<PointD> polygon, PointD imageOrigin)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(polygon);
        if (polygon.Count < 3)
        {
            Array.Clear(image.Data);
            return;
        }

        var xs = new List<double>(16);
        for (var y = 0; y < image.Height; y++)
        {
            var cy = imageOrigin.Y + y + 0.5;
            xs.Clear();
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                if ((a.Y <= cy && b.Y > cy) || (b.Y <= cy && a.Y > cy))
                {
                    xs.Add(a.X + ((cy - a.Y) / (b.Y - a.Y) * (b.X - a.X)));
                }
            }

            xs.Sort();
            var row = image.Row(y);
            var inside = 0;
            for (var x = 0; x < image.Width; x++)
            {
                var cx = imageOrigin.X + x + 0.5;
                while (inside < xs.Count && xs[inside] <= cx)
                {
                    inside++;
                }

                if ((inside & 1) == 0)
                {
                    row.Slice(x * 4, 4).Clear();
                }
            }
        }
    }

    private static void BoxHorizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        var div = (2 * r) + 1;
        for (var y = 0; y < h; y++)
        {
            var rowStart = y * w * 4;
            for (var c = 0; c < 4; c++)
            {
                var sum = 0;
                for (var k = -r; k <= r; k++)
                {
                    sum += src[rowStart + (Math.Clamp(k, 0, w - 1) * 4) + c];
                }

                for (var x = 0; x < w; x++)
                {
                    dst[rowStart + (x * 4) + c] = (byte)(sum / div);
                    var add = Math.Min(x + r + 1, w - 1);
                    var remove = Math.Max(x - r, 0);
                    sum += src[rowStart + (add * 4) + c] - src[rowStart + (remove * 4) + c];
                }
            }
        }
    }

    private static void BoxVertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        var div = (2 * r) + 1;
        var stride = w * 4;
        for (var x = 0; x < w; x++)
        {
            for (var c = 0; c < 4; c++)
            {
                var col = (x * 4) + c;
                var sum = 0;
                for (var k = -r; k <= r; k++)
                {
                    sum += src[(Math.Clamp(k, 0, h - 1) * stride) + col];
                }

                for (var y = 0; y < h; y++)
                {
                    dst[(y * stride) + col] = (byte)(sum / div);
                    var add = Math.Min(y + r + 1, h - 1);
                    var remove = Math.Max(y - r, 0);
                    sum += src[(add * stride) + col] - src[(remove * stride) + col];
                }
            }
        }
    }
}
