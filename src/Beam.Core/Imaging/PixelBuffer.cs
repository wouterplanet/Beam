using System.Security.Cryptography;
using Beam.Core.Geometry;

namespace Beam.Core.Imaging;

/// <summary>
/// 32-bit BGRA pixel buffer with straight (non-premultiplied) alpha, top-down rows, stride = width * 4.
/// This is the platform-neutral image representation used for capture, effects and encoding.
/// </summary>
public sealed class PixelBuffer
{
    public PixelBuffer(int width, int height)
        : this(width, height, new byte[checked(width * height * 4)])
    {
    }

    public PixelBuffer(int width, int height, byte[] data)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < width * height * 4)
        {
            throw new ArgumentException("Pixel data is smaller than width * height * 4.", nameof(data));
        }

        Width = width;
        Height = height;
        Data = data;
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;
    public byte[] Data { get; }
    public IntRect Bounds => new(0, 0, Width, Height);

    public Span<byte> Row(int y) => Data.AsSpan(y * Stride, Stride);

    /// <summary>Pixel as 0xAARRGGBB.</summary>
    public uint GetPixel(int x, int y)
    {
        var i = (y * Stride) + (x * 4);
        return (uint)(Data[i] | (Data[i + 1] << 8) | (Data[i + 2] << 16) | (Data[i + 3] << 24));
    }

    public void SetPixel(int x, int y, uint argb)
    {
        var i = (y * Stride) + (x * 4);
        Data[i] = (byte)argb;
        Data[i + 1] = (byte)(argb >> 8);
        Data[i + 2] = (byte)(argb >> 16);
        Data[i + 3] = (byte)(argb >> 24);
    }

    public PixelBuffer Clone() => new(Width, Height, (byte[])Data.Clone());

    /// <summary>Copy of the intersection of <paramref name="rect"/> with the image bounds.</summary>
    public PixelBuffer Crop(IntRect rect)
    {
        var r = rect.Intersect(Bounds);
        if (r.IsEmpty)
        {
            throw new ArgumentException("Crop rectangle does not intersect the image.", nameof(rect));
        }

        var result = new PixelBuffer(r.Width, r.Height);
        for (var y = 0; y < r.Height; y++)
        {
            Data.AsSpan(((r.Y + y) * Stride) + (r.X * 4), r.Width * 4).CopyTo(result.Row(y));
        }

        return result;
    }

    /// <summary>Copy <paramref name="patch"/> into this buffer at the given position (clipped).</summary>
    public void Blit(PixelBuffer patch, IntPoint at)
    {
        var target = new IntRect(at.X, at.Y, patch.Width, patch.Height).Intersect(Bounds);
        for (var y = target.Top; y < target.Bottom; y++)
        {
            var srcX = target.X - at.X;
            var srcY = y - at.Y;
            patch.Data.AsSpan((srcY * patch.Stride) + (srcX * 4), target.Width * 4)
                .CopyTo(Data.AsSpan((y * Stride) + (target.X * 4)));
        }
    }

    public bool IsFullyOpaque()
    {
        for (var i = 3; i < Width * Height * 4; i += 4)
        {
            if (Data[i] != 255)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>SHA-256 over dimensions and pixels; used to deduplicate identical exports.</summary>
    public string ComputeContentHash()
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[8];
        BitConverter.TryWriteBytes(header[..4], Width);
        BitConverter.TryWriteBytes(header[4..], Height);
        sha.AppendData(header);
        sha.AppendData(Data, 0, Width * Height * 4);
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>Convert premultiplied BGRA (as produced by GPU/Skia render targets) to straight alpha in place.</summary>
    public void UnpremultiplyInPlace()
    {
        var d = Data;
        for (var i = 0; i < Width * Height * 4; i += 4)
        {
            var a = d[i + 3];
            if (a is 255 or 0)
            {
                continue;
            }

            d[i] = (byte)Math.Min(255, ((d[i] * 255) + (a / 2)) / a);
            d[i + 1] = (byte)Math.Min(255, ((d[i + 1] * 255) + (a / 2)) / a);
            d[i + 2] = (byte)Math.Min(255, ((d[i + 2] * 255) + (a / 2)) / a);
        }
    }
}
