using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Beam.Core.Imaging;

namespace Beam.UI.Rendering;

/// <summary>Conversions between Core <see cref="PixelBuffer"/> (BGRA, straight alpha) and Avalonia bitmaps.</summary>
internal static class BitmapConversions
{
    private static readonly Vector Dpi96 = new(96, 96);

    /// <param name="buffer">Source pixels.</param>
    /// <param name="isOpaque">Known opacity (skips a full scan); null to detect.</param>
    public static unsafe Bitmap ToBitmap(PixelBuffer buffer, bool? isOpaque = null)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var alpha = (isOpaque ?? buffer.IsFullyOpaque()) ? AlphaFormat.Opaque : AlphaFormat.Unpremul;
        fixed (byte* p = buffer.Data)
        {
            return new Bitmap(PixelFormats.Bgra8888, alpha, (nint)p, new PixelSize(buffer.Width, buffer.Height), Dpi96, buffer.Stride);
        }
    }

    /// <summary>Read a rendered bitmap back to straight-alpha BGRA.</summary>
    public static unsafe PixelBuffer ReadPixels(Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var size = bitmap.PixelSize;
        var buffer = new PixelBuffer(size.Width, size.Height);
        fixed (byte* p = buffer.Data)
        {
            bitmap.CopyPixels(new PixelRect(size), (nint)p, buffer.Data.Length, buffer.Stride);
        }

        if (bitmap.Format is { } format && format == PixelFormats.Rgba8888)
        {
            SwapRedBlue(buffer.Data);
        }

        // Render targets are premultiplied; PNG and CF_DIBV5 output use straight alpha.
        if (bitmap.AlphaFormat is null or AlphaFormat.Premul)
        {
            buffer.UnpremultiplyInPlace();
        }

        return buffer;
    }

    private static void SwapRedBlue(byte[] data)
    {
        for (var i = 0; i < data.Length; i += 4)
        {
            (data[i], data[i + 2]) = (data[i + 2], data[i]);
        }
    }
}
