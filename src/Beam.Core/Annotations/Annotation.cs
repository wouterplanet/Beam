using Beam.Core.Geometry;

namespace Beam.Core.Annotations;

public enum AnnotationKind
{
    Arrow,
    Line,
    Rectangle,
    Blur,
    Pixelate,
    Redact,
}

/// <summary>
/// Immutable annotation in image pixel coordinates. Editing produces new instances, which makes undo/redo
/// cheap snapshotting of an immutable list (bounded memory, no persisted source pixels).
/// </summary>
public abstract record Annotation(Guid Id)
{
    public abstract AnnotationKind Kind { get; }

    public abstract RectD Bounds { get; }

    public abstract IReadOnlyList<PointD> HandlePoints { get; }

    public abstract bool HitTest(PointD p, double tolerance);

    public abstract Annotation MoveBy(PointD delta);

    public abstract Annotation DragHandle(int handle, PointD position, bool constrain);

    public int HitHandle(PointD p, double tolerance)
    {
        var handles = HandlePoints;
        for (var i = 0; i < handles.Count; i++)
        {
            if (PointD.Distance(handles[i], p) <= tolerance)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>True when the annotation is too small to be meaningful (e.g. an accidental click).</summary>
    public abstract bool IsDegenerate(double minSize);
}

/// <summary>Straight line or arrow from Start to End (arrow head at End).</summary>
public sealed record SegmentAnnotation(Guid Id, AnnotationKind SegmentKind, PointD Start, PointD End, ArgbColor Color, double Thickness)
    : Annotation(Id)
{
    public override AnnotationKind Kind => SegmentKind;

    public override RectD Bounds => RectD.FromPoints(Start, End).Inflate((Thickness * 2) + (SegmentKind == AnnotationKind.Arrow ? ArrowHeadLength : 0));

    public double ArrowHeadLength => Math.Max(10, Thickness * 4);

    public override IReadOnlyList<PointD> HandlePoints => [Start, End];

    public override bool HitTest(PointD p, double tolerance) =>
        DistanceToSegment(p, Start, End) <= (Thickness / 2) + tolerance;

    public override Annotation MoveBy(PointD delta) => this with { Start = Start + delta, End = End + delta };

    public override Annotation DragHandle(int handle, PointD position, bool constrain) => handle switch
    {
        0 => this with { Start = constrain ? SelectionGeometry.ConstrainAngle(End, position) : position },
        1 => this with { End = constrain ? SelectionGeometry.ConstrainAngle(Start, position) : position },
        _ => this,
    };

    public override bool IsDegenerate(double minSize) => PointD.Distance(Start, End) < minSize;

    public static double DistanceToSegment(PointD p, PointD a, PointD b)
    {
        var ab = b - a;
        var lengthSquared = (ab.X * ab.X) + (ab.Y * ab.Y);
        if (lengthSquared < 1e-9)
        {
            return PointD.Distance(p, a);
        }

        var t = Math.Clamp((((p.X - a.X) * ab.X) + ((p.Y - a.Y) * ab.Y)) / lengthSquared, 0, 1);
        return PointD.Distance(p, new PointD(a.X + (ab.X * t), a.Y + (ab.Y * t)));
    }
}

/// <summary>Rectangle-shaped annotation: outline, blur, pixelation or opaque redaction.</summary>
public sealed record BoxAnnotation(Guid Id, AnnotationKind BoxKind, RectD Rect, ArgbColor Color, double Thickness)
    : Annotation(Id)
{
    public override AnnotationKind Kind => BoxKind;

    public bool IsFilled => BoxKind is AnnotationKind.Blur or AnnotationKind.Pixelate or AnnotationKind.Redact;

    public override RectD Bounds => IsFilled ? Rect : Rect.Inflate(Thickness);

    public override IReadOnlyList<PointD> HandlePoints =>
        [.. SelectionGeometry.ResizeHandles.Select(h => SelectionGeometry.HandlePosition(Rect, h))];

    public override bool HitTest(PointD p, double tolerance)
    {
        if (IsFilled)
        {
            return Rect.Inflate(tolerance).Contains(p);
        }

        var outer = Rect.Inflate((Thickness / 2) + tolerance);
        var inner = Rect.Inflate(-((Thickness / 2) + tolerance));
        return outer.Contains(p) && !(inner.Width > 0 && inner.Height > 0 && inner.Contains(p));
    }

    public override Annotation MoveBy(PointD delta) => this with { Rect = Rect.Offset(delta.X, delta.Y) };

    public override Annotation DragHandle(int handle, PointD position, bool constrain)
    {
        if (handle < 0 || handle >= SelectionGeometry.ResizeHandles.Length)
        {
            return this;
        }

        var kind = SelectionGeometry.ResizeHandles[handle];
        double l = Rect.Left, t = Rect.Top, r = Rect.Right, b = Rect.Bottom;
        switch (kind)
        {
            case HandleKind.TopLeft: l = position.X; t = position.Y; break;
            case HandleKind.Top: t = position.Y; break;
            case HandleKind.TopRight: r = position.X; t = position.Y; break;
            case HandleKind.Right: r = position.X; break;
            case HandleKind.BottomRight: r = position.X; b = position.Y; break;
            case HandleKind.Bottom: b = position.Y; break;
            case HandleKind.BottomLeft: l = position.X; b = position.Y; break;
            case HandleKind.Left: l = position.X; break;
        }

        var rect = RectD.FromPoints(new PointD(l, t), new PointD(r, b));
        if (constrain && kind is HandleKind.TopLeft or HandleKind.TopRight or HandleKind.BottomLeft or HandleKind.BottomRight)
        {
            var anchor = SelectionGeometry.HandlePosition(Rect, Opposite(kind));
            rect = RectD.FromPoints(anchor, SelectionGeometry.ConstrainSquare(anchor, position));
        }

        return this with { Rect = rect };
    }

    public override bool IsDegenerate(double minSize) => Rect.Width < minSize || Rect.Height < minSize;

    private static HandleKind Opposite(HandleKind h) => h switch
    {
        HandleKind.TopLeft => HandleKind.BottomRight,
        HandleKind.TopRight => HandleKind.BottomLeft,
        HandleKind.BottomLeft => HandleKind.TopRight,
        HandleKind.BottomRight => HandleKind.TopLeft,
        _ => h,
    };
}

public static class AnnotationFactory
{
    public static AnnotationKind? KindForTool(ToolKind tool) => tool switch
    {
        ToolKind.Arrow => AnnotationKind.Arrow,
        ToolKind.Line => AnnotationKind.Line,
        ToolKind.Rectangle => AnnotationKind.Rectangle,
        ToolKind.Blur => AnnotationKind.Blur,
        ToolKind.Pixelate => AnnotationKind.Pixelate,
        ToolKind.Redact => AnnotationKind.Redact,
        _ => null,
    };

    public static Annotation Create(AnnotationKind kind, PointD start, PointD end, ArgbColor color, double thickness, bool constrain)
    {
        var id = Guid.NewGuid();
        switch (kind)
        {
            case AnnotationKind.Arrow:
            case AnnotationKind.Line:
                var e = constrain ? SelectionGeometry.ConstrainAngle(start, end) : end;
                return new SegmentAnnotation(id, kind, start, e, color, thickness);
            default:
                var corner = constrain ? SelectionGeometry.ConstrainSquare(start, end) : end;
                return new BoxAnnotation(id, kind, RectD.FromPoints(start, corner), color, thickness);
        }
    }
}
