using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.Infrastructure.Native;

namespace Beam.Infrastructure.Capture;

/// <summary>Reads monitor and top-level window layout in physical pixels (requires per-monitor-v2 DPI awareness).</summary>
internal static unsafe class DesktopLayoutReader
{
    public static IntRect GetVirtualBounds() => new(
        Win32.GetSystemMetrics(Win32.SM_XVIRTUALSCREEN),
        Win32.GetSystemMetrics(Win32.SM_YVIRTUALSCREEN),
        Win32.GetSystemMetrics(Win32.SM_CXVIRTUALSCREEN),
        Win32.GetSystemMetrics(Win32.SM_CYVIRTUALSCREEN));

    public static List<MonitorInfo> GetMonitors()
    {
        var list = new List<MonitorInfo>();
        var handle = GCHandle.Alloc(list);
        try
        {
            Win32.EnumDisplayMonitors(0, null, &OnMonitor, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return list;
    }

    /// <summary>Visible, non-minimized, non-cloaked top-level windows in z-order, excluding this process.</summary>
    public static List<WindowInfo> GetWindows(IntRect virtualBounds)
    {
        var state = new WindowEnumState(Environment.ProcessId);
        var handle = GCHandle.Alloc(state);
        try
        {
            Win32.EnumWindows(&OnWindow, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return state.Windows.Where(w => !w.Bounds.Intersect(virtualBounds).IsEmpty).ToList();
    }

    [UnmanagedCallersOnly]
    private static int OnMonitor(nint monitor, nint hdc, RECT* clip, nint data)
    {
        var list = (List<MonitorInfo>)GCHandle.FromIntPtr(data).Target!;
        var info = default(MONITORINFOEXW);
        info.CbSize = (uint)sizeof(MONITORINFOEXW);
        if (Win32.GetMonitorInfo(monitor, &info))
        {
            var scale = 1.0;
            if (Win32.GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0 && dpiX > 0)
            {
                scale = dpiX / 96.0;
            }

            var device = new string(info.Device);
            var nul = device.IndexOf('\0', StringComparison.Ordinal);
            if (nul >= 0)
            {
                device = device[..nul];
            }

            list.Add(new MonitorInfo(device, ToRect(info.Monitor), ToRect(info.Work), scale, (info.Flags & Win32.MONITORINFOF_PRIMARY) != 0));
        }

        return 1;
    }

    [UnmanagedCallersOnly]
    private static int OnWindow(nint hwnd, nint data)
    {
        var state = (WindowEnumState)GCHandle.FromIntPtr(data).Target!;
        try
        {
            if (!Win32.IsWindowVisible(hwnd) || Win32.IsIconic(hwnd))
            {
                return 1;
            }

            Win32.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == state.OwnProcessId)
            {
                return 1;
            }

            var exStyle = (long)Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
            if ((exStyle & (Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TRANSPARENT)) != 0)
            {
                return 1;
            }

            int cloaked = 0;
            if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_CLOAKED, &cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return 1;
            }

            var className = GetClassName(hwnd);
            if (className is "Progman" or "WorkerW")
            {
                return 1;
            }

            RECT r;
            if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, &r, (uint)sizeof(RECT)) != 0 && !Win32.GetWindowRect(hwnd, out r))
            {
                return 1;
            }

            var bounds = ToRect(r);
            if (bounds.Width <= 1 || bounds.Height <= 1)
            {
                return 1;
            }

            state.Windows.Add(new WindowInfo(hwnd, bounds, state.Windows.Count, (int)pid));
        }
        catch (Exception ex)
        {
            // Exceptions must never cross an unmanaged callback boundary.
            Debug.WriteLine(ex);
        }

        return 1;
    }

    private static string GetClassName(nint hwnd)
    {
        var buffer = stackalloc char[64];
        var n = Win32.GetClassName(hwnd, buffer, 64);
        return n > 0 ? new string(buffer, 0, n) : string.Empty;
    }

    private static IntRect ToRect(RECT r) => IntRect.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

    private sealed class WindowEnumState(int ownProcessId)
    {
        public uint OwnProcessId { get; } = (uint)ownProcessId;
        public List<WindowInfo> Windows { get; } = [];
    }
}

internal static class PixelOps
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetOpaque(Span<byte> bgra)
    {
        var px = MemoryMarshal.Cast<byte, uint>(bgra);
        for (var i = 0; i < px.Length; i++)
        {
            px[i] |= 0xFF000000u;
        }
    }
}
