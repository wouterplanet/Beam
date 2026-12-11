using Beam.Core.Geometry;

namespace Beam.Core.Tests.Geometry;

public class IntRectTests
{
    [Fact]
    public void Constructor_ClampsNegativeSizeToZero()
    {
        var r = new IntRect(5, 5, -3, -1);

        Assert.Equal(0, r.Width);
        Assert.Equal(0, r.Height);
        Assert.True(r.IsEmpty);
    }

    [Fact]
    public void Intersect_ReturnsOverlap()
    {
        var a = new IntRect(0, 0, 10, 10);
        var b = new IntRect(5, 3, 10, 10);

        Assert.Equal(IntRect.FromLTRB(5, 3, 10, 10), a.Intersect(b));
        Assert.Equal(a.Intersect(b), b.Intersect(a));
    }

    [Fact]
    public void Intersect_TouchingEdgesIsEmpty()
    {
        var a = new IntRect(0, 0, 10, 10);
        var b = new IntRect(10, 0, 5, 10);

        Assert.Equal(IntRect.Empty, a.Intersect(b));
        Assert.False(a.IntersectsWith(b));
    }

    [Fact]
    public void Intersect_DisjointIsEmpty()
    {
        Assert.True(new IntRect(0, 0, 2, 2).Intersect(new IntRect(-10, -10, 3, 3)).IsEmpty);
    }

    [Fact]
    public void Union_CoversBothAndIgnoresEmpty()
    {
        var a = new IntRect(-5, 2, 3, 3);
        var b = new IntRect(10, -1, 2, 2);

        Assert.Equal(IntRect.FromLTRB(-5, -1, 12, 5), a.Union(b));
        Assert.Equal(a, a.Union(IntRect.Empty));
        Assert.Equal(b, IntRect.Empty.Union(b));
        Assert.Equal(a, a.Union(new IntRect(100, 100, 0, 5)));
    }

    [Fact]
    public void Offset_MovesWithoutResizing()
    {
        var r = new IntRect(1, 2, 3, 4).Offset(-5, 10);

        Assert.Equal(new IntRect(-4, 12, 3, 4), r);
        Assert.Equal(r, new IntRect(1, 2, 3, 4).Offset(new IntPoint(-5, 10)));
    }

    [Fact]
    public void Contains_TreatsRightAndBottomAsExclusive()
    {
        var r = new IntRect(0, 0, 10, 5);

        Assert.True(r.Contains(new IntPoint(0, 0)));
        Assert.True(r.Contains(new IntPoint(9, 4)));
        Assert.False(r.Contains(new IntPoint(10, 4)));
        Assert.False(r.Contains(new IntPoint(9, 5)));
        Assert.False(r.Contains(new IntPoint(-1, 0)));
        Assert.True(r.Contains(new PointD(9.99, 4.99)));
        Assert.False(r.Contains(new PointD(10.0, 0)));
    }

    [Fact]
    public void Contains_Rect()
    {
        var outer = new IntRect(0, 0, 10, 10);

        Assert.True(outer.Contains(new IntRect(0, 0, 10, 10)));
        Assert.True(outer.Contains(new IntRect(2, 2, 3, 3)));
        Assert.False(outer.Contains(new IntRect(8, 8, 3, 1)));
    }

    [Fact]
    public void FromCorners_Normalizes()
    {
        Assert.Equal(IntRect.FromLTRB(2, 3, 8, 9), IntRect.FromCorners(new IntPoint(8, 3), new IntPoint(2, 9)));
    }
}

public class RectDTests
{
    [Theory]
    [InlineData(0.5, 0.5, 1.0, 1.0, 0, 0, 2, 2)]
    [InlineData(1.0, 2.0, 3.0, 4.0, 1, 2, 3, 4)]
    [InlineData(-0.2, -1.7, 0.4, 0.4, -1, -2, 2, 1)]
    public void ToOuterIntRect_FloorsTopLeftAndCeilsBottomRight(double x, double y, double w, double h, int ex, int ey, int ew, int eh)
    {
        Assert.Equal(new IntRect(ex, ey, ew, eh), new RectD(x, y, w, h).ToOuterIntRect());
    }

    [Fact]
    public void ToOuterIntRect_ContainsOriginal()
    {
        var d = new RectD(3.3, 7.9, 10.01, 0.2);
        var i = d.ToOuterIntRect();

        Assert.True(i.Left <= d.Left && i.Top <= d.Top && i.Right >= d.Right && i.Bottom >= d.Bottom);
    }
}

public class SelectionGeometryTests
{
    private static readonly IntRect Bounds = new(0, 0, 100, 80);

    [Fact]
    public void FromDrag_NormalizesReverseDrag()
    {
        var r = SelectionGeometry.FromDrag(new PointD(50, 40), new PointD(10, 5), Bounds);

        Assert.Equal(IntRect.FromLTRB(10, 5, 50, 40), r);
    }

    [Fact]
    public void FromDrag_ClampsToBounds()
    {
        var r = SelectionGeometry.FromDrag(new PointD(-20, -20), new PointD(500, 30), Bounds);

        Assert.Equal(IntRect.FromLTRB(0, 0, 100, 30), r);
    }

