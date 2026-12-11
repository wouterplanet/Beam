using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Beam.Core.Geometry;
using Beam.Core.Imaging;
using Beam.Core.Tests.TestDoubles;

namespace Beam.Core.Tests.Imaging;

public class PixelBufferTests
{
    [Fact]
    public void GetSetPixel_UsesArgbOverBgraBytes()
    {
        var image = new PixelBuffer(2, 1);

        image.SetPixel(1, 0, 0x80112233);

        Assert.Equal(new byte[] { 0, 0, 0, 0, 0x33, 0x22, 0x11, 0x80 }, image.Data);
        Assert.Equal(0x80112233u, image.GetPixel(1, 0));
    }

    [Fact]
    public void Crop_CopiesExactPixels()
    {
        var image = Images.Gradient(20, 10);

        var crop = image.Crop(new IntRect(3, 2, 5, 4));

        Assert.Equal(5, crop.Width);
        Assert.Equal(4, crop.Height);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 5; x++)
            {
                Assert.Equal(image.GetPixel(x + 3, y + 2), crop.GetPixel(x, y));
            }
        }

        crop.SetPixel(0, 0, 0);
        Assert.NotEqual(0u, image.GetPixel(3, 2));
    }

    [Fact]
    public void Crop_IsClippedToImage()
    {
        var image = Images.Gradient(20, 10);

        var crop = image.Crop(new IntRect(15, -5, 50, 8));

        Assert.Equal(5, crop.Width);
        Assert.Equal(3, crop.Height);
        Assert.Equal(image.GetPixel(15, 0), crop.GetPixel(0, 0));
    }

    [Fact]
    public void Crop_OutsideImageThrows()
    {
        Assert.Throws<ArgumentException>(() => Images.Gradient(4, 4).Crop(new IntRect(4, 0, 2, 2)));
    }

    [Fact]
    public void Blit_IsClipped()
    {
        var target = Images.Solid(4, 4, 0xFF000000);
        var patch = Images.Solid(3, 3, 0xFFFFFFFF);

        target.Blit(patch, new IntPoint(2, -1));

        Assert.Equal(0xFFFFFFFFu, target.GetPixel(3, 0));
        Assert.Equal(0xFFFFFFFFu, target.GetPixel(2, 1));
        Assert.Equal(0xFF000000u, target.GetPixel(1, 1));
        Assert.Equal(0xFF000000u, target.GetPixel(2, 2));
    }

    [Fact]
    public void ContentHash_DependsOnDimensionsAndPixels()
    {
        var data = new byte[64];
        var a = new PixelBuffer(4, 4, (byte[])data.Clone());
        var b = new PixelBuffer(2, 8, (byte[])data.Clone());
        var c = new PixelBuffer(4, 4, (byte[])data.Clone());

        Assert.Equal(a.ComputeContentHash(), c.ComputeContentHash());
        Assert.NotEqual(a.ComputeContentHash(), b.ComputeContentHash());
        c.SetPixel(3, 3, 1);
        Assert.NotEqual(a.ComputeContentHash(), c.ComputeContentHash());
    }

    [Fact]
    public void Unpremultiply_RestoresStraightAlpha()
    {
        var image = new PixelBuffer(1, 1, [50, 100, 128, 128]);

        image.UnpremultiplyInPlace();

        Assert.Equal(new byte[] { 100, 199, 255, 128 }, image.Data);
    }
}

public class PngCodecTests
{
    [Fact]
    public void RoundTrip_OpaqueIsPixelExactAndUsesRgb()
    {
        var image = Images.Gradient(37, 23);

        var png = PngCodec.Encode(image);
        var decoded = PngCodec.Decode(png);

        Assert.Equal(2, png[25]);
        Assert.Equal(image.Width, decoded.Width);
        Assert.Equal(image.Height, decoded.Height);
        Assert.Equal(image.Data, decoded.Data);
    }

    [Fact]
    public void RoundTrip_PreservesStraightAlphaIncludingTransparentColor()
    {
        var image = Images.Gradient(17, 9);
        image.SetPixel(0, 0, 0x00FF00FF);
        image.SetPixel(5, 5, 0x01020304);
        image.SetPixel(16, 8, 0x80808080);

        var png = PngCodec.Encode(image, PngCompression.Optimal);
        var decoded = PngCodec.Decode(png);

        Assert.Equal(6, png[25]);
        Assert.Equal(image.Data, decoded.Data);
    }

