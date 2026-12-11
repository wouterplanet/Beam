using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Beam.CaptureSpike;

/// <summary>
/// Covers the whole virtual desktop with a synthetic, deterministic, non-sensitive test pattern so that
/// (a) no real user content is captured and (b) every capture can be validated against known pixels.
/// Also shows two small windows protected with SetWindowDisplayAffinity to observe protected-content behaviour.
/// </summary>
internal sealed unsafe class SyntheticScene : IDisposable
{
    private const uint WmTick = Native.WM_APP + 1;
    private const uint WmShutdown = Native.WM_APP + 2;
    private const int TickerSize = 48;

    // COLORREF is 0x00BBGGRR. Channel values 0x3C/0x5A/0x8C/0xA0/0xC8 never occur in the checkerboard band beneath
    // the windows (which only uses 0x00/0x20/0xFF), so an exact match identifies the window itself.
    public const uint MonitorWindowColorRef = 0x008C3CC8; // purple  #C83C8C
    public const uint ExcludeWindowColorRef = 0x0028A05A; // green   #5AA028

    private static SyntheticScene? s_current;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly AutoResetEvent _tickDone = new(false);
    private readonly BITMAPINFOHEADER _bmi;
    private nint _sceneHwnd;
    private nint _monitorHwnd;
    private nint _excludeHwnd;
    private int _tickCount;
    private Exception? _startupError;

