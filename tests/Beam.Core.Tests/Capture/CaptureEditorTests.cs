using Beam.Core.Annotations;
using Beam.Core.Capture;
using Beam.Core.Geometry;

namespace Beam.Core.Tests.Capture;

public class CaptureEditorTests
{
    private const double Tolerance = 4;
    private static readonly IntRect Image = new(0, 0, 200, 150);

    private static CaptureEditor NewEditor(CaptureMode mode = CaptureMode.Region, ToolKind initialTool = ToolKind.Select, double scale = 1) =>
        new(Image, mode, initialTool, Palette.Red, StrokeThickness.Medium, scale);

    private static CaptureEditor EditingEditor(IntRect region, ToolKind initialTool = ToolKind.Select)
    {
        var editor = NewEditor(initialTool: initialTool);
        editor.SelectRegion(CaptureRegion.Rectangle(region));
        return editor;
    }

    private static void Drag(CaptureEditor editor, PointD from, PointD to, InputModifiers modifiers = InputModifiers.None)
    {
        editor.PointerPressed(from, modifiers, Tolerance);
        editor.PointerMoved(new PointD((from.X + to.X) / 2, (from.Y + to.Y) / 2), modifiers);
        editor.PointerMoved(to, modifiers);
        editor.PointerReleased(to, modifiers);
    }

    private static Annotation DrawRectangle(CaptureEditor editor, PointD from, PointD to)
    {
        editor.SetTool(ToolKind.Rectangle);
        Drag(editor, from, to);
        return Assert.Single(editor.Annotations, a => a.Id == editor.SelectedAnnotationId);
    }

