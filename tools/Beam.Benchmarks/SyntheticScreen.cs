using Beam.Core.Imaging;

namespace Beam.Benchmarks;

/// <summary>
/// Deterministic screen-like test image: desktop background, window frames, anti-aliased-looking text runs and a
/// photo-like region with noise, so PNG sizes and encode times resemble real screenshots rather than flat fills.
/// </summary>
internal static class SyntheticScreen
{
    public static PixelBuffer Create(int width, int height, int seed)
    {
        var random = new Random(seed);
        var image = new PixelBuffer(width, height);
        Fill(image, 0, 0, width, height, 0xFF2B4A6F);

        var s = width / 1920.0;
        Window(image, random, (int)(60 * s), (int)(40 * s), (int)(1100 * s), (int)(900 * s), s);
        Window(image, random, (int)(980 * s), (int)(140 * s), (int)(880 * s), (int)(620 * s), s);
        Photo(image, random, (int)(1020 * s), (int)(220 * s), (int)(800 * s), (int)(500 * s));
        Fill(image, 0, height - (int)(48 * s), width, (int)(48 * s), 0xFF1C1C1C);
        return image;
    }

    private static void Window(PixelBuffer image, Random random, int x, int y, int w, int h, double s)
    {
        Fill(image, x - 1, y - 1, w + 2, h + 2, 0xFF5A5A5A);
        Fill(image, x, y, w, h, 0xFFFFFFFF);
        Fill(image, x, y, w, (int)(32 * s), 0xFFF0F0F0);
        var lineHeight = (int)Math.Max(12, 20 * s);
        var glyph = (int)Math.Max(5, 8 * s);
        for (var ly = y + (int)(50 * s); ly + lineHeight < y + h; ly += lineHeight)
        {
            var lx = x + (int)(16 * s);
            var lineEnd = x + w - (int)(16 * s) - random.Next(0, w / 3);
            while (lx < lineEnd)
            {
                var word = random.Next(2, 10);
                for (var g = 0; g < word && lx + glyph < lineEnd; g++, lx += glyph)
                {
                    Glyph(image, random, lx, ly, glyph, (int)(glyph * 1.5));
                }

                lx += glyph;
            }
        }
    }

    private static void Glyph(PixelBuffer image, Random random, int x, int y, int w, int h)
    {
        for (var gy = 0; gy < h; gy++)
        {
            for (var gx = 1; gx < w - 1; gx++)
            {
                if (random.Next(3) == 0)
                {
                    var v = (uint)random.Next(0x10, 0xC0);
                    image.SetPixel(x + gx, y + gy, 0xFF000000 | (v << 16) | (v << 8) | v);
                }
            }
        }
    }

    private static void Photo(PixelBuffer image, Random random, int x, int y, int w, int h)
    {
        for (var py = 0; py < h; py++)
        {
            for (var px = 0; px < w; px++)
            {
                var r = Clamp((px * 255 / w) + random.Next(-12, 13));
                var g = Clamp((py * 255 / h) + random.Next(-12, 13));
                var b = Clamp(((px + py) * 255 / (w + h)) + random.Next(-12, 13));
                image.SetPixel(x + px, y + py, 0xFF000000 | ((uint)r << 16) | ((uint)g << 8) | (uint)b);
            }
        }
    }

    private static int Clamp(int v) => Math.Clamp(v, 0, 255);

    private static void Fill(PixelBuffer image, int x, int y, int w, int h, uint argb)
    {
        var x0 = Math.Max(0, x);
        var y0 = Math.Max(0, y);
        var x1 = Math.Min(image.Width, x + w);
        var y1 = Math.Min(image.Height, y + h);
        for (var py = y0; py < y1; py++)
        {
            for (var px = x0; px < x1; px++)
            {
                image.SetPixel(px, py, argb);
            }
        }
    }
}
