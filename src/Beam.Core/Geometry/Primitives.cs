namespace Beam.Core.Geometry;

/// <summary>Integer point in physical pixels.</summary>
public readonly record struct IntPoint(int X, int Y)
{
    public static IntPoint operator +(IntPoint a, IntPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static IntPoint operator -(IntPoint a, IntPoint b) => new(a.X - b.X, a.Y - b.Y);
    public PointD ToPointD() => new(X, Y);
}

/// <summary>Double-precision point, used for annotation geometry in image pixel space.</summary>
public readonly record struct PointD(double X, double Y)
{
    public static PointD operator +(PointD a, PointD b) => new(a.X + b.X, a.Y + b.Y);
    public static PointD operator -(PointD a, PointD b) => new(a.X - b.X, a.Y - b.Y);
    public static PointD operator *(PointD a, double s) => new(a.X * s, a.Y * s);
    public double Length => Math.Sqrt((X * X) + (Y * Y));
    public IntPoint Round() => new((int)Math.Round(X), (int)Math.Round(Y));
    public IntPoint Floor() => new((int)Math.Floor(X), (int)Math.Floor(Y));
    public static double Distance(PointD a, PointD b) => (a - b).Length;
}

/// <summary>Double-precision rectangle with non-negative size.</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public PointD TopLeft => new(X, Y);
    public PointD BottomRight => new(Right, Bottom);
    public PointD Center => new(X + (Width / 2), Y + (Height / 2));

    public static RectD FromPoints(PointD a, PointD b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        return new RectD(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    public bool Contains(PointD p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;

    public RectD Inflate(double d) => new(X - d, Y - d, Math.Max(0, Width + (2 * d)), Math.Max(0, Height + (2 * d)));

    public RectD Offset(double dx, double dy) => new(X + dx, Y + dy, Width, Height);

    /// <summary>Smallest integer rectangle containing this rectangle.</summary>
    public IntRect ToOuterIntRect()
    {
        var l = (int)Math.Floor(X);
        var t = (int)Math.Floor(Y);
        var r = (int)Math.Ceiling(Right);
        var b = (int)Math.Ceiling(Bottom);
        return new IntRect(l, t, r - l, b - t);
    }

    public IntRect RoundToIntRect()
    {
        var l = (int)Math.Round(X);
        var t = (int)Math.Round(Y);
        var r = (int)Math.Round(Right);
        var b = (int)Math.Round(Bottom);
        return new IntRect(l, t, Math.Max(0, r - l), Math.Max(0, b - t));
    }
}

/// <summary>Integer rectangle in physical pixels. Width/Height are never negative.</summary>
public readonly record struct IntRect
{
    public IntRect(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
    }

    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }
    public int Left => X;
    public int Top => Y;
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public IntPoint TopLeft => new(X, Y);
    public long Area => (long)Width * Height;

    public static IntRect Empty => default;

    public static IntRect FromLTRB(int left, int top, int right, int bottom) =>
        new(left, top, right - left, bottom - top);

    /// <summary>Normalized rectangle spanning two corner points (inclusive of both pixels).</summary>
    public static IntRect FromCorners(IntPoint a, IntPoint b)
    {
        var l = Math.Min(a.X, b.X);
        var t = Math.Min(a.Y, b.Y);
        var r = Math.Max(a.X, b.X);
        var btm = Math.Max(a.Y, b.Y);
        return FromLTRB(l, t, r, btm);
    }

    public bool Contains(IntPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public bool Contains(PointD p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public bool Contains(IntRect r) => r.X >= X && r.Y >= Y && r.Right <= Right && r.Bottom <= Bottom;

    public bool IntersectsWith(IntRect r) => !Intersect(r).IsEmpty;

    public IntRect Intersect(IntRect r)
    {
        var l = Math.Max(X, r.X);
        var t = Math.Max(Y, r.Y);
        var rr = Math.Min(Right, r.Right);
        var b = Math.Min(Bottom, r.Bottom);
        return rr <= l || b <= t ? Empty : FromLTRB(l, t, rr, b);
    }

    public IntRect Union(IntRect r)
    {
        if (IsEmpty)
        {
            return r;
        }

        if (r.IsEmpty)
        {
            return this;
        }

        return FromLTRB(Math.Min(X, r.X), Math.Min(Y, r.Y), Math.Max(Right, r.Right), Math.Max(Bottom, r.Bottom));
    }

    public IntRect Inflate(int d) => FromLTRB(X - d, Y - d, Right + d, Bottom + d);

    public IntRect Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);

    public IntRect Offset(IntPoint d) => Offset(d.X, d.Y);

    public RectD ToRectD() => new(X, Y, Width, Height);

    public override string ToString() => $"{X},{Y} {Width}x{Height}";
}