    [Fact]
    public void FromDrag_RoundsFractionalPositions()
    {
        var r = SelectionGeometry.FromDrag(new PointD(10.4, 10.6), new PointD(20.6, 20.4), Bounds);

        Assert.Equal(IntRect.FromLTRB(10, 11, 21, 20), r);
    }

    [Fact]
    public void FromDrag_ShiftMakesSquareUsingLargerExtent()
    {
        var r = SelectionGeometry.FromDrag(new PointD(10, 10), new PointD(40, 20), Bounds, square: true);

        Assert.Equal(new IntRect(10, 10, 30, 30), r);
    }

    [Fact]
    public void FromDrag_ShiftKeepsDragDirection()
    {
        var r = SelectionGeometry.FromDrag(new PointD(50, 50), new PointD(40, 30), Bounds, square: true);

        Assert.Equal(new IntRect(30, 30, 20, 20), r);
    }

    [Fact]
    public void FromDrag_SquareIsClampedToBounds()
    {
        var r = SelectionGeometry.FromDrag(new PointD(90, 10), new PointD(95, 60), Bounds, square: true);

        Assert.Equal(IntRect.FromLTRB(90, 10, 100, 60), r);
    }

    [Fact]
    public void Move_ClampsAndKeepsSize()
    {
        var start = new IntRect(10, 10, 30, 20);

        Assert.Equal(new IntRect(70, 60, 30, 20), SelectionGeometry.Move(start, new IntPoint(500, 500), Bounds));
        Assert.Equal(new IntRect(0, 0, 30, 20), SelectionGeometry.Move(start, new IntPoint(-500, -500), Bounds));
        Assert.Equal(new IntRect(15, 12, 30, 20), SelectionGeometry.Move(start, new IntPoint(5, 2), Bounds));
    }

    [Fact]
    public void Move_SelectionLargerThanBoundsPinsToOrigin()
    {
        var big = new IntRect(0, 0, 200, 200);

        Assert.Equal(new IntRect(0, 0, 200, 200), SelectionGeometry.Move(big, new IntPoint(10, 10), Bounds));
    }

    [Theory]
    [InlineData(HandleKind.TopLeft, 5, 5, 5, 5, 40, 30)]
    [InlineData(HandleKind.Top, 99, 2, 10, 2, 40, 30)]
    [InlineData(HandleKind.TopRight, 60, 0, 10, 0, 60, 30)]
    [InlineData(HandleKind.Right, 70, 99, 10, 10, 70, 30)]
    [InlineData(HandleKind.BottomRight, 50, 50, 10, 10, 50, 50)]
    [InlineData(HandleKind.Bottom, 0, 70, 10, 10, 40, 70)]
    [InlineData(HandleKind.BottomLeft, 2, 60, 2, 10, 40, 60)]
    [InlineData(HandleKind.Left, 0, 0, 0, 10, 40, 30)]
    public void Resize_MovesOnlyTheDraggedEdges(HandleKind handle, int px, int py, int l, int t, int r, int b)
    {
        var start = IntRect.FromLTRB(10, 10, 40, 30);

        Assert.Equal(IntRect.FromLTRB(l, t, r, b), SelectionGeometry.Resize(start, handle, new IntPoint(px, py), Bounds));
    }

    [Fact]
    public void Resize_FlippingPastOppositeEdgeNormalizes()
    {
        var start = IntRect.FromLTRB(10, 10, 40, 30);

        var r = SelectionGeometry.Resize(start, HandleKind.Right, new IntPoint(0, 0), Bounds);

        Assert.Equal(IntRect.FromLTRB(0, 10, 10, 30), r);
    }

    [Fact]
    public void Resize_ClampsPositionToBounds()
    {
        var start = IntRect.FromLTRB(10, 10, 40, 30);

        var r = SelectionGeometry.Resize(start, HandleKind.BottomRight, new IntPoint(1000, 1000), Bounds);

        Assert.Equal(IntRect.FromLTRB(10, 10, 100, 80), r);
    }

    [Fact]
    public void Resize_EnforcesMinimumSizeInsideBounds()
    {
        var start = IntRect.FromLTRB(90, 10, 100, 30);

        var r = SelectionGeometry.Resize(start, HandleKind.Left, new IntPoint(100, 10), Bounds, minSize: 8);

        Assert.Equal(8, r.Width);
        Assert.True(Bounds.Contains(r));
    }

    [Theory]
    [InlineData(HandleKind.None)]
    [InlineData(HandleKind.Move)]
    public void Resize_NonResizeHandleReturnsStart(HandleKind handle)
    {
        var start = IntRect.FromLTRB(10, 10, 40, 30);

        Assert.Equal(start, SelectionGeometry.Resize(start, handle, new IntPoint(0, 0), Bounds));
    }