    [Fact]
    public void Encode_WritesOnlyCriticalChunksWithValidCrc()
    {
        var png = PngCodec.Encode(Images.Gradient(8, 8));

        Assert.Equal(new[] { "IHDR", "IDAT", "IEND" }, PngCodec.ListChunks(png));
        var pos = 8;
        while (pos < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
            var stored = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos + 8 + length));
            Assert.Equal(Crc32(png.AsSpan(pos + 4, length + 4)), stored);
            pos += 12 + length;
        }
    }

    [Fact]
    public void ReadSize_ReadsHeader()
    {
        Assert.Equal((31, 7), PngCodec.ReadSize(PngCodec.Encode(Images.Gradient(31, 7))));
    }

    [Fact]
    public void Decode_RejectsBadSignature()
    {
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(Encoding.ASCII.GetBytes("GIF89a not a png file")));
    }

    [Fact]
    public void Decode_RejectsTruncatedFile()
    {
        var png = PngCodec.Encode(Images.Gradient(8, 8));

        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(png.AsSpan(0, png.Length - 12)));
    }

    [Fact]
    public void Decode_RejectsSixteenBitImages()
    {
        var png = BuildPng(1, 1, 16, 0, [0, 0, 0]);

        Assert.Throws<NotSupportedException>(() => PngCodec.Decode(png));
    }

    [Fact]
    public void Decode_GrayscaleWithAverageAndPaethFilters()
    {
        byte[] raw =
        [
            0, 10, 20, 30,
            3, 10, 8, 8,
            4, 25, 221, 195,
        ];

        var image = PngCodec.Decode(BuildPng(3, 3, 8, 0, raw));

        byte[][] expected = [[10, 20, 30], [15, 25, 35], [40, 5, 200]];
        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 3; x++)
            {
                var v = (uint)expected[y][x];
                Assert.Equal(0xFF000000u | (v << 16) | (v << 8) | v, image.GetPixel(x, y));
            }
        }
    }

    [Fact]
    public void Decode_PaletteWithTransparency()
    {
        var png = BuildPng(2, 1, 8, 3, [0, 0, 1], ("PLTE", [255, 0, 0, 0, 255, 0]), ("tRNS", [128]));

        var image = PngCodec.Decode(png);

        Assert.Equal(0x80FF0000u, image.GetPixel(0, 0));
        Assert.Equal(0xFF00FF00u, image.GetPixel(1, 0));
    }

    [Fact]
    public void Decode_GrayAlpha()
    {
        var image = PngCodec.Decode(BuildPng(1, 1, 8, 4, [0, 100, 50]));

        Assert.Equal(0x32646464u, image.GetPixel(0, 0));
    }

    private static byte[] BuildPng(int width, int height, byte bitDepth, byte colorType, byte[] raw, params (string Type, byte[] Data)[] extra)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        WriteChunk(ms, "IHDR", ihdr);
        foreach (var (type, data) in extra)
        {
            WriteChunk(ms, type, data);
        }

        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true))
        {
            zs.Write(raw);
        }

        WriteChunk(ms, "IDAT", z.ToArray());
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
        Encoding.ASCII.GetBytes(type, header.AsSpan(4));
        s.Write(header);
        s.Write(data);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32([.. header.AsSpan(4).ToArray(), .. data]));
        s.Write(crc);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}

