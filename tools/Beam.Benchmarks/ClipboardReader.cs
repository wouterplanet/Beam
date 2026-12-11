using System.Runtime.InteropServices;
using System.Text;

namespace Beam.Benchmarks;

/// <summary>Reads clipboard data back so the benchmark can verify what Beam wrote (independent of Beam's writer).</summary>
internal static partial class ClipboardReader
{
    private const uint DesktopReadObjects = 0x0001;

    public static byte[]? ReadFormat(string registeredName, out List<string> formats)
    {
        formats = [];
        for (var attempt = 0; attempt < 20 && !OpenClipboard(0); attempt++)
        {
            Thread.Sleep(25);
        }

        try
        {
            byte[]? result = null;
            uint format = 0;
            while ((format = EnumClipboardFormats(format)) != 0)
            {
                var name = FormatName(format);
                formats.Add(name);
                if (string.Equals(name, registeredName, StringComparison.Ordinal))
                {
                    result = ReadGlobal(GetClipboardData(format));
                }
            }

            return result;
        }
        finally
        {
            CloseClipboard();
        }
    }

    public static bool IsInputDesktopAvailable()
    {
        var desktop = OpenInputDesktop(0, false, DesktopReadObjects);
        if (desktop == 0)
        {
            return false;
        }

        CloseDesktop(desktop);
        return true;
    }

    private static unsafe string FormatName(uint format)
    {
        switch (format)
        {
            case 2: return "CF_BITMAP";
            case 8: return "CF_DIB";
            case 17: return "CF_DIBV5";
        }

        var buffer = stackalloc char[256];
        var length = GetClipboardFormatNameW(format, buffer, 256);
        return length > 0 ? new string(buffer, 0, length) : $"#{format}";
    }

    private static byte[]? ReadGlobal(nint handle)
    {
        if (handle == 0)
        {
            return null;
        }

        var size = (int)GlobalSize(handle);
        var pointer = GlobalLock(handle);
        if (pointer == 0)
        {
            return null;
        }

        try
        {
            var data = new byte[size];
            Marshal.Copy(pointer, data, 0, size);
            return data;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint owner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint EnumClipboardFormats(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint GetClipboardData(uint format);

    [LibraryImport("user32.dll", EntryPoint = "GetClipboardFormatNameW", SetLastError = true)]
    private static unsafe partial int GetClipboardFormatNameW(uint format, char* name, int maxCount);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalLock(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nuint GlobalSize(nint handle);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(nint desktop);
}
