using System.Globalization;
using System.Text;

namespace Beam.Core.Settings;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8,
}

/// <summary>Global capture hotkeys (CAP-04, M3 configurable).</summary>
public enum HotkeyAction
{
    CaptureRegion,
    CaptureWindow,
    CaptureMonitor,
    CaptureFreeform,
    CaptureElement,
}

/// <summary>A global hotkey: modifiers plus a Windows virtual-key code. Text form: "Ctrl+Shift+PrintScreen".</summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    public const int VkPrintScreen = 0x2C;

    private static readonly Dictionary<string, int> NamedKeys = BuildNamedKeys();
    private static readonly Dictionary<int, string> KeyNames = NamedKeys
        .GroupBy(kv => kv.Value)
        .ToDictionary(g => g.Key, g => g.First().Key);

    public static IReadOnlyCollection<string> SupportedKeyNames => NamedKeys.Keys;

    /// <summary>Keys that may be used without modifiers without hijacking normal typing.</summary>
    public bool IsAllowedWithoutModifiers =>
        VirtualKey is VkPrintScreen or 0x13 or 0x91 || (VirtualKey >= 0x7C && VirtualKey <= 0x87);

    public bool IsValid => KeyNames.ContainsKey(VirtualKey) && (Modifiers != HotkeyModifiers.None || IsAllowedWithoutModifiers);

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var mods = HotkeyModifiers.None;
        int? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    mods |= HotkeyModifiers.Control;
                    break;
                case "ALT":
                    mods |= HotkeyModifiers.Alt;
                    break;
                case "SHIFT":
                    mods |= HotkeyModifiers.Shift;
                    break;
                case "WIN":
                case "WINDOWS":
                    mods |= HotkeyModifiers.Windows;
                    break;
                default:
                    if (key is not null || !NamedKeys.TryGetValue(raw, out var vk))
                    {
                        return false;
                    }

                    key = vk;
                    break;
            }
        }

        if (key is null)
        {
            return false;
        }

        gesture = new HotkeyGesture(mods, key.Value);
        return gesture.IsValid;
    }

    public static bool TryGetVirtualKey(string name, out int vk) => NamedKeys.TryGetValue(name, out vk);

    public override string ToString()
    {
        var sb = new StringBuilder();
        if (Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            sb.Append("Ctrl+");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            sb.Append("Alt+");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            sb.Append("Shift+");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            sb.Append("Win+");
        }

        sb.Append(KeyNames.TryGetValue(VirtualKey, out var name) ? name : "0x" + VirtualKey.ToString("X2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    private static Dictionary<string, int> BuildNamedKeys()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["PrintScreen"] = VkPrintScreen,
            ["PrtSc"] = VkPrintScreen,
            ["Pause"] = 0x13,
            ["ScrollLock"] = 0x91,
            ["Insert"] = 0x2D,
            ["Delete"] = 0x2E,
            ["Home"] = 0x24,
            ["End"] = 0x23,
            ["PageUp"] = 0x21,
            ["PageDown"] = 0x22,
            ["Space"] = 0x20,
        };
        for (var c = 'A'; c <= 'Z'; c++)
        {
            d[c.ToString()] = c;
        }

        for (var n = 0; n <= 9; n++)
        {
            d[n.ToString(CultureInfo.InvariantCulture)] = 0x30 + n;
            d["NumPad" + n.ToString(CultureInfo.InvariantCulture)] = 0x60 + n;
        }

        for (var f = 1; f <= 24; f++)
        {
            d["F" + f.ToString(CultureInfo.InvariantCulture)] = 0x70 + f - 1;
        }

        return d;
    }
}

public sealed record HotkeyConflict(HotkeyAction First, HotkeyAction Second, HotkeyGesture Gesture);

public static class HotkeyConflictDetector
{
    /// <summary>Duplicate gestures among Beam's own actions (OS-level conflicts are detected at registration).</summary>
    public static IReadOnlyList<HotkeyConflict> FindInternalConflicts(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> gestures)
    {
        var conflicts = new List<HotkeyConflict>();
        var seen = new Dictionary<HotkeyGesture, HotkeyAction>();
        foreach (var (action, gesture) in gestures.OrderBy(kv => kv.Key))
        {
            if (seen.TryGetValue(gesture, out var existing))
            {
                conflicts.Add(new HotkeyConflict(existing, action, gesture));
            }
            else
            {
                seen[gesture] = action;
            }
        }

        return conflicts;
    }
}
