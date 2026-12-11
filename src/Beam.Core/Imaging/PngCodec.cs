using System.Buffers.Binary;
using System.IO.Compression;

namespace Beam.Core.Imaging;

public enum PngCompression
{
    /// <summary>Lowest latency; used on the interactive clipboard path.</summary>
    Fastest,

    /// <summary>Smaller files; used for background saving.</summary>
    Optimal,
}

/// <summary>
/// Minimal PNG encoder/decoder. The encoder writes only IHDR, IDAT and IEND chunks, so exported files
/// never contain metadata (EXP-04). The decoder supports non-interlaced 8-bit images of all color types.
/// </summary>
public static class PngCodec
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Encode(PixelBuffer image, PngCompression compression = PngCompression.Fastest)
    {
        ArgumentNullException.ThrowIfNull(image);
        var opaque = image.IsFullyOpaque();
        var channels = opaque ? 3 : 4;
        var rowBytes = image.Width * channels;

        using var output = new MemoryStream((image.Width * image.Height) + 1024);
        output.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], image.Height);
        ihdr[8] = 8;
        ihdr[9] = (byte)(opaque ? 2 : 6);
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(output, "IHDR"u8, ihdr);

        using var idat = new MemoryStream();
        var level = compression == PngCompression.Fastest ? CompressionLevel.Fastest : CompressionLevel.Optimal;
        using (var z = new ZLibStream(idat, level, leaveOpen: true))
        {
            var prev = new byte[rowBytes];
            var cur = new byte[rowBytes];
            var filtered = new byte[rowBytes + 1];
            for (var y = 0; y < image.Height; y++)
            {
                var src = image.Row(y);
                if (opaque)
                {
                    for (int x = 0, s = 0, d = 0; x < image.Width; x++, s += 4, d += 3)
                    {
                        cur[d] = src[s + 2];
                        cur[d + 1] = src[s + 1];
                        cur[d + 2] = src[s];
                    }
                }
                else
                {
                    for (int x = 0, s = 0; x < image.Width; x++, s += 4)
                    {
                        cur[s] = src[s + 2];
                        cur[s + 1] = src[s + 1];
                        cur[s + 2] = src[s];
                        cur[s + 3] = src[s + 3];
                    }
                }

                // Up filter for all rows after the first, Sub for the first: cheap and effective for UI screenshots.
                if (y == 0)
                {
                    filtered[0] = 1;
                    for (var i = 0; i < rowBytes; i++)
                    {
                        filtered[i + 1] = (byte)(cur[i] - (i >= channels ? cur[i - channels] : 0));
                    }
                }
                else
                {
                    filtered[0] = 2;
                    for (var i = 0; i < rowBytes; i++)
                    {
                        filtered[i + 1] = (byte)(cur[i] - prev[i]);
                    }
                }

                z.Write(filtered);
                (prev, cur) = (cur, prev);
            }
        }

        WriteChunk(output, "IDAT"u8, idat.GetBuffer().AsSpan(0, (int)idat.Length));
        WriteChunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    public static PixelBuffer Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(Signature))
        {
            throw new InvalidDataException("Not a PNG file.");
        }

        int width = 0, height = 0, bitDepth = 0, colorType = -1, interlace = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        using var idat = new MemoryStream();
        var pos = 8;
        var sawEnd = false;
        while (pos + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png[pos..]);
            if (length < 0 || pos + 12 + length > png.Length)
            {
                throw new InvalidDataException("Corrupt PNG chunk.");
            }

            var type = png.Slice(pos + 4, 4);
            var data = png.Slice(pos + 8, length);
            if (type.SequenceEqual("IHDR"u8))
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                bitDepth = data[8];
                colorType = data[9];
                interlace = data[12];
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = data.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                transparency = data.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                idat.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                sawEnd = true;
                break;
            }

            pos += 12 + length;
        }

        if (!sawEnd || width <= 0 || height <= 0)
        {
            throw new InvalidDataException("Incomplete PNG file.");
        }

        if (bitDepth != 8 || interlace != 0)
        {
            throw new NotSupportedException("Only 8-bit non-interlaced PNG images are supported.");
        }

        var channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => throw new InvalidDataException("Unsupported PNG color type."),
        };

        var rowBytes = width * channels;
        var raw = new byte[(long)(rowBytes + 1) * height];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            z.ReadExactly(raw);
        }

        var result = new PixelBuffer(width, height);
        var prev = new byte[rowBytes];
        var cur = new byte[rowBytes];
        for (var y = 0; y < height; y++)
        {
            var offset = y * (rowBytes + 1);
            var filter = raw[offset];
            Array.Copy(raw, offset + 1, cur, 0, rowBytes);
            Unfilter(filter, cur, prev, channels);
            var dst = result.Row(y);
            for (var x = 0; x < width; x++)
            {
                byte r, g, b, a = 255;
                switch (colorType)
                {
                    case 0:
                        r = g = b = cur[x];
                        break;
                    case 2:
                        r = cur[x * 3];
                        g = cur[(x * 3) + 1];
                        b = cur[(x * 3) + 2];
                        break;
                    case 3:
                        var idx = cur[x];
                        if (palette is null || (idx * 3) + 2 >= palette.Length)
                        {
                            throw new InvalidDataException("Invalid PNG palette index.");
                        }

                        r = palette[idx * 3];
                        g = palette[(idx * 3) + 1];
                        b = palette[(idx * 3) + 2];
                        if (transparency is not null && idx < transparency.Length)
                        {
                            a = transparency[idx];
                        }

                        break;
                    case 4:
                        r = g = b = cur[x * 2];
                        a = cur[(x * 2) + 1];
                        break;
                    default:
                        r = cur[x * 4];
                        g = cur[(x * 4) + 1];
                        b = cur[(x * 4) + 2];
                        a = cur[(x * 4) + 3];
                        break;
                }

                dst[x * 4] = b;
                dst[(x * 4) + 1] = g;
                dst[(x * 4) + 2] = r;
                dst[(x * 4) + 3] = a;
            }

            (prev, cur) = (cur, prev);
        }

        return result;
    }

    /// <summary>Reads width/height from the IHDR chunk without decoding pixels.</summary>
    public static (int Width, int Height) ReadSize(ReadOnlySpan<byte> png)
    {
        if (png.Length < 24 || !png[..8].SequenceEqual(Signature) || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            throw new InvalidDataException("Not a PNG file.");
        }

        return (BinaryPrimitives.ReadInt32BigEndian(png[16..]), BinaryPrimitives.ReadInt32BigEndian(png[20..]));
    }

    /// <summary>Returns the chunk type names in file order (used to verify metadata stripping).</summary>
    public static IReadOnlyList<string> ListChunks(ReadOnlySpan<byte> png)
    {
        var list = new List<string>();
        var pos = 8;
        while (pos + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png[pos..]);
            list.Add(System.Text.Encoding.ASCII.GetString(png.Slice(pos + 4, 4)));
            pos += 12 + length;
        }

        return list;
    }

    private static void Unfilter(byte filter, byte[] cur, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0:
                return;
            case 1:
                for (var i = bpp; i < cur.Length; i++)
                {
                    cur[i] = (byte)(cur[i] + cur[i - bpp]);
                }

                return;
            case 2:
                for (var i = 0; i < cur.Length; i++)
                {
                    cur[i] = (byte)(cur[i] + prev[i]);
                }

                return;
            case 3:
                for (var i = 0; i < cur.Length; i++)
                {
                    var left = i >= bpp ? cur[i - bpp] : 0;
                    cur[i] = (byte)(cur[i] + ((left + prev[i]) >> 1));
                }

                return;
            case 4:
                for (var i = 0; i < cur.Length; i++)
                {
                    int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    var pred = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
                    cur[i] = (byte)(cur[i] + pred);
                }

                return;
            default:
                throw new InvalidDataException("Invalid PNG filter type.");
        }
    }

    private static void WriteChunk(Stream s, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        s.Write(buf);
        s.Write(type);
        s.Write(data);
        var crc = UpdateCrc(0xFFFFFFFFu, type);
        crc = UpdateCrc(crc, data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(buf, crc);
        s.Write(buf);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
