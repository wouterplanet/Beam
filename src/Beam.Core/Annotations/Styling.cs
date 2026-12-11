using System.Globalization;

namespace Beam.Core.Annotations;

/// <summary>Annotation tools in fixed toolbar order (EDT-01, EDT-02, EDT-05).</summary>
public enum ToolKind
{
    Select,
    Arrow,
    Rectangle,
    Line,
    Blur,
    Pixelate,
    Redact,
    Crop,
}

public enum StrokeThickness
{
    Thin,
    Medium,
    Thick,
}

/// <summary>32-bit ARGB color.</summary>
public readonly record struct ArgbColor(uint Value)
{
    public byte A => (byte)(Value >> 24);
    public byte R => (byte)(Value >> 16);
    public byte G => (byte)(Value >> 8);
    public byte B => (byte)Value;

    public static ArgbColor FromArgb(byte a, byte r, byte g, byte b) =>
        new(((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b);

    public ArgbColor WithAlpha(byte a) => FromArgb(a, R, G, B);

    public string ToHex() => $"#{Value:X8}";

    public static bool TryParse(string? text, out ArgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim().TrimStart('#');
        if (s.Length == 6)
        {
            s = "FF" + s;
        }

        if (s.Length != 8 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
        {
            return false;
        }

        color = new ArgbColor(v);
        return true;
    }

    public override string ToString() => ToHex();
}

/// <summary>Quick palette (EDT-03) in fixed order: red, blue, green, yellow, black, white.</summary>
public static class Palette
{
    public static readonly ArgbColor Red = new(0xFFE53935);
    public static readonly ArgbColor Blue = new(0xFF3478F6);
    public static readonly ArgbColor Green = new(0xFF1E9E54);
    public static readonly ArgbColor Yellow = new(0xFFF2B705);
    public static readonly ArgbColor Black = new(0xFF101418);
    public static readonly ArgbColor White = new(0xFFFFFFFF);

    public static readonly IReadOnlyList<ArgbColor> All = [Red, Blue, Green, Yellow, Black, White];

    public static readonly IReadOnlyList<string> Names = ["Red", "Blue", "Green", "Yellow", "Black", "White"];

    public static int IndexOf(ArgbColor color)
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i] == color)
            {
                return i;
            }
        }

        return -1;
    }
}

public static class ThicknessPresets
{
    /// <summary>Stroke width in logical pixels; multiplied by the capture monitor scale to get image pixels.</summary>
    public static double ToLogical(StrokeThickness t) => t switch
    {
        StrokeThickness.Thin => 2,
        StrokeThickness.Medium => 4,
        _ => 8,
    };

    public static double ToImagePixels(StrokeThickness t, double scale) => Math.Max(1, Math.Round(ToLogical(t) * Math.Max(1, scale)));
}