    [Theory]
    [InlineData(10, 10, HandleKind.TopLeft)]
    [InlineData(30, 10, HandleKind.Top)]
    [InlineData(50, 10, HandleKind.TopRight)]
    [InlineData(50, 25, HandleKind.Right)]
    [InlineData(50, 40, HandleKind.BottomRight)]
    [InlineData(30, 40, HandleKind.Bottom)]
    [InlineData(10, 40, HandleKind.BottomLeft)]
    [InlineData(10, 25, HandleKind.Left)]
    [InlineData(12, 11, HandleKind.TopLeft)]
    [InlineData(20, 10.5, HandleKind.Top)]
    [InlineData(49.5, 33, HandleKind.Right)]
    [InlineData(25, 25, HandleKind.Move)]
    [InlineData(5, 5, HandleKind.None)]
    [InlineData(70, 25, HandleKind.None)]
    public void HitTest_HandlesThenEdgesThenInterior(double x, double y, HandleKind expected)
    {
        var rect = new RectD(10, 10, 40, 30);

        Assert.Equal(expected, SelectionGeometry.HitTest(rect, new PointD(x, y), tolerance: 4));
    }

    [Fact]
    public void ConstrainAngle_SnapsTo45Degrees()
    {
        var p = SelectionGeometry.ConstrainAngle(new PointD(0, 0), new PointD(10, 1));

        Assert.Equal(0, p.Y, 6);
        Assert.Equal(Math.Sqrt(101), p.X, 6);
    }
}

public class ToolbarLayoutTests
{
    private static readonly RectD Screen = new(0, 0, 1000, 800);
    private static readonly SizeD Vertical = new(40, 300);
    private static readonly SizeD Horizontal = new(300, 40);

    private static bool OnScreen(RectD r) =>
        r.Left >= Screen.Left && r.Top >= Screen.Top && r.Right <= Screen.Right && r.Bottom <= Screen.Bottom;

    private static bool Overlaps(RectD a, RectD b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    [Fact]
    public void PlaceVertical_PrefersRightOfSelection()
    {
        var r = ToolbarLayout.PlaceVertical(new RectD(100, 100, 200, 200), Vertical, Screen, 8);

        Assert.Equal(308, r.X);
        Assert.Equal(100, r.Y);
    }

    [Fact]
    public void PlaceVertical_FlipsLeftWhenNoRoomOnRight()
    {
        var r = ToolbarLayout.PlaceVertical(new RectD(700, 100, 290, 200), Vertical, Screen, 8);

        Assert.Equal(700 - 8 - 40, r.X);
        Assert.True(OnScreen(r));
    }

    [Fact]
    public void PlaceVertical_FullScreenSelectionPlacesInsideRightEdge()
    {
        var r = ToolbarLayout.PlaceVertical(Screen, Vertical, Screen, 8);

        Assert.Equal(1000 - 8 - 40, r.X);
        Assert.True(OnScreen(r));
    }

    [Fact]
    public void PlaceVertical_ClampsVerticallyOnScreen()
    {
        var r = ToolbarLayout.PlaceVertical(new RectD(100, 700, 50, 50), Vertical, Screen, 8);

        Assert.Equal(800 - 300, r.Y);
        Assert.True(OnScreen(r));
    }

    [Fact]
    public void PlaceHorizontal_PrefersBelowThenAbove()
    {
        var below = ToolbarLayout.PlaceHorizontal(new RectD(100, 100, 400, 200), Horizontal, Screen, 8);
        var above = ToolbarLayout.PlaceHorizontal(new RectD(100, 500, 400, 290), Horizontal, Screen, 8);

        Assert.Equal(308, below.Y);
        Assert.Equal(100, below.X);
        Assert.Equal(500 - 8 - 40, above.Y);
    }

    [Fact]
    public void PlaceHorizontal_FullScreenSelectionPlacesInsideBottomEdge()
    {
        var r = ToolbarLayout.PlaceHorizontal(Screen, Horizontal, Screen, 8);

        Assert.Equal(800 - 8 - 40, r.Y);
        Assert.True(OnScreen(r));
    }

    [Fact]
    public void PlaceHorizontal_ClampsHorizontallyOnScreen()
    {
        var r = ToolbarLayout.PlaceHorizontal(new RectD(900, 100, 50, 50), Horizontal, Screen, 8);

        Assert.Equal(1000 - 300, r.X);
        Assert.True(OnScreen(r));
    }

    [Fact]
    public void PlaceHorizontal_SlidesLeftOfAvoidRect()
    {
        var vertical = ToolbarLayout.PlaceVertical(Screen, Vertical, Screen, 8);
        var avoid = new RectD(vertical.X, 500, vertical.Width, 300);

        var r = ToolbarLayout.PlaceHorizontal(new RectD(700, 0, 290, 800), Horizontal, Screen, 8, avoid);

        Assert.False(Overlaps(r, avoid));
        Assert.Equal(avoid.Left - 8 - 300, r.X);
        Assert.True(OnScreen(r));
    }

    [Fact]
    public void PlaceHorizontal_SlidesRightOfAvoidWhenNoRoomOnLeft()
    {
        var avoid = new RectD(50, 700, 40, 100);

        var r = ToolbarLayout.PlaceHorizontal(new RectD(0, 0, 1000, 800), Horizontal, Screen, 8, avoid);

        Assert.False(Overlaps(r, avoid));
        Assert.Equal(98, r.X);
        Assert.True(OnScreen(r));
    }
}