    [Fact]
    public void DragToSelect_CommitsRegionAndEntersEditing()
    {
        var editor = NewEditor();
        Assert.Equal(EditorPhase.Selecting, editor.Phase);

        Drag(editor, new PointD(10, 10), new PointD(60, 40));

        Assert.Equal(EditorPhase.Editing, editor.Phase);
        Assert.Equal(new IntRect(10, 10, 50, 30), editor.Region!.Bounds);
        Assert.False(editor.Region.IsFreeform);
        Assert.Null(editor.DraftSelection);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void DragToSelect_WithShiftProducesSquare()
    {
        var editor = NewEditor();

        Drag(editor, new PointD(10, 10), new PointD(70, 30), InputModifiers.Shift);

        Assert.Equal(new IntRect(10, 10, 60, 60), editor.Region!.Bounds);
    }

    [Fact]
    public void DragToSelect_IsClampedToImage()
    {
        var editor = NewEditor();

        Drag(editor, new PointD(150, 100), new PointD(900, 900));

        Assert.Equal(IntRect.FromLTRB(150, 100, 200, 150), editor.Region!.Bounds);
    }

    [Fact]
    public void ClickWithoutDrag_CommitsHoverCandidate()
    {
        var editor = NewEditor(CaptureMode.Window);
        editor.SetHoverCandidate(new IntRect(-10, 20, 50, 50));

        editor.PointerPressed(new PointD(5, 30), InputModifiers.None, Tolerance);
        editor.PointerReleased(new PointD(6, 31), InputModifiers.None);

        Assert.Equal(EditorPhase.Editing, editor.Phase);
        Assert.Equal(new IntRect(0, 20, 40, 50), editor.Region!.Bounds);
        Assert.Null(editor.HoverCandidate);
    }

    [Fact]
    public void ClickWithoutDragOrCandidate_StaysSelecting()
    {
        var editor = NewEditor();

        editor.PointerPressed(new PointD(5, 30), InputModifiers.None, Tolerance);
        editor.PointerReleased(new PointD(5, 30), InputModifiers.None);

        Assert.Equal(EditorPhase.Selecting, editor.Phase);
        Assert.Null(editor.Region);
    }

    [Fact]
    public void SetHoverCandidate_OutsideImageBecomesNull()
    {
        var editor = NewEditor();

        editor.SetHoverCandidate(new IntRect(500, 500, 10, 10));

        Assert.Null(editor.HoverCandidate);
    }

    [Fact]
    public void InitialTool_IsAppliedOnlyAfterRegionCommit()
    {
        var editor = NewEditor(initialTool: ToolKind.Arrow);
        Assert.Equal(ToolKind.Select, editor.Tool);

        Drag(editor, new PointD(10, 10), new PointD(60, 40));

        Assert.Equal(ToolKind.Arrow, editor.Tool);
    }

    [Fact]
    public void InitialCropTool_StartsAsSelect()
    {
        var editor = EditingEditor(new IntRect(10, 10, 50, 50), ToolKind.Crop);

        Assert.Equal(ToolKind.Select, editor.Tool);
    }

    [Fact]
    public void Freeform_CommitsPolygonRegion()
    {
        var editor = NewEditor(CaptureMode.Freeform);

        editor.PointerPressed(new PointD(10, 10), InputModifiers.None, Tolerance);
        editor.PointerMoved(new PointD(50, 10), InputModifiers.None);
        editor.PointerMoved(new PointD(50.5, 10), InputModifiers.None);
        editor.PointerMoved(new PointD(50, 50), InputModifiers.None);
        editor.PointerMoved(new PointD(10, 50), InputModifiers.None);
        editor.PointerReleased(new PointD(10, 50), InputModifiers.None);

        Assert.Equal(EditorPhase.Editing, editor.Phase);
        var region = editor.Region!;
        Assert.True(region.IsFreeform);
        Assert.Equal(new IntRect(10, 10, 40, 40), region.Bounds);
        Assert.Equal(new[] { new PointD(10, 10), new PointD(50, 10), new PointD(50, 50), new PointD(10, 50) }, region.Polygon);
        Assert.Empty(editor.DraftFreeform);
    }

    [Fact]
    public void Freeform_PointsAreClampedToImage()
    {
        var editor = NewEditor(CaptureMode.Freeform);

        editor.PointerPressed(new PointD(-20, -20), InputModifiers.None, Tolerance);
        editor.PointerMoved(new PointD(300, -5), InputModifiers.None);
        editor.PointerMoved(new PointD(300, 300), InputModifiers.None);
        editor.PointerReleased(new PointD(300, 300), InputModifiers.None);

        var region = editor.Region!;
        Assert.Equal(Image, region.Bounds);
        Assert.All(region.Polygon, p => Assert.True(p.X >= 0 && p.X <= 200 && p.Y >= 0 && p.Y <= 150));
    }

    [Fact]
    public void Freeform_DegeneratePolygonIsIgnored()
    {
        var editor = NewEditor(CaptureMode.Freeform);

        editor.PointerPressed(new PointD(10, 10), InputModifiers.None, Tolerance);
        editor.PointerMoved(new PointD(50, 50), InputModifiers.None);
        editor.PointerMoved(new PointD(90, 90), InputModifiers.None);
        editor.PointerReleased(new PointD(90, 90), InputModifiers.None);

        Assert.Equal(EditorPhase.Selecting, editor.Phase);
        Assert.Null(editor.Region);
    }

    [Fact]
    public void DrawingAnnotation_AddsAndSelectsIt()
    {
        var editor = EditingEditor(Image);
        editor.SetTool(ToolKind.Rectangle);

        Drag(editor, new PointD(20, 20), new PointD(60, 50));

        var box = Assert.IsType<BoxAnnotation>(Assert.Single(editor.Annotations));
        Assert.Equal(AnnotationKind.Rectangle, box.Kind);
        Assert.Equal(new RectD(20, 20, 40, 30), box.Rect);
        Assert.Equal(Palette.Red, box.Color);
        Assert.Equal(4, box.Thickness);
        Assert.Equal(box.Id, editor.SelectedAnnotationId);
        Assert.Null(editor.DraftAnnotation);
        Assert.True(editor.CanUndo);
    }

    [Fact]
    public void DrawingAnnotation_UsesScaledStrokeWidth()
    {
        var editor = new CaptureEditor(Image, CaptureMode.Region, ToolKind.Arrow, Palette.Blue, StrokeThickness.Thick, imageScale: 1.5);
        editor.SelectRegion(CaptureRegion.Rectangle(Image));

        Drag(editor, new PointD(20, 20), new PointD(80, 20));

        var arrow = Assert.IsType<SegmentAnnotation>(Assert.Single(editor.Annotations));
        Assert.Equal(12, arrow.Thickness);
        Assert.Equal(AnnotationKind.Arrow, arrow.Kind);
    }

    [Theory]
    [InlineData(ToolKind.Arrow)]
    [InlineData(ToolKind.Rectangle)]
    [InlineData(ToolKind.Redact)]
    public void DegenerateAnnotation_IsIgnored(ToolKind tool)
    {
        var editor = EditingEditor(Image);
        editor.SetTool(tool);

        editor.PointerPressed(new PointD(20, 20), InputModifiers.None, Tolerance);
        editor.PointerReleased(new PointD(21, 21), InputModifiers.None);

        Assert.Empty(editor.Annotations);
        Assert.Null(editor.SelectedAnnotationId);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void DrawingThenUndoRedo_RestoresAnnotations()
    {
        var editor = EditingEditor(Image);
        var drawn = DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));

        Assert.True(editor.Undo());
        Assert.Empty(editor.Annotations);
        Assert.Null(editor.SelectedAnnotationId);
        Assert.False(editor.CanUndo);
        Assert.True(editor.CanRedo);

        Assert.True(editor.Redo());
        Assert.Equal(drawn, Assert.Single(editor.Annotations));
        Assert.False(editor.CanRedo);
    }

