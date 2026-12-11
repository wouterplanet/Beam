namespace Beam.Core.Geometry;

public readonly record struct SizeD(double Width, double Height);

/// <summary>Selection handles, in fixed order matching the on-screen handles.</summary>
public enum HandleKind
{
    None,
    Move,
    TopLeft,
    Top,
    TopRight,
    Right,
    BottomRight,
    Bottom,
    BottomLeft,
    Left,
}

/// <summary>Pure geometry for creating, moving and resizing the capture selection.</summary>
public static class SelectionGeometry
{
    public static readonly HandleKind[] ResizeHandles =
    [
        HandleKind.TopLeft, HandleKind.Top, HandleKind.TopRight, HandleKind.Right,
        HandleKind.BottomRight, HandleKind.Bottom, HandleKind.BottomLeft, HandleKind.Left,
    ];

    /// <summary>Rectangle spanned by a drag between two continuous image positions, clamped to bounds.</summary>
    public static IntRect FromDrag(PointD start, PointD current, IntRect bounds, bool square = false)
    {
        if (square)
        {
            current = ConstrainSquare(start, current);
        }

        var a = start.Round();
        var b = current.Round();
        return IntRect.FromCorners(a, b).Intersect(bounds);
    }

    public static PointD ConstrainSquare(PointD anchor, PointD current)
    {
        var dx = current.X - anchor.X;
        var dy = current.Y - anchor.Y;
        var size = Math.Max(Math.Abs(dx), Math.Abs(dy));
        return new PointD(anchor.X + (Math.Sign(dx == 0 ? 1 : dx) * size), anchor.Y + (Math.Sign(dy == 0 ? 1 : dy) * size));
    }

    /// <summary>Snap a line end point to the nearest 45-degree increment, keeping its length.</summary>
    public static PointD ConstrainAngle(PointD anchor, PointD current)
    {
        var d = current - anchor;
        var length = d.Length;
        if (length < double.Epsilon)
        {
            return current;
        }

        var angle = Math.Atan2(d.Y, d.X);
        var step = Math.PI / 4;
        var snapped = Math.Round(angle / step) * step;
        return new PointD(anchor.X + (Math.Cos(snapped) * length), anchor.Y + (Math.Sin(snapped) * length));
    }

    public static IntRect Move(IntRect start, IntPoint delta, IntRect bounds)
    {
        var x = start.X + delta.X;
        var y = start.Y + delta.Y;
        x = Math.Clamp(x, bounds.X, Math.Max(bounds.X, bounds.Right - start.Width));
        y = Math.Clamp(y, bounds.Y, Math.Max(bounds.Y, bounds.Bottom - start.Height));
        return new IntRect(x, y, start.Width, start.Height);
    }

    /// <summary>Resize by dragging a handle to an absolute position. Flipping past the opposite edge normalizes.</summary>
    public static IntRect Resize(IntRect start, HandleKind handle, IntPoint position, IntRect bounds, int minSize = 1)
    {
        int l = start.Left, t = start.Top, r = start.Right, b = start.Bottom;
        var px = Math.Clamp(position.X, bounds.Left, bounds.Right);
        var py = Math.Clamp(position.Y, bounds.Top, bounds.Bottom);
        switch (handle)
        {
            case HandleKind.TopLeft: l = px; t = py; break;
            case HandleKind.Top: t = py; break;
            case HandleKind.TopRight: r = px; t = py; break;
            case HandleKind.Right: r = px; break;
            case HandleKind.BottomRight: r = px; b = py; break;
            case HandleKind.Bottom: b = py; break;
            case HandleKind.BottomLeft: l = px; b = py; break;
            case HandleKind.Left: l = px; break;
            default: return start;
        }

        var rect = IntRect.FromLTRB(Math.Min(l, r), Math.Min(t, b), Math.Max(l, r), Math.Max(t, b));
        if (rect.Width < minSize || rect.Height < minSize)
        {
            rect = new IntRect(rect.X, rect.Y, Math.Max(minSize, rect.Width), Math.Max(minSize, rect.Height));
            rect = Move(rect, default, bounds);
        }

        return rect;
    }