public class ImageEffectsTests
{
    private static PixelBuffer Checkerboard(int width, int height)
    {
        var image = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                image.SetPixel(x, y, ((x + y) & 1) == 0 ? 0xFFFFFFFF : 0xFF000000);
            }
        }

        return image;
    }

    private static void AssertOnlyInsideChanged(PixelBuffer before, PixelBuffer after, IntRect rect)
    {
        var changedInside = 0;
        for (var y = 0; y < before.Height; y++)
        {
            for (var x = 0; x < before.Width; x++)
            {
                var same = before.GetPixel(x, y) == after.GetPixel(x, y);
                if (rect.Contains(new IntPoint(x, y)))
                {
                    changedInside += same ? 0 : 1;
                }
                else
                {
                    Assert.True(same, $"Pixel {x},{y} outside {rect} changed.");
                }
            }
        }

        Assert.True(changedInside > rect.Area / 2, $"Only {changedInside} pixels changed inside {rect}.");
    }

    [Fact]
    public void Blur_ChangesOnlyPixelsInsideRectAndIsDeterministic()
    {
        var source = Checkerboard(60, 40);
        var original = source.Clone();
        var rect = new IntRect(10, 8, 25, 20);

        var patch = ImageEffects.Blur(source, rect, 4);
        var again = ImageEffects.Blur(source, rect, 4);

        Assert.Equal(original.Data, source.Data);
        Assert.Equal((rect.Width, rect.Height), (patch.Width, patch.Height));
        Assert.Equal(patch.Data, again.Data);

        var composed = source.Clone();
        composed.Blit(patch, rect.TopLeft);
        AssertOnlyInsideChanged(original, composed, rect);
    }

    [Fact]
    public void Blur_OfSolidColorIsUnchanged()
    {
        var source = Images.Solid(30, 30, 0xFF3478F6);

        var patch = ImageEffects.Blur(source, new IntRect(5, 5, 10, 10));

        Assert.All(Enumerable.Range(0, 100), i => Assert.Equal(0xFF3478F6u, patch.GetPixel(i % 10, i / 10)));
    }

    [Fact]
    public void Blur_ClipsRectToImage()
    {
        var patch = ImageEffects.Blur(Checkerboard(20, 20), new IntRect(15, -5, 20, 10));

        Assert.Equal((5, 5), (patch.Width, patch.Height));
    }

    [Fact]
    public void Effects_RectOutsideImageThrows()
    {
        var source = Checkerboard(10, 10);

        Assert.Throws<ArgumentException>(() => ImageEffects.Blur(source, new IntRect(20, 20, 5, 5)));
        Assert.Throws<ArgumentException>(() => ImageEffects.Pixelate(source, new IntRect(-10, 0, 5, 5)));
    }

    [Fact]
    public void Pixelate_ChangesOnlyPixelsInsideRectAndIsDeterministic()
    {
        var source = Images.Gradient(64, 48);
        var original = source.Clone();
        var rect = new IntRect(7, 5, 30, 20);

        var patch = ImageEffects.Pixelate(source, rect, 6);

        Assert.Equal(original.Data, source.Data);
        Assert.Equal(patch.Data, ImageEffects.Pixelate(source, rect, 6).Data);
        var composed = source.Clone();
        composed.Blit(patch, rect.TopLeft);
        AssertOnlyInsideChanged(original, composed, rect);
    }

    [Fact]
    public void Pixelate_FillsEachBlockWithItsAverageIncludingPartialBlocks()
    {
        var source = Images.Gradient(5, 3);
        var patch = ImageEffects.Pixelate(source, source.Bounds, 2);

        AssertBlock(source, patch, new IntRect(0, 0, 2, 2));
        AssertBlock(source, patch, new IntRect(2, 0, 2, 2));
        AssertBlock(source, patch, new IntRect(4, 0, 1, 2));
        AssertBlock(source, patch, new IntRect(0, 2, 2, 1));
        AssertBlock(source, patch, new IntRect(4, 2, 1, 1));
    }

    [Fact]
    public void Redaction_SolidFillRetainsNoSourceInformation()
    {
        var rect = new IntRect(4, 4, 10, 6);
        var a = Images.Gradient(20, 20);
        var b = Checkerboard(20, 20);

        foreach (var image in new[] { a, b })
        {
            image.Blit(ImageEffects.SolidFill(rect.Width, rect.Height, 0xFF101418), rect.TopLeft);
        }

        Assert.Equal(a.Crop(rect).Data, b.Crop(rect).Data);
        Assert.All(Enumerable.Range(0, 60), i => Assert.Equal(0xFF101418u, a.GetPixel(rect.X + (i % 10), rect.Y + (i / 10))));
        Assert.Equal(a.Crop(rect).Data, PngCodec.Decode(PngCodec.Encode(a)).Crop(rect).Data);
    }

    [Fact]
    public void PolygonMask_ClearsPixelsOutsidePolygon()
    {
        var image = Images.Solid(10, 10, 0xFFFFFFFF);
        var origin = new PointD(100, 200);
        PointD[] triangle = [new(100, 200), new(120, 200), new(100, 210)];

        ImageEffects.ApplyPolygonMask(image, triangle, origin);

        for (var y = 0; y < 10; y++)
        {
            for (var x = 0; x < 10; x++)
            {
                var inside = x + 0.5 + (2 * (y + 0.5)) < 20;
                Assert.Equal(inside ? 0xFFFFFFFFu : 0u, image.GetPixel(x, y));
            }
        }
    }

    [Fact]
    public void PolygonMask_WithFewerThanThreePointsClearsEverything()
    {
        var image = Images.Solid(4, 4, 0xFFFFFFFF);

        ImageEffects.ApplyPolygonMask(image, [new PointD(0, 0), new PointD(4, 4)], default);

        Assert.All(image.Data, b => Assert.Equal(0, b));
    }

    private static void AssertBlock(PixelBuffer source, PixelBuffer patch, IntRect block)
    {
        for (var c = 0; c < 4; c++)
        {
            long sum = 0;
            for (var y = block.Top; y < block.Bottom; y++)
            {
                for (var x = block.Left; x < block.Right; x++)
                {
                    sum += source.Data[(y * source.Stride) + (x * 4) + c];
                }
            }

            var expected = (byte)(sum / block.Area);
            for (var y = block.Top; y < block.Bottom; y++)
            {
                for (var x = block.Left; x < block.Right; x++)
                {
                    Assert.Equal(expected, patch.Data[(y * patch.Stride) + (x * 4) + c]);
                }
            }
        }
    }
}