    [Fact]
    public void MovingAnnotation_IsUndoable()
    {
        var editor = EditingEditor(Image);
        var drawn = (BoxAnnotation)DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));
        editor.SetTool(ToolKind.Select);
        Assert.Equal(drawn.Id, editor.SelectedAnnotationId);

        // Press on the outline away from any handle.
        Drag(editor, new PointD(20, 27), new PointD(30, 37));

        var moved = Assert.IsType<BoxAnnotation>(Assert.Single(editor.Annotations));
        Assert.Equal(new RectD(30, 30, 40, 30), moved.Rect);
        Assert.Equal(drawn.Id, moved.Id);
        Assert.Equal(Image, editor.Region!.Bounds);

        Assert.True(editor.Undo());
        Assert.Equal(drawn.Rect, ((BoxAnnotation)Assert.Single(editor.Annotations)).Rect);

        Assert.True(editor.Redo());
        Assert.Equal(moved.Rect, ((BoxAnnotation)Assert.Single(editor.Annotations)).Rect);
    }

    [Fact]
    public void ResizingAnnotationHandle_IsUndoable()
    {
        var editor = EditingEditor(Image);
        var drawn = (BoxAnnotation)DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));
        editor.SetTool(ToolKind.Select);

        Drag(editor, new PointD(60, 50), new PointD(80, 70));

        Assert.Equal(new RectD(20, 20, 60, 50), ((BoxAnnotation)Assert.Single(editor.Annotations)).Rect);
        Assert.True(editor.Undo());
        Assert.Equal(drawn.Rect, ((BoxAnnotation)Assert.Single(editor.Annotations)).Rect);
    }

    [Fact]
    public void ResizingSelectionHandle_IsUndoable()
    {
        var editor = EditingEditor(new IntRect(10, 10, 50, 50));

        Drag(editor, new PointD(60, 60), new PointD(100, 90));

        Assert.Equal(IntRect.FromLTRB(10, 10, 100, 90), editor.Region!.Bounds);
        Assert.True(editor.Undo());
        Assert.Equal(new IntRect(10, 10, 50, 50), editor.Region!.Bounds);
    }

    [Fact]
    public void MovingSelection_IsClampedToImage()
    {
        var editor = EditingEditor(new IntRect(10, 10, 50, 50));

        Drag(editor, new PointD(30, 30), new PointD(400, 30));

        Assert.Equal(new IntRect(150, 10, 50, 50), editor.Region!.Bounds);
    }

    [Fact]
    public void DragOutsideRegionInEditing_ReselectsUndoably()
    {
        var editor = EditingEditor(new IntRect(10, 10, 50, 50));

        Drag(editor, new PointD(150, 100), new PointD(180, 140));

        Assert.Equal(IntRect.FromLTRB(150, 100, 180, 140), editor.Region!.Bounds);
        Assert.True(editor.Undo());
        Assert.Equal(new IntRect(10, 10, 50, 50), editor.Region!.Bounds);
    }

    [Fact]
    public void DrawingToolOnSelectionEdge_DrawsInsteadOfResizing()
    {
        var region = new IntRect(10, 10, 100, 100);
        var editor = EditingEditor(region);
        editor.SetTool(ToolKind.Rectangle);

        Drag(editor, new PointD(10, 30), new PointD(40, 60));

        Assert.Equal(region, editor.Region!.Bounds);
        Assert.Single(editor.Annotations);
    }

    [Fact]
    public void DrawingToolOnSelectionCorner_ResizesSelection()
    {
        var editor = EditingEditor(new IntRect(10, 10, 100, 100));
        editor.SetTool(ToolKind.Rectangle);

        Drag(editor, new PointD(110, 110), new PointD(150, 130));

        Assert.Equal(IntRect.FromLTRB(10, 10, 150, 130), editor.Region!.Bounds);
        Assert.Empty(editor.Annotations);
    }

    [Fact]
    public void Escape_CancelsInteractionThenToolThenCapture()
    {
        var editor = EditingEditor(Image);
        editor.SetTool(ToolKind.Rectangle);
        var preferenceChanges = 0;
        editor.PreferencesChanged += (_, _) => preferenceChanges++;

        editor.PointerPressed(new PointD(20, 20), InputModifiers.None, Tolerance);
        editor.PointerMoved(new PointD(60, 60), InputModifiers.None);
        Assert.NotNull(editor.DraftAnnotation);

        Assert.Equal(EscapeResult.InteractionCancelled, editor.Escape());
        Assert.False(editor.IsInteracting);
        Assert.Null(editor.DraftAnnotation);
        Assert.Equal(ToolKind.Rectangle, editor.Tool);

        // The cancelled drag must not commit on a stray release.
        editor.PointerReleased(new PointD(60, 60), InputModifiers.None);
        Assert.Empty(editor.Annotations);

        Assert.Equal(EscapeResult.ToolDeselected, editor.Escape());
        Assert.Equal(ToolKind.Select, editor.Tool);
        Assert.Equal(1, preferenceChanges);

        Assert.Equal(EscapeResult.CancelCapture, editor.Escape());
        Assert.Equal(EditorPhase.Editing, editor.Phase);
    }

    [Fact]
    public void Escape_WhileSelectingDragCancelsDraft()
    {
        var editor = NewEditor();
        editor.PointerPressed(new PointD(10, 10), InputModifiers.None, Tolerance);
        editor.PointerMoved(new PointD(80, 80), InputModifiers.None);
        Assert.NotNull(editor.DraftSelection);

        Assert.Equal(EscapeResult.InteractionCancelled, editor.Escape());
        Assert.Null(editor.DraftSelection);
        Assert.Equal(EscapeResult.CancelCapture, editor.Escape());
    }

    [Fact]
    public void Crop_PushesUndoableRegionAndReturnsToSelect()
    {
        var original = new IntRect(10, 10, 100, 100);
        var editor = EditingEditor(original);
        editor.SetTool(ToolKind.Crop);
        var preferenceChanges = 0;
        editor.PreferencesChanged += (_, _) => preferenceChanges++;

        Drag(editor, new PointD(50, 50), new PointD(500, 500));

        Assert.Equal(IntRect.FromLTRB(50, 50, 110, 110), editor.Region!.Bounds);
        Assert.Equal(ToolKind.Select, editor.Tool);
        Assert.Equal(1, preferenceChanges);
        Assert.Null(editor.CropDraft);

        Assert.True(editor.Undo());
        Assert.Equal(original, editor.Region!.Bounds);
    }

    [Fact]
    public void Crop_KeepsAnnotations()
    {
        var editor = EditingEditor(Image);
        var drawn = DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));
        editor.SetTool(ToolKind.Crop);

        Drag(editor, new PointD(10, 10), new PointD(100, 100));

        Assert.Equal(drawn, Assert.Single(editor.Annotations));
    }

    [Fact]
    public void Crop_TooSmallKeepsCropTool()
    {
        var original = new IntRect(10, 10, 100, 100);
        var editor = EditingEditor(original);
        editor.SetTool(ToolKind.Crop);

        Drag(editor, new PointD(50, 50), new PointD(51, 51));

        Assert.Equal(original, editor.Region!.Bounds);
        Assert.Equal(ToolKind.Crop, editor.Tool);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void SetColor_OnSelectedAnnotationIsUndoable()
    {
        var editor = EditingEditor(Image);
        DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));

        editor.SetColor(Palette.Blue);

        Assert.Equal(Palette.Blue, ((BoxAnnotation)Assert.Single(editor.Annotations)).Color);
        Assert.Equal(Palette.Blue, editor.Color);

        Assert.True(editor.Undo());
        Assert.Equal(Palette.Red, ((BoxAnnotation)Assert.Single(editor.Annotations)).Color);
        Assert.Equal(Palette.Blue, editor.Color);
    }

    [Fact]
    public void SetColor_DoesNotRecolorBlur()
    {
        var editor = EditingEditor(Image);
        editor.SetTool(ToolKind.Blur);
        Drag(editor, new PointD(20, 20), new PointD(60, 50));

        editor.SetColor(Palette.Blue);

        Assert.Equal(Palette.Red, ((BoxAnnotation)Assert.Single(editor.Annotations)).Color);
        Assert.True(editor.Undo());
        Assert.Empty(editor.Annotations);
    }

    [Fact]
    public void SetThickness_UpdatesSelectedSegmentUndoably()
    {
        var editor = EditingEditor(Image);
        editor.SetTool(ToolKind.Line);
        Drag(editor, new PointD(20, 20), new PointD(80, 20));

        editor.SetThickness(StrokeThickness.Thick);

        Assert.Equal(8, ((SegmentAnnotation)Assert.Single(editor.Annotations)).Thickness);
        Assert.True(editor.Undo());
        Assert.Equal(4, ((SegmentAnnotation)Assert.Single(editor.Annotations)).Thickness);
    }

    [Fact]
    public void DeleteSelected_RemovesUndoably()
    {
        var editor = EditingEditor(Image);
        var drawn = DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));

        Assert.True(editor.DeleteSelected());
        Assert.Empty(editor.Annotations);
        Assert.Null(editor.SelectedAnnotationId);
        Assert.False(editor.DeleteSelected());

        Assert.True(editor.Undo());
        Assert.Equal(drawn, Assert.Single(editor.Annotations));
    }

    [Fact]
    public void SetTool_DrawingToolClearsSelection()
    {
        var editor = EditingEditor(Image);
        DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));

        editor.SetTool(ToolKind.Select);
        Assert.NotNull(editor.SelectedAnnotationId);

        editor.SetTool(ToolKind.Arrow);
        Assert.Null(editor.SelectedAnnotationId);
    }

    [Fact]
    public void PreferencesChanged_RaisedForToolColorAndThicknessButNotSameTool()
    {
        var editor = EditingEditor(Image);
        var count = 0;
        editor.PreferencesChanged += (_, _) => count++;

        editor.SetTool(ToolKind.Select);
        Assert.Equal(0, count);

        editor.SetTool(ToolKind.Arrow);
        editor.SetColor(Palette.Green);
        editor.SetThickness(StrokeThickness.Thin);

        Assert.Equal(3, count);
        Assert.Equal(ToolKind.Arrow, editor.Tool);
        Assert.Equal(Palette.Green, editor.Color);
        Assert.Equal(2, editor.StrokeWidth);
    }

    [Fact]
    public void CanUndo_IsFalseWhileSelecting()
    {
        var editor = NewEditor();

        Assert.False(editor.CanUndo);
        Assert.False(editor.CanRedo);
        Assert.False(editor.Undo());
        Assert.False(editor.Redo());
    }

    [Fact]
    public void UndoRedo_IgnoredDuringInteraction()
    {
        var editor = EditingEditor(Image);
        DrawRectangle(editor, new PointD(20, 20), new PointD(60, 50));
        editor.PointerPressed(new PointD(100, 100), InputModifiers.None, Tolerance);

        Assert.True(editor.IsInteracting);
        Assert.False(editor.Undo());
        Assert.False(editor.DeleteSelected());
    }
}
