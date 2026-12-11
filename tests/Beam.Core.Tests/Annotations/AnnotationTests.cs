using Beam.Core.Annotations;
using Beam.Core.Geometry;

namespace Beam.Core.Tests.Annotations;

public class AnnotationTests
{
    private static SegmentAnnotation Segment(AnnotationKind kind, double thickness = 4) =>
        new(Guid.NewGuid(), kind, new PointD(10, 10), new PointD(110, 10), Palette.Red, thickness);

    private static BoxAnnotation Box(AnnotationKind kind, double thickness = 4) =>
        new(Guid.NewGuid(), kind, new RectD(10, 10, 100, 50), Palette.Red, thickness);

    [Theory]
    [InlineData(60, 10, true)]
    [InlineData(60, 15.9, true)]
    [InlineData(60, 16.1, false)]
    [InlineData(4.5, 10, true)]
    [InlineData(115, 13, true)]
    [InlineData(118, 10, false)]
    public void Segment_HitTestUsesHalfThicknessPlusTolerance(double x, double y, bool expected)
    {
        // Thickness 4 → 2 + tolerance 4 = 6 px either side, measured to the segment (clamped at its ends).
        Assert.Equal(expected, Segment(AnnotationKind.Line).HitTest(new PointD(x, y), 4));
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 10)]
    [InlineData(4, 16)]
    [InlineData(8, 32)]
    public void Arrow_HeadLengthIsAtLeastTenAndScalesWithThickness(double thickness, double expected)
    {
        Assert.Equal(expected, Segment(AnnotationKind.Arrow, thickness).ArrowHeadLength);
    }

    [Fact]
    public void Arrow_BoundsIncludeHead()
    {
        var arrow = Segment(AnnotationKind.Arrow);
        var line = Segment(AnnotationKind.Line);

        Assert.Equal(new RectD(10, 10, 100, 0).Inflate(8 + 16), arrow.Bounds);
        Assert.Equal(new RectD(10, 10, 100, 0).Inflate(8), line.Bounds);
    }

    [Fact]
    public void Segment_HandlesAreEndpointsAndDragMovesOneEnd()
    {
        var s = Segment(AnnotationKind.Arrow);

        Assert.Equal(new[] { s.Start, s.End }, s.HandlePoints);
        Assert.Equal(1, s.HitHandle(new PointD(108, 12), 4));
        Assert.Equal(-1, s.HitHandle(new PointD(60, 10), 4));

        var dragged = (SegmentAnnotation)s.DragHandle(1, new PointD(50, 70), false);
        Assert.Equal(s.Start, dragged.Start);
        Assert.Equal(new PointD(50, 70), dragged.End);

        var snapped = (SegmentAnnotation)s.DragHandle(0, new PointD(12, 20), true);
        Assert.Equal(s.End, snapped.End);
        Assert.Equal(snapped.End.Y, snapped.Start.Y, 6);
        Assert.Equal(s.Id, snapped.Id);
    }

    [Fact]
    public void MoveBy_TranslatesGeometryAndKeepsIdentity()
    {
        var s = Segment(AnnotationKind.Line);
        var b = Box(AnnotationKind.Rectangle);
        var delta = new PointD(5, -3);

        var ms = (SegmentAnnotation)s.MoveBy(delta);
        var mb = (BoxAnnotation)b.MoveBy(delta);

        Assert.Equal(new PointD(15, 7), ms.Start);
        Assert.Equal(new PointD(115, 7), ms.End);
        Assert.Equal(new RectD(15, 7, 100, 50), mb.Rect);
        Assert.Equal(s.Id, ms.Id);
        Assert.Equal(b.Id, mb.Id);
    }

    [Fact]
    public void RectangleOutline_HitTestExcludesInterior()
    {
        var r = Box(AnnotationKind.Rectangle);

        Assert.True(r.HitTest(new PointD(10, 30), 4));
        Assert.True(r.HitTest(new PointD(4.5, 30), 4));
        Assert.True(r.HitTest(new PointD(60, 63), 4));
        Assert.False(r.HitTest(new PointD(60, 35), 4));
        Assert.False(r.HitTest(new PointD(200, 35), 4));
    }

    [Theory]
    [InlineData(AnnotationKind.Blur)]
    [InlineData(AnnotationKind.Pixelate)]
    [InlineData(AnnotationKind.Redact)]
    public void FilledBox_HitTestIncludesInterior(AnnotationKind kind)
    {
        var b = Box(kind);

        Assert.True(b.IsFilled);
        Assert.True(b.HitTest(new PointD(60, 35), 4));
        Assert.True(b.HitTest(new PointD(7, 35), 4));
        Assert.False(b.HitTest(new PointD(5, 35), 4));
        Assert.Equal(b.Rect, b.Bounds);
    }

    [Fact]
    public void Box_HandlesFollowResizeHandleOrder()
    {
        var b = Box(AnnotationKind.Rectangle);

        Assert.Equal(8, b.HandlePoints.Count);
        Assert.Equal(new PointD(10, 10), b.HandlePoints[0]);
        Assert.Equal(new PointD(60, 10), b.HandlePoints[1]);
        Assert.Equal(new PointD(110, 60), b.HandlePoints[4]);
        Assert.Equal(new PointD(10, 35), b.HandlePoints[7]);
        Assert.Equal(4, b.HitHandle(new PointD(111, 61), 4));
    }

    [Fact]
    public void Box_DragHandleResizesAndNormalizes()
    {
        var b = Box(AnnotationKind.Rectangle);

        var right = (BoxAnnotation)b.DragHandle(3, new PointD(150, 999), false);
        Assert.Equal(new RectD(10, 10, 140, 50), right.Rect);

        var flipped = (BoxAnnotation)b.DragHandle(0, new PointD(200, 100), false);
        Assert.Equal(RectD.FromPoints(new PointD(110, 60), new PointD(200, 100)), flipped.Rect);

        Assert.Same(b, b.DragHandle(8, new PointD(0, 0), false));
        Assert.Same(b, b.DragHandle(-1, new PointD(0, 0), false));
    }

    [Fact]
    public void Box_ConstrainedCornerDragIsSquareFromOppositeCorner()
    {
        var b = Box(AnnotationKind.Rectangle);

        var sq = (BoxAnnotation)b.DragHandle(4, new PointD(150, 70), true);

        Assert.Equal(new RectD(10, 10, 140, 140), sq.Rect);
    }

    [Fact]
    public void IsDegenerate_UsesMinimumSize()
    {
        var tinyBox = new BoxAnnotation(Guid.NewGuid(), AnnotationKind.Redact, new RectD(0, 0, 50, 2), Palette.Black, 1);
        var shortLine = new SegmentAnnotation(Guid.NewGuid(), AnnotationKind.Line, new PointD(0, 0), new PointD(2, 2), Palette.Black, 1);

        Assert.True(tinyBox.IsDegenerate(3));
        Assert.True(shortLine.IsDegenerate(3));
        Assert.False(Box(AnnotationKind.Redact).IsDegenerate(3));
        Assert.False(Segment(AnnotationKind.Line).IsDegenerate(3));
    }

    [Theory]
    [InlineData(ToolKind.Arrow, AnnotationKind.Arrow)]
    [InlineData(ToolKind.Line, AnnotationKind.Line)]
    [InlineData(ToolKind.Rectangle, AnnotationKind.Rectangle)]
    [InlineData(ToolKind.Blur, AnnotationKind.Blur)]
    [InlineData(ToolKind.Pixelate, AnnotationKind.Pixelate)]
    [InlineData(ToolKind.Redact, AnnotationKind.Redact)]
    public void Factory_MapsDrawingTools(ToolKind tool, AnnotationKind kind)
    {
        Assert.Equal(kind, AnnotationFactory.KindForTool(tool));
    }

    [Theory]
    [InlineData(ToolKind.Select)]
    [InlineData(ToolKind.Crop)]
    public void Factory_NonDrawingToolsHaveNoKind(ToolKind tool)
    {
        Assert.Null(AnnotationFactory.KindForTool(tool));
    }

    [Fact]
    public void Factory_CreatesSegmentsAndNormalizedBoxes()
    {
        var arrow = Assert.IsType<SegmentAnnotation>(AnnotationFactory.Create(AnnotationKind.Arrow, new PointD(1, 2), new PointD(30, 40), Palette.Blue, 4, false));
        var box = Assert.IsType<BoxAnnotation>(AnnotationFactory.Create(AnnotationKind.Pixelate, new PointD(30, 40), new PointD(1, 2), Palette.Blue, 4, false));

        Assert.Equal(new PointD(30, 40), arrow.End);
        Assert.Equal(new RectD(1, 2, 29, 38), box.Rect);
        Assert.NotEqual(arrow.Id, box.Id);
    }

    [Fact]
    public void Factory_ConstrainSnapsLinesAndSquaresBoxes()
    {
        var line = (SegmentAnnotation)AnnotationFactory.Create(AnnotationKind.Line, new PointD(0, 0), new PointD(10, 9), Palette.Blue, 4, true);
        var box = (BoxAnnotation)AnnotationFactory.Create(AnnotationKind.Rectangle, new PointD(0, 0), new PointD(10, 4), Palette.Blue, 4, true);

        Assert.Equal(line.End.X, line.End.Y, 6);
        Assert.Equal(new RectD(0, 0, 10, 10), box.Rect);
    }

    [Fact]
    public void UndoRedoStack_IsBoundedAndPushClearsRedo()
    {
        var stack = new UndoRedoStack<int>(0, capacity: 3);
        for (var i = 1; i <= 5; i++)
        {
            stack.Push(i);
        }

        Assert.Equal(3, stack.UndoCount);
        Assert.True(stack.Undo());
        Assert.True(stack.Undo());
        Assert.True(stack.Undo());
        Assert.False(stack.Undo());
        Assert.Equal(2, stack.Current);

        Assert.True(stack.Redo());
        stack.Push(42);
        Assert.False(stack.CanRedo);
        Assert.Equal(42, stack.Current);
    }
}
