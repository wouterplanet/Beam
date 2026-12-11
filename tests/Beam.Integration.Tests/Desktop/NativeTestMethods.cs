using System.Runtime.InteropServices;
using System.Text;

namespace Beam.Integration.Tests.Desktop;

/// <summary>
/// A fact that reads screen pixels or injects input. Reported as skipped (never passed) when the session is locked or
/// disconnected, because Windows denies those operations there regardless of Beam's behaviour.
/// </summary>
public sealed class InputDesktopFactAttribute : FactAttribute
{
    public InputDesktopFactAttribute()
    {
        if (!NativeTestMethods.IsInputDesktopAccessible)
        {
            Skip = "Input desktop is not accessible (session locked or disconnected); unlock the session to run this test.";
        }
    }
}

/// <summary>Independent Win32 read-back and input helpers so tests do not verify Beam with Beam's own interop.</summary>
internal static partial class NativeTestMethods
{
    public const uint CfUnicodeText = 13;
    public const uint CfDib = 8;
    public const uint CfDibV5 = 17;
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint DesktopSwitchDesktop = 0x0100;

    public static uint PngFormat { get; } = RegisterClipboardFormat("PNG");

    private static readonly Lazy<bool> InputDesktopAccessible = new(() =>
    {
        var desktop = OpenInputDesktop(0, inherit: false, DesktopSwitchDesktop);
        if (desktop == 0)
        {
            return false;
        }

        CloseDesktop(desktop);
        return true;
    });

    /// <summary>False while the session is locked or disconnected; Windows then denies screen reads (BitBlt) and SendInput.</summary>
    public static bool IsInputDesktopAccessible => InputDesktopAccessible.Value;

    /// <summary>Reads one clipboard format, retrying while another process holds the clipboard open.</summary>
    public static byte[]? ReadClipboard(uint format)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (OpenClipboard(0))
            {
                try
                {
                    if (!IsClipboardFormatAvailable(format))
                    {
                        return null;
                    }

                    var handle = GetClipboardData(format);
                    if (handle == 0)
                    {
                        return null;
                    }

                    var ptr = GlobalLock(handle);
                    try
                    {
                        var bytes = new byte[(int)GlobalSize(handle)];
                        Marshal.Copy(ptr, bytes, 0, bytes.Length);
                        return bytes;
                    }
                    finally
                    {
                        GlobalUnlock(handle);
                    }
                }
                finally
                {
                    CloseClipboard();
                }
            }

            Thread.Sleep(20);
        }

        throw new InvalidOperationException("The clipboard stayed locked by another process.");
    }

    public static string? ReadClipboardText()
    {
        var bytes = ReadClipboard(CfUnicodeText);
        if (bytes is null)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(bytes);
        var end = text.IndexOf('\0', StringComparison.Ordinal);
        return end >= 0 ? text[..end] : text;
    }

    /// <summary>Presses and releases a chord as one atomic SendInput batch so modifiers cannot stay stuck.</summary>
    public static void SendChord(ushort key, params ushort[] modifiers)
    {
        var inputs = new List<Input>();
        inputs.AddRange(modifiers.Select(m => Input.Key(m, up: false)));
        inputs.Add(Input.Key(key, up: false));
        inputs.Add(Input.Key(key, up: true));
        inputs.AddRange(modifiers.Reverse().Select(m => Input.Key(m, up: true)));
        var array = inputs.ToArray();
        var sent = SendInput((uint)array.Length, array, Marshal.SizeOf<Input>());
        if (sent != array.Length)
        {
            throw new InvalidOperationException($"SendInput injected {sent} of {array.Length} events (error {Marshal.GetLastPInvokeError()}).");
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint owner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint GetClipboardData(uint format);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint RegisterClipboardFormat(string name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalLock(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nuint GlobalSize(nint handle);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint desiredAccess);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(nint desktop);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    /// <summary>INPUT with the union sized for MOUSEINPUT (the largest member).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public KeyboardInput Keyboard;
        public ulong UnionPadding;

        public static Input Key(ushort vk, bool up) => new()
        {
            Type = InputKeyboard,
            Keyboard = new KeyboardInput { VirtualKey = vk, Flags = up ? KeyEventKeyUp : 0 },
        };
    }
}
