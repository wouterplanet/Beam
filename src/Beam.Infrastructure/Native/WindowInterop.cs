using System.Runtime.InteropServices;
using Beam.Core.Geometry;

namespace Beam.Infrastructure.Native;

/// <summary>Window helpers used by the Avalonia overlay for exact physical placement and capture exclusion.</summary>
public static partial class WindowInterop
{
    private const uint WDA_NONE = 0;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    private static readonly nint HwndTopmost = -1;

    /// <summary>Exclude a window from screen capture (Windows 10 2004+), so Beam UI never appears in captures.</summary>
    public static bool ExcludeFromCapture(nint hwnd, bool exclude = true) =>
        hwnd != 0 && SetWindowDisplayAffinity(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);

    /// <summary>Place a window at exact physical-pixel bounds and make it topmost.</summary>
    public static bool SetTopmostBounds(nint hwnd, IntRect bounds, bool activate) =>
        hwnd != 0 && SetWindowPos(hwnd, HwndTopmost, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            SWP_SHOWWINDOW | SWP_NOOWNERZORDER | (activate ? 0 : SWP_NOACTIVATE));

    public static bool BringToForeground(nint hwnd) => hwnd != 0 && SetForegroundWindow(hwnd);

    /// <summary>Disable DWM open/close animations so the frozen overlay appears instantly.</summary>
    public static unsafe bool DisableTransitions(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        var disable = 1;
        return DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, &disable, sizeof(int)) == 0;
    }

    /// <summary>Called by a secondary instance so the primary instance may take the foreground (CAP-07).</summary>
    public static bool AllowAnyProcessToSetForeground() => AllowSetForegroundWindow(-1);

    /// <summary>Current cursor position in physical virtual-desktop pixels.</summary>
    public static IntPoint GetCursorPosition() =>
        GetCursorPos(out var p) ? new IntPoint(p.X, p.Y) : default;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    [LibraryImport("dwmapi.dll")]
    private static unsafe partial int DwmSetWindowAttribute(nint hwnd, uint attribute, void* value, uint size);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT point);
}
