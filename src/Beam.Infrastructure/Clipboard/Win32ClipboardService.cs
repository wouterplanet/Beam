using System.Diagnostics;
using System.Text;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Infrastructure.Native;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Clipboard;

/// <summary>
/// Win32 clipboard writer (EXP-01). Owns a message-only window on a dedicated message-loop thread so ownership
/// messages from other applications are always pumped. Writes "PNG", CF_DIBV5 and CF_DIB in one transaction
/// and retries with backoff while another process holds the clipboard open.
/// </summary>
public sealed class Win32ClipboardService : IClipboardService, IDisposable
{
    private const int MaxAttempts = 10;
    private readonly ILogger<Win32ClipboardService> _logger;
    private readonly MessageLoopThread _thread;
    private readonly nint _owner;
    private readonly uint _pngFormat;

    public Win32ClipboardService(ILogger<Win32ClipboardService> logger)
    {
        _logger = logger;
        _thread = new MessageLoopThread("Beam clipboard");
        _owner = _thread.Invoke(() => Win32.CreateWindowEx(0, "Static", "Beam clipboard owner", 0, 0, 0, 0, 0, Win32.HWND_MESSAGE, 0, 0, 0));
        if (_owner == 0)
        {
            throw new InvalidOperationException("Could not create the clipboard owner window.");
        }

        _pngFormat = Win32.RegisterClipboardFormat("PNG");
    }

    public async Task SetImageAsync(PixelBuffer image, byte[] png, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(png);
        var sw = Stopwatch.StartNew();
        var (dibV5, dib) = await Task.Run(() => (ClipboardImageEncoder.EncodeDibV5(image), ClipboardImageEncoder.EncodeDib(image)), cancellationToken);
        await WriteAsync(
            () =>
            {
                SetData(_pngFormat, png);
                SetData(Win32.CF_DIBV5, dibV5);
                SetData(Win32.CF_DIB, dib);
            },
            cancellationToken);
        _logger.LogDebug("Clipboard image {Width}x{Height} written in {Ms:F1} ms", image.Width, image.Height, sw.Elapsed.TotalMilliseconds);
    }

    public Task SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = Encoding.Unicode.GetBytes(text + "\0");
        return WriteAsync(() => SetData(Win32.CF_UNICODETEXT, bytes), cancellationToken);
    }

    public void Dispose()
    {
        _thread.Invoke(() => Win32.DestroyWindow(_owner));
        _thread.Dispose();
    }

    private async Task WriteAsync(Action write, CancellationToken cancellationToken)
    {
        var delay = 10;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var opened = await _thread.InvokeAsync(() =>
            {
                if (!Win32.OpenClipboard(_owner))
                {
                    return false;
                }

                try
                {
                    Win32.EmptyClipboard();
                    write();
                }
                finally
                {
                    Win32.CloseClipboard();
                }

                return true;
            });
            if (opened)
            {
                if (attempt > 1)
                {
                    _logger.LogInformation("Clipboard opened after {Attempts} attempts", attempt);
                }

                return;
            }

            await Task.Delay(delay, cancellationToken);
            delay = Math.Min(delay * 2, 250);
        }

        throw new ClipboardUnavailableException("The clipboard is in use by another application.");
    }

    private static unsafe void SetData(uint format, byte[] bytes)
    {
        var handle = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, (nuint)bytes.Length);
        if (handle == 0)
        {
            throw new OutOfMemoryException("GlobalAlloc failed for clipboard data.");
        }

        var ptr = Win32.GlobalLock(handle);
        if (ptr == null)
        {
            Win32.GlobalFree(handle);
            throw new InvalidOperationException("GlobalLock failed for clipboard data.");
        }

        bytes.AsSpan().CopyTo(new Span<byte>(ptr, bytes.Length));
        Win32.GlobalUnlock(handle);
        if (Win32.SetClipboardData(format, handle) == 0)
        {
            Win32.GlobalFree(handle);
            throw new InvalidOperationException($"SetClipboardData failed (error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
        }
    }
}
