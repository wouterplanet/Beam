using System.Diagnostics;
using Beam.Core.Capture;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Infrastructure.Native;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Capture;

/// <summary>
/// Captures the full virtual desktop with one GDI BitBlt (SRCCOPY | CAPTUREBLT) into a top-down 32-bit DIB.
/// See docs/adr/0002-capture-api.md for the evaluation of GDI, DXGI Desktop Duplication and Windows.Graphics.Capture.
/// </summary>
public sealed unsafe class GdiScreenCaptureService : IScreenCaptureService
{
    private readonly ILogger<GdiScreenCaptureService> _logger;
    private readonly IClock _clock;

    public GdiScreenCaptureService(IClock clock, ILogger<GdiScreenCaptureService> logger)
    {
        _clock = clock;
        _logger = logger;
    }

    public DesktopSnapshot CaptureDesktop()
    {
        var sw = Stopwatch.StartNew();
        var bounds = DesktopLayoutReader.GetVirtualBounds();
        var image = CaptureRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        var bitsMs = sw.Elapsed.TotalMilliseconds;
        var monitors = DesktopLayoutReader.GetMonitors();
        var windows = DesktopLayoutReader.GetWindows(bounds);
        _logger.LogDebug("GDI capture {Width}x{Height} in {Bits:F1} ms (+layout {Total:F1} ms), {Monitors} monitors, {Windows} windows",
            bounds.Width, bounds.Height, bitsMs, sw.Elapsed.TotalMilliseconds, monitors.Count, windows.Count);
        return new DesktopSnapshot(image, bounds, monitors, windows, _clock.Now, "gdi");
    }

    internal static PixelBuffer CaptureRect(int x, int y, int width, int height)
    {
        var screenDc = Win32.GetDC(0);
        if (screenDc == 0)
        {
            throw new InvalidOperationException("GetDC failed; the desktop may be locked or a secure desktop is active.");
        }

        nint memDc = 0, bitmap = 0, old = 0;
        try
        {
            memDc = Win32.CreateCompatibleDC(screenDc);
            var header = new BITMAPINFOHEADER
            {
                Size = (uint)sizeof(BITMAPINFOHEADER),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
            };
            bitmap = Win32.CreateDIBSection(screenDc, &header, 0, out var bits, 0, 0);
            if (bitmap == 0 || bits == null)
            {
                throw new InvalidOperationException("CreateDIBSection failed.");
            }

            old = Win32.SelectObject(memDc, bitmap);
            if (!Win32.BitBlt(memDc, 0, 0, width, height, screenDc, x, y, Win32.SRCCOPY | Win32.CAPTUREBLT))
            {
                throw new InvalidOperationException($"BitBlt failed (error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
            }

            var buffer = new PixelBuffer(width, height);
            new ReadOnlySpan<byte>(bits, width * height * 4).CopyTo(buffer.Data);

            // GDI leaves the alpha channel undefined; screen pixels are opaque.
            PixelOps.SetOpaque(buffer.Data);
            return buffer;
        }
        finally
        {
            if (old != 0)
            {
                Win32.SelectObject(memDc, old);
            }

            if (bitmap != 0)
            {
                Win32.DeleteObject(bitmap);
            }

            if (memDc != 0)
            {
                Win32.DeleteDC(memDc);
            }

            Win32.ReleaseDC(0, screenDc);
        }
    }
}