    public static PointD HandlePosition(RectD rect, HandleKind handle) => handle switch
    {
        HandleKind.TopLeft => new PointD(rect.Left, rect.Top),
        HandleKind.Top => new PointD(rect.Center.X, rect.Top),
        HandleKind.TopRight => new PointD(rect.Right, rect.Top),
        HandleKind.Right => new PointD(rect.Right, rect.Center.Y),
        HandleKind.BottomRight => new PointD(rect.Right, rect.Bottom),
        HandleKind.Bottom => new PointD(rect.Center.X, rect.Bottom),
        HandleKind.BottomLeft => new PointD(rect.Left, rect.Bottom),
        HandleKind.Left => new PointD(rect.Left, rect.Center.Y),
        _ => rect.Center,
    };

    /// <summary>Hit test a selection: handles first (within tolerance), then interior for move.</summary>
    public static HandleKind HitTest(RectD rect, PointD p, double tolerance)
    {
        foreach (var h in ResizeHandles)
        {
            if (PointD.Distance(HandlePosition(rect, h), p) <= tolerance)
            {
                return h;
            }
        }

        if (rect.Width > 0 && rect.Height > 0)
        {
            var nearLeft = Math.Abs(p.X - rect.Left) <= tolerance / 2;
            var nearRight = Math.Abs(p.X - rect.Right) <= tolerance / 2;
            var nearTop = Math.Abs(p.Y - rect.Top) <= tolerance / 2;
            var nearBottom = Math.Abs(p.Y - rect.Bottom) <= tolerance / 2;
            var withinY = p.Y >= rect.Top && p.Y <= rect.Bottom;
            var withinX = p.X >= rect.Left && p.X <= rect.Right;
            if (nearLeft && withinY)
            {
                return HandleKind.Left;
            }

            if (nearRight && withinY)
            {
                return HandleKind.Right;
            }

            if (nearTop && withinX)
            {
                return HandleKind.Top;
            }

            if (nearBottom && withinX)
            {
                return HandleKind.Bottom;
            }
        }

        return rect.Contains(p) ? HandleKind.Move : HandleKind.None;
    }
}

/// <summary>Adaptive toolbar placement around a selection so controls stay reachable near screen edges.</summary>
public static class ToolbarLayout
{
    /// <summary>Vertical annotation toolbar: prefer right of selection, then left, then inside the right edge.</summary>
    public static RectD PlaceVertical(RectD selection, SizeD toolbar, RectD screen, double gap)
    {
        double x;
        if (selection.Right + gap + toolbar.Width <= screen.Right)
        {
            x = selection.Right + gap;
        }
        else if (selection.Left - gap - toolbar.Width >= screen.Left)
        {
            x = selection.Left - gap - toolbar.Width;
        }
        else
        {
            x = Math.Min(selection.Right, screen.Right) - gap - toolbar.Width;
        }

        var y = selection.Top;
        x = Clamp(x, screen.Left, screen.Right - toolbar.Width);
        y = Clamp(y, screen.Top, screen.Bottom - toolbar.Height);
        return new RectD(x, y, toolbar.Width, toolbar.Height);
    }

    /// <summary>Horizontal action toolbar: prefer below the selection, then above, then inside the bottom edge.</summary>
    public static RectD PlaceHorizontal(RectD selection, SizeD toolbar, RectD screen, double gap, RectD? avoid = null)
    {
        double y;
        if (selection.Bottom + gap + toolbar.Height <= screen.Bottom)
        {
            y = selection.Bottom + gap;
        }
        else if (selection.Top - gap - toolbar.Height >= screen.Top)
        {
            y = selection.Top - gap - toolbar.Height;
        }
        else
        {
            y = Math.Min(selection.Bottom, screen.Bottom) - gap - toolbar.Height;
        }

        var x = selection.Left;
        x = Clamp(x, screen.Left, screen.Right - toolbar.Width);
        y = Clamp(y, screen.Top, screen.Bottom - toolbar.Height);
        var placed = new RectD(x, y, toolbar.Width, toolbar.Height);

        if (avoid is { } a && Overlaps(placed, a))
        {
            // Slide horizontally away from the vertical toolbar when they would overlap.
            var leftOfAvoid = a.Left - gap - toolbar.Width;
            x = leftOfAvoid >= screen.Left ? leftOfAvoid : Clamp(a.Right + gap, screen.Left, screen.Right - toolbar.Width);
            placed = new RectD(x, y, toolbar.Width, toolbar.Height);
        }

        return placed;
    }

    private static bool Overlaps(RectD a, RectD b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    private static double Clamp(double v, double min, double max) => max < min ? min : Math.Clamp(v, min, max);
}
