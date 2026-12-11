using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Beam.CaptureSpike;

/// <summary>A BGRA32, top-down, tightly packed (stride = Width * 4) image of the virtual desktop.</summary>
internal sealed class CaptureFrame
{
    public CaptureFrame(string method, RECT bounds)
    {
        Method = method;
        Bounds = bounds;
        Pixels = GC.AllocateUninitializedArray<byte>(bounds.Width * bounds.Height * 4);
    }

    public string Method { get; }

    /// <summary>Virtual-desktop rectangle in physical pixels (may have negative origin).</summary>
    public RECT Bounds { get; }

    public byte[] Pixels { get; }

    public int Stride => Bounds.Width * 4;

    /// <summary>Copies source rows into this frame at the given virtual-desktop position, clipping to bounds.</summary>
    public unsafe void Blit(nint source, int sourcePitch, int sourceWidth, int sourceHeight, int virtualX, int virtualY)
    {
        var dstX = virtualX - Bounds.Left;
        var dstY = virtualY - Bounds.Top;
        var srcX = 0;
        var srcY = 0;
        var width = sourceWidth;
        var height = sourceHeight;
        if (dstX < 0)
        {
            srcX = -dstX;
            width += dstX;
            dstX = 0;
        }

        if (dstY < 0)
        {
            srcY = -dstY;
            height += dstY;
            dstY = 0;
        }

        width = Math.Min(width, Bounds.Width - dstX);
        height = Math.Min(height, Bounds.Height - dstY);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var rowBytes = width * 4;
        fixed (byte* dstBase = Pixels)
        {
            for (var y = 0; y < height; y++)
            {
                var src = (byte*)source + ((srcY + y) * (nint)sourcePitch) + (srcX * 4);
                var dst = dstBase + ((dstY + y) * (nint)Stride) + (dstX * 4);
                Unsafe.CopyBlockUnaligned(dst, src, (uint)rowBytes);
            }
        }
    }
}

internal sealed record MonitorDescription(
    nint Handle,
    string DeviceName,
    RECT Bounds,
    RECT WorkArea,
    bool Primary,
    uint EffectiveDpiX,
    uint EffectiveDpiY,
    uint RawDpiX,
    uint RawDpiY);

internal static unsafe class DesktopInfo
{
    public static RECT VirtualScreen()
    {
        var x = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
        var y = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
        var w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
        var h = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
        return new RECT(x, y, x + w, y + h);
    }

    public static List<MonitorDescription> Monitors()
    {
        var handles = new List<nint>();
        var gch = GCHandle.Alloc(handles);
        try
        {
            Native.EnumDisplayMonitors(0, null, &EnumCallback, GCHandle.ToIntPtr(gch));
        }
        finally
        {
            gch.Free();
        }

        var result = new List<MonitorDescription>();
        foreach (var handle in handles)
        {
            var info = default(MONITORINFOEXW);
            info.cbSize = sizeof(MONITORINFOEXW);
            if (!Native.GetMonitorInfo(handle, &info))
            {
                continue;
            }

            var name = new string(info.szDevice);
            var nul = name.IndexOf('\0', StringComparison.Ordinal);
            if (nul >= 0)
            {
                name = name[..nul];
            }

            Native.GetDpiForMonitor(handle, Native.MDT_EFFECTIVE_DPI, out var edx, out var edy);
            Native.GetDpiForMonitor(handle, Native.MDT_RAW_DPI, out var rdx, out var rdy);
            result.Add(new MonitorDescription(
                handle,
                name,
                info.rcMonitor,
                info.rcWork,
                (info.dwFlags & Native.MONITORINFOF_PRIMARY) != 0,
                edx,
                edy,
                rdx,
                rdy));
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumCallback(nint monitor, nint hdc, RECT* clip, nint data)
    {
        var list = (List<nint>)GCHandle.FromIntPtr(data).Target!;
        list.Add(monitor);
        return 1;
    }
}
