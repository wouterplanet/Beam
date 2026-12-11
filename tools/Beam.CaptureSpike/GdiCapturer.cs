namespace Beam.CaptureSpike;

/// <summary>GDI BitBlt(SRCCOPY | CAPTUREBLT) of the virtual screen into a top-down 32-bpp DIB section.</summary>
internal sealed unsafe class GdiCapturer : IDisposable
{
    private nint _memDc;
    private nint _dib;
    private nint _oldBitmap;
    private nint _bits;
    private RECT _cachedBounds;

    /// <summary>On-demand capture that allocates and frees every GDI resource (no state kept between captures).</summary>
    public static CaptureFrame CaptureFresh(RECT bounds, bool captureBlt = true)
    {
        var screenDc = Native.GetDC(0);
        if (screenDc == 0)
        {
            throw new InvalidOperationException("GetDC(NULL) failed.");
        }

        nint memDc = 0;
        nint dib = 0;
        nint old = 0;
        try
        {
            memDc = Native.CreateCompatibleDC(screenDc);
            dib = CreateDib(screenDc, bounds, out var bits);
            old = Native.SelectObject(memDc, dib);
            Blt(memDc, screenDc, bounds, captureBlt);
            var frame = new CaptureFrame("GDI", bounds);
            frame.Blit(bits, bounds.Width * 4, bounds.Width, bounds.Height, bounds.Left, bounds.Top);
            return frame;
        }
        finally
        {
            if (old != 0)
            {
                Native.SelectObject(memDc, old);
            }

            if (dib != 0)
            {
                Native.DeleteObject(dib);
            }

            if (memDc != 0)
            {
                Native.DeleteDC(memDc);
            }

            Native.ReleaseDC(0, screenDc);
        }
    }

    /// <summary>Capture that keeps the memory DC and DIB section alive between captures (re-created on size change).</summary>
    public CaptureFrame CaptureReuse(RECT bounds)
    {
        var screenDc = Native.GetDC(0);
        if (screenDc == 0)
        {
            throw new InvalidOperationException("GetDC(NULL) failed.");
        }

        try
        {
            if (_memDc == 0 || _cachedBounds.Width != bounds.Width || _cachedBounds.Height != bounds.Height)
            {
                ReleaseCached();
                _memDc = Native.CreateCompatibleDC(screenDc);
                _dib = CreateDib(screenDc, bounds, out _bits);
                _oldBitmap = Native.SelectObject(_memDc, _dib);
                _cachedBounds = bounds;
            }

            Blt(_memDc, screenDc, bounds, captureBlt: true);
            var frame = new CaptureFrame("GDI (reused DC/DIB)", bounds);
            frame.Blit(_bits, bounds.Width * 4, bounds.Width, bounds.Height, bounds.Left, bounds.Top);
            return frame;
        }
        finally
        {
            Native.ReleaseDC(0, screenDc);
        }
    }

    public void Dispose() => ReleaseCached();

    private static nint CreateDib(nint screenDc, RECT bounds, out nint bits)
    {
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER),
            biWidth = bounds.Width,
            biHeight = -bounds.Height, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Native.BI_RGB,
        };
        var dib = Native.CreateDIBSection(screenDc, &bmi, Native.DIB_RGB_COLORS, out bits, 0, 0);
        if (dib == 0 || bits == 0)
        {
            throw new InvalidOperationException("CreateDIBSection failed.");
        }

        return dib;
    }

    private static void Blt(nint memDc, nint screenDc, RECT bounds, bool captureBlt)
    {
        // Source coordinates are virtual-desktop coordinates (may be negative on multi-monitor setups).
        var rop = captureBlt ? Native.SRCCOPY | Native.CAPTUREBLT : Native.SRCCOPY;
        if (!Native.BitBlt(memDc, 0, 0, bounds.Width, bounds.Height, screenDc, bounds.Left, bounds.Top, rop))
        {
            throw new InvalidOperationException($"BitBlt failed: {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}");
        }

        Native.GdiFlush();
    }

    private void ReleaseCached()
    {
        if (_memDc != 0)
        {
            Native.SelectObject(_memDc, _oldBitmap);
            Native.DeleteObject(_dib);
            Native.DeleteDC(_memDc);
            _memDc = 0;
            _dib = 0;
            _bits = 0;
        }
    }
}