    private SyntheticScene(RECT bounds)
    {
        Bounds = bounds;
        Pattern = new byte[bounds.Width * bounds.Height * 4];
        FillPattern(Pattern, bounds.Width, bounds.Height);

        // Ticker, monitor-affinity and exclude-affinity rectangles in virtual-desktop coordinates.
        TickerRect = new RECT(bounds.Left + 8, bounds.Top + 8, bounds.Left + 8 + TickerSize, bounds.Top + 8 + TickerSize);
        var midY = bounds.Top + (bounds.Height / 2) - 50;
        MonitorAffinityRect = new RECT(bounds.Left + 100, midY, bounds.Left + 260, midY + 100);
        ExcludeAffinityRect = new RECT(bounds.Right - 260, midY, bounds.Right - 100, midY + 100);

        _bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER),
            biWidth = bounds.Width,
            biHeight = -bounds.Height,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Native.BI_RGB,
        };

        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "SyntheticScene" };
    }

    public RECT Bounds { get; }

    public RECT TickerRect { get; }

    public RECT MonitorAffinityRect { get; }

    public RECT ExcludeAffinityRect { get; }

    /// <summary>Expected BGRA pixels of the scene window (top-down, stride = width * 4).</summary>
    public byte[] Pattern { get; }

    public string MonitorAffinityStatus { get; private set; } = "not applied";

    public string ExcludeAffinityStatus { get; private set; } = "not applied";

    public static SyntheticScene Start(RECT bounds)
    {
        if (s_current is not null)
        {
            throw new InvalidOperationException("Only one scene at a time.");
        }

        var scene = new SyntheticScene(bounds);
        s_current = scene;
        scene._thread.Start();
        if (!scene._ready.Wait(TimeSpan.FromSeconds(10)) || scene._startupError is not null)
        {
            s_current = null;
            throw new InvalidOperationException("Synthetic scene failed to start.", scene._startupError);
        }

        // Let DWM compose the new windows before anything is captured.
        for (var i = 0; i < 3; i++)
        {
            Native.DwmFlush();
        }

        Thread.Sleep(750);
        return scene;
    }

    /// <summary>Changes the ticker square so DXGI/WGC see a desktop update; returns after DWM has composed it.</summary>
    public void Tick()
    {
        Native.PostMessage(_sceneHwnd, WmTick, 0, 0);
        _tickDone.WaitOne(TimeSpan.FromSeconds(2));
        Native.DwmFlush();
        Native.DwmFlush();
    }

    public void Dispose()
    {
        if (_sceneHwnd != 0)
        {
            Native.PostMessage(_sceneHwnd, WmShutdown, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(5));
        }

        s_current = null;
        _ready.Dispose();
        _tickDone.Dispose();
    }

    private static void FillPattern(byte[] buffer, int width, int height)
    {
        var bandHeight = Math.Max(1, height / 3);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                byte b;
                byte g;
                byte r;
                if (y < bandHeight)
                {
                    // Smooth gradient band (detects tone mapping / colour management shifts).
                    r = (byte)(x * 255 / Math.Max(1, width - 1));
                    g = (byte)(y * 255 / Math.Max(1, bandHeight - 1));
                    b = (byte)(255 - r);
                }
                else if (y < bandHeight * 2)
                {
                    // 1-px checkerboard inside 8 colour bars (detects any resampling / DPI virtualization).
                    var bar = x * 8 / Math.Max(1, width);
                    var on = ((x + y) & 1) == 0;
                    b = (byte)(((bar & 1) != 0 && on) ? 255 : 0);
                    g = (byte)(((bar & 2) != 0 && on) ? 255 : 0);
                    r = (byte)(((bar & 4) != 0 && on) ? 255 : (on ? 32 : 0));
                }
                else
                {
                    // Deterministic noise (detects any 1-px offset / row-pitch errors).
                    var h = (uint)((x * 73856093) ^ (y * 19349663));
                    h ^= h >> 13;
                    h *= 0x5bd1e995;
                    h ^= h >> 15;
                    b = (byte)h;
                    g = (byte)(h >> 8);
                    r = (byte)(h >> 16);
                }

                var i = ((y * width) + x) * 4;
                buffer[i] = b;
                buffer[i + 1] = g;
                buffer[i + 2] = r;
                buffer[i + 3] = 255;
            }
        }
    }

    private void ThreadMain()
    {
        try
        {
            CreateWindows();
        }
        catch (Exception ex)
        {
            _startupError = ex;
            _ready.Set();
            return;
        }

        _ready.Set();
        MSG msg;
        while (Native.GetMessage(&msg, 0, 0, 0) > 0)
        {
            Native.TranslateMessage(&msg);
            Native.DispatchMessage(&msg);
        }
    }

    private void CreateWindows()
    {
        var instance = Native.GetModuleHandle(0);
        var arrow = Native.LoadCursor(0, 32512);
        fixed (char* sceneClass = "BeamCaptureSpikeScene")
        fixed (char* monitorClass = "BeamCaptureSpikeMonitorAffinity")
        fixed (char* excludeClass = "BeamCaptureSpikeExcludeAffinity")
        fixed (char* title = "Beam capture spike synthetic scene")
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WndProc,
                hInstance = instance,
                hCursor = arrow,
                lpszClassName = sceneClass,
            };
            if (Native.RegisterClassEx(&wc) == 0)
            {
                throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastPInvokeError()}");
            }

            wc.lpszClassName = monitorClass;
            wc.lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&SimpleWndProc;
            wc.hbrBackground = Native.CreateSolidBrush(MonitorWindowColorRef);
            Native.RegisterClassEx(&wc);
            wc.lpszClassName = excludeClass;
            wc.hbrBackground = Native.CreateSolidBrush(ExcludeWindowColorRef);
            Native.RegisterClassEx(&wc);

            const uint exStyle = Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            _sceneHwnd = Native.CreateWindowEx(exStyle, sceneClass, title, Native.WS_POPUP, Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height, 0, 0, instance, 0);
            if (_sceneHwnd == 0)
            {
                throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastPInvokeError()}");
            }

            Native.ShowWindow(_sceneHwnd, Native.SW_SHOWNOACTIVATE);
            Native.SetWindowPos(_sceneHwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            Native.UpdateWindow(_sceneHwnd);

            _monitorHwnd = CreateAffinityWindow(monitorClass, MonitorAffinityRect, Native.WDA_MONITOR, out var monitorStatus);
            MonitorAffinityStatus = monitorStatus;
            _excludeHwnd = CreateAffinityWindow(excludeClass, ExcludeAffinityRect, Native.WDA_EXCLUDEFROMCAPTURE, out var excludeStatus);
            ExcludeAffinityStatus = excludeStatus;
        }

        nint CreateAffinityWindow(char* cls, RECT rect, uint affinity, out string status)
        {
            const uint exStyle = Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            var hwnd = Native.CreateWindowEx(exStyle, cls, null, Native.WS_POPUP, rect.Left, rect.Top, rect.Width, rect.Height, 0, 0, instance, 0);
            if (hwnd == 0)
            {
                status = $"CreateWindowEx failed ({Marshal.GetLastPInvokeError()})";
                return 0;
            }

            var ok = Native.SetWindowDisplayAffinity(hwnd, affinity);
            var err = ok ? 0 : Marshal.GetLastPInvokeError();
            Native.GetWindowDisplayAffinity(hwnd, out var actual);
            status = ok
                ? $"SetWindowDisplayAffinity(0x{affinity:X}) ok, read back 0x{actual:X}"
                : $"SetWindowDisplayAffinity(0x{affinity:X}) FAILED, error {err}";
            Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            Native.UpdateWindow(hwnd);
            return hwnd;
        }
    }

    private void ApplyTick()
    {
        _tickCount++;
        var c = (uint)(_tickCount * 2654435761u);
        var w = Bounds.Width;
        for (var y = TickerRect.Top - Bounds.Top; y < TickerRect.Bottom - Bounds.Top; y++)
        {
            for (var x = TickerRect.Left - Bounds.Left; x < TickerRect.Right - Bounds.Left; x++)
            {
                var i = ((y * w) + x) * 4;
                Pattern[i] = (byte)c;
                Pattern[i + 1] = (byte)(c >> 8);
                Pattern[i + 2] = (byte)(c >> 16);
            }
        }

        var local = new RECT(TickerRect.Left - Bounds.Left, TickerRect.Top - Bounds.Top, TickerRect.Right - Bounds.Left, TickerRect.Bottom - Bounds.Top);
        Native.InvalidateRect(_sceneHwnd, &local, false);
        Native.UpdateWindow(_sceneHwnd);
        Native.GdiFlush();
    }

    private void Paint(nint hwnd)
    {
        PAINTSTRUCT ps;
        var hdc = Native.BeginPaint(hwnd, &ps);
        var bmi = _bmi;
        fixed (byte* bits = Pattern)
        {
            Native.StretchDIBits(hdc, 0, 0, Bounds.Width, Bounds.Height, 0, 0, Bounds.Width, Bounds.Height, bits, &bmi, Native.DIB_RGB_COLORS, Native.SRCCOPY);
        }

        Native.EndPaint(hwnd, &ps);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        var scene = s_current;
        if (scene is not null)
        {
            switch (msg)
            {
                case Native.WM_ERASEBKGND:
                    return 1;
                case Native.WM_PAINT:
                    scene.Paint(hwnd);
                    return 0;
                case WmTick:
                    scene.ApplyTick();
                    scene._tickDone.Set();
                    return 0;
                case WmShutdown:
                    if (scene._monitorHwnd != 0)
                    {
                        Native.DestroyWindow(scene._monitorHwnd);
                    }

                    if (scene._excludeHwnd != 0)
                    {
                        Native.DestroyWindow(scene._excludeHwnd);
                    }

                    Native.DestroyWindow(hwnd);
                    return 0;
                case Native.WM_DESTROY:
                    if (hwnd == scene._sceneHwnd)
                    {
                        Native.PostQuitMessage(0);
                    }

                    return 0;
            }
        }

        return Native.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SimpleWndProc(nint hwnd, uint msg, nuint wParam, nint lParam) =>
        Native.DefWindowProc(hwnd, msg, wParam, lParam);
}
