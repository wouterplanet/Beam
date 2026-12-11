using System.Buffers.Binary;
using Beam.Core.Imaging;

namespace Beam.Infrastructure.Clipboard;

/// <summary>Bitmap payloads for the Windows clipboard (see docs/adr/0006-clipboard.md).</summary>
internal static class ClipboardImageEncoder
{
    public const int BitmapV5HeaderSize = 124;
    public const int BitmapInfoHeaderSize = 40;
    private const uint BiRgb = 0;
    private const uint BiBitfields = 3;
    private const uint LcsSrgb = 0x73524742;
    private const uint LcsGmImages = 4;

    /// <summary>CF_DIBV5: BITMAPV5HEADER with BI_BITFIELDS masks (straight alpha), bottom-up 32-bit rows.</summary>
    public static byte[] EncodeDibV5(PixelBuffer image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var pixels = image.Width * image.Height * 4;
        var data = new byte[BitmapV5HeaderSize + pixels];
        var h = data.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(h[0..], BitmapV5HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..], image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(h[8..], image.Height);
        BinaryPrimitives.WriteUInt16LittleEndian(h[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(h[14..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], BiBitfields);
        BinaryPrimitives.WriteUInt32LittleEndian(h[20..], (uint)pixels);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], 3780);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], 3780);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(h[44..], 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(h[48..], 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(h[52..], 0xFF000000);
        BinaryPrimitives.WriteUInt32LittleEndian(h[56..], LcsSrgb);
        BinaryPrimitives.WriteUInt32LittleEndian(h[108..], LcsGmImages);
        CopyBottomUp(image, data.AsSpan(BitmapV5HeaderSize), compositeOnWhite: false);
        return data;
    }

    /// <summary>CF_DIB: BITMAPINFOHEADER, BI_RGB 32-bit, composited on white so consumers ignoring alpha see correct pixels.</summary>
    public static byte[] EncodeDib(PixelBuffer image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var pixels = image.Width * image.Height * 4;
        var data = new byte[BitmapInfoHeaderSize + pixels];
        var h = data.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(h[0..], BitmapInfoHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..], image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(h[8..], image.Height);
        BinaryPrimitives.WriteUInt16LittleEndian(h[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(h[14..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], BiRgb);
        BinaryPrimitives.WriteUInt32LittleEndian(h[20..], (uint)pixels);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], 3780);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], 3780);
        CopyBottomUp(image, data.AsSpan(BitmapInfoHeaderSize), compositeOnWhite: true);
        return data;
    }

    private static void CopyBottomUp(PixelBuffer image, Span<byte> target, bool compositeOnWhite)
    {
        var stride = image.Stride;
        for (var y = 0; y < image.Height; y++)
        {
            var src = image.Row(y);
            var dst = target.Slice((image.Height - 1 - y) * stride, stride);
            src.CopyTo(dst);
            if (!compositeOnWhite)
            {
                continue;
            }

            for (var i = 0; i < stride; i += 4)
            {
                var a = dst[i + 3];
                if (a == 255)
                {
                    continue;
                }

                var inv = 255 - a;
                dst[i] = (byte)(((dst[i] * a) + (255 * inv) + 127) / 255);
                dst[i + 1] = (byte)(((dst[i + 1] * a) + (255 * inv) + 127) / 255);
                dst[i + 2] = (byte)(((dst[i + 2] * a) + (255 * inv) + 127) / 255);
                dst[i + 3] = 255;
            }
        }
    }
}
