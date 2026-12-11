using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Beam.Core.Annotations;
using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.UI.Rendering;
using CoreModifiers = Beam.Core.Capture.InputModifiers;

namespace Beam.UI.Capture;

/// <summary>
/// Draws the frozen capture for one monitor (source pixels, dimming, annotation layer and selection chrome) and
/// forwards pointer input to the shared <see cref="CaptureEditor"/> in image coordinates.
/// </summary>
internal sealed class OverlaySurface : Control
{
    private const double HitToleranceLogical = 8;
    private const double HandleSize = 9;
    private static readonly IBrush DimBrush = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0));
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.FromRgb(0x34, 0x78, 0xF6));
    private static readonly IPen SelectionPen = new Pen(SelectionBrush, 1.5);
    private static readonly IPen HoverPen = new Pen(SelectionBrush, 3);
    private static readonly IPen HandlePen = new Pen(SelectionBrush, 1.5);
    private static readonly IPen CropPenLight = new Pen(Brushes.White, 1.5, new DashStyle([4, 4], 0));
    private static readonly IPen CropPenDark = new Pen(Brushes.Black, 1.5, new DashStyle([4, 4], 4));
    private static readonly IPen FreeformPen = new Pen(SelectionBrush, 2, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round);
    private static readonly IBrush PillBrush = new SolidColorBrush(Color.FromArgb(230, 0x10, 0x1B, 0x40));
    private static readonly IBrush ShadowBrush = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0));
    private static readonly Typeface LabelTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

    private readonly CaptureSession _session;
    private Point? _panStart;
    private bool _leftDown;

    public OverlaySurface(CaptureSession session, OverlayViewport viewport)
    {
        _session = session;
        Viewport = viewport;
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        ContextRequested += (_, e) =>
        {
            if (!_leftDown && _panStart is null)
            {
                _session.ShowContextMenu(this);
            }

            e.Handled = true;
        };
    }

    public OverlayViewport Viewport { get; }

    private CaptureEditor Editor => _session.Editor;

    private double Tolerance => HitToleranceLogical * Viewport.ImagePixelsPerLogical;

    public override void Render(DrawingContext context)
    {
        var editor = Editor;
        var content = AnnotationRenderer.ToRect(Viewport.Content);
        using (context.PushTransform(Viewport.ImageToLogical))
        {
            var mode = Viewport.Zoom >= 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality;
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
            {
                context.DrawImage(_session.SourceBitmap, content, content);
            }

            if (editor.Region is { } region)
            {
                using (context.PushGeometryClip(RegionGeometry(region)))
                {
                    AnnotationRenderer.DrawAnnotations(context, editor.Annotations, _session.Effects);
                    if (editor.DraftAnnotation is { } draft)
                    {
                        AnnotationRenderer.Draw(context, draft, _session.Effects);
                    }

                    if (_session.ActiveWatermark is { } watermark)
                    {
                        AnnotationRenderer.DrawWatermark(context, watermark, region.Bounds);
                    }
                }
            }

            context.DrawGeometry(DimBrush, null, DimGeometry(editor, content));
        }

        DrawChrome(context, editor);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        Focus();
        if (point.Properties.IsMiddleButtonPressed && Viewport.IsZoomed)
        {
            _panStart = point.Position;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed || _session.IsBusy)
        {
            return;
        }

        _leftDown = true;
        e.Pointer.Capture(this);
        Editor.PointerPressed(Viewport.ToImage(point.Position), ToModifiers(e.KeyModifiers), Tolerance);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_panStart is { } start)
        {
            Viewport.PanBy(position - start);
            _panStart = position;
            InvalidateVisual();
            _session.OnViewportChanged(this);
            return;
        }

        var image = Viewport.ToImage(position);
        if (Editor.IsInteracting)
        {
            Editor.PointerMoved(image, ToModifiers(e.KeyModifiers));
        }
        else if (Editor.Phase == EditorPhase.Selecting)
        {
            _session.UpdateHover(image);
        }

        UpdateCursor(image);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_panStart is not null && e.InitialPressMouseButton == MouseButton.Middle)
        {
            _panStart = null;
            e.Pointer.Capture(null);
            return;
        }

        if (e.InitialPressMouseButton != MouseButton.Left || !_leftDown)
        {
            return;
        }

        _leftDown = false;
        var image = Viewport.ToImage(e.GetPosition(this));
        Editor.PointerReleased(image, ToModifiers(e.KeyModifiers));
        e.Pointer.Capture(null);
        UpdateCursor(image);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _panStart = null;
        if (_leftDown)
        {
            // Capture was taken away mid-drag (e.g. a system dialog); abandon the gesture rather than commit it.
            _leftDown = false;
            if (Editor.IsInteracting)
            {
                Editor.Escape();
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Editor.Phase != EditorPhase.Editing || Editor.IsInteracting)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            ZoomAt(position, Viewport.Zoom * Math.Pow(1.25, e.Delta.Y));
        }
        else if (Viewport.IsZoomed)
        {
            var delta = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? new Vector(e.Delta.Y, e.Delta.X) : e.Delta;
            Viewport.PanBy(delta * 60);
            InvalidateVisual();
            _session.OnViewportChanged(this);
        }

        e.Handled = true;
    }

    public void ZoomAt(Point logical, double zoom)
    {
        Viewport.ZoomAt(logical, zoom);
        InvalidateVisual();
        _session.OnViewportChanged(this);
    }

    public void ZoomBy(double factor) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), Viewport.Zoom * factor);

    public void ResetZoom()
    {
        Viewport.Reset();
        InvalidateVisual();
        _session.OnViewportChanged(this);
    }

    private void UpdateCursor(PointD image)
    {
        var hint = Editor.GetCursor(image, Tolerance);
        var type = hint switch
        {
            CursorHint.Move => StandardCursorType.SizeAll,
            CursorHint.SizeNwse => StandardCursorType.TopLeftCorner,
            CursorHint.SizeNesw => StandardCursorType.TopRightCorner,
            CursorHint.SizeNs => StandardCursorType.SizeNorthSouth,
            CursorHint.SizeWe => StandardCursorType.SizeWestEast,
            CursorHint.Hand => StandardCursorType.Hand,
            _ => StandardCursorType.Cross,
        };
        if (_cursorType != type)
        {
            _cursorType = type;
            Cursor = new Cursor(type);
        }
    }

    private StandardCursorType _cursorType = StandardCursorType.Cross;

    private static CoreModifiers ToModifiers(KeyModifiers m) =>
        (m.HasFlag(KeyModifiers.Shift) ? CoreModifiers.Shift : CoreModifiers.None)
        | (m.HasFlag(KeyModifiers.Control) ? CoreModifiers.Control : CoreModifiers.None)
        | (m.HasFlag(KeyModifiers.Alt) ? CoreModifiers.Alt : CoreModifiers.None);

    private static Geometry RegionGeometry(CaptureRegion region)
    {
        if (!region.IsFreeform)
        {
            return new RectangleGeometry(AnnotationRenderer.ToRect(region.Bounds));
        }

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            AddPolygon(g, region.Polygon);
        }

        return geometry;
    }

    private static Geometry DimGeometry(CaptureEditor editor, Rect content)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.SetFillRule(FillRule.EvenOdd);
        g.BeginFigure(content.TopLeft, true);
        g.LineTo(content.TopRight);
        g.LineTo(content.BottomRight);
        g.LineTo(content.BottomLeft);
        g.EndFigure(true);

        if (editor.DraftSelection is { } draft)
        {
            AddRect(g, draft);
        }
        else if (editor.Region is { } region && editor.Phase == EditorPhase.Editing)
        {
            if (region.IsFreeform)
            {
                AddPolygon(g, region.Polygon);
            }
            else
            {
                AddRect(g, region.Bounds);
            }
        }
        else if (editor.HoverCandidate is { } hover)
        {
            AddRect(g, hover);
        }

        return geometry;
    }

    private static void AddRect(StreamGeometryContext g, IntRect r)
    {
        if (r.IsEmpty)
        {
            return;
        }

        g.BeginFigure(new Point(r.Left, r.Top), true);
        g.LineTo(new Point(r.Right, r.Top));
        g.LineTo(new Point(r.Right, r.Bottom));
        g.LineTo(new Point(r.Left, r.Bottom));
        g.EndFigure(true);
    }

    private static void AddPolygon(StreamGeometryContext g, IReadOnlyList<PointD> polygon)
    {
        if (polygon.Count < 3)
        {
            return;
        }

        g.BeginFigure(AnnotationRenderer.ToPoint(polygon[0]), true);
        for (var i = 1; i < polygon.Count; i++)
        {
            g.LineTo(AnnotationRenderer.ToPoint(polygon[i]));
        }

        g.EndFigure(true);
    }

    /// <summary>Selection outline, handles and labels are drawn in logical pixels so they stay crisp at any zoom.</summary>
    private void DrawChrome(DrawingContext context, CaptureEditor editor)
    {
        if (editor.DraftFreeform.Count > 1)
        {
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                g.BeginFigure(Viewport.ToLogical(editor.DraftFreeform[0]), false);
                for (var i = 1; i < editor.DraftFreeform.Count; i++)
                {
                    g.LineTo(Viewport.ToLogical(editor.DraftFreeform[i]));
                }

                g.EndFigure(false);
            }

            context.DrawGeometry(null, FreeformPen, path);
            return;
        }

        if (editor.DraftSelection is { } draft)
        {
            var rect = Snap(Viewport.ToLogical(draft.ToRectD()));
            context.DrawRectangle(null, SelectionPen, rect);
            DrawDimensions(context, rect, draft.Width, draft.Height);
            return;
        }

        if (editor.Phase == EditorPhase.Selecting)
        {
            if (editor.HoverCandidate is { } hover)
            {
                var rect = Snap(Viewport.ToLogical(hover.ToRectD())).Deflate(1.5);
                context.DrawRectangle(null, HoverPen, rect);
                DrawDimensions(context, rect, hover.Width, hover.Height);
            }

            return;
        }

        if (editor.Region is not { } region)
        {
            return;
        }

        var bounds = Snap(Viewport.ToLogical(region.Bounds.ToRectD()));
        if (region.IsFreeform)
        {
            var outline = new StreamGeometry();
            using (var g = outline.Open())
            {
                g.BeginFigure(Viewport.ToLogical(region.Polygon[0]), false);
                foreach (var p in region.Polygon.Skip(1))
                {
                    g.LineTo(Viewport.ToLogical(p));
                }

                g.EndFigure(true);
            }

            context.DrawGeometry(null, SelectionPen, outline);
        }
        else
        {
            context.DrawRectangle(null, SelectionPen, bounds);
        }

        if (!editor.IsInteracting || editor.DraftAnnotation is null)
        {
            foreach (var handle in SelectionGeometry.ResizeHandles)
            {
                var p = Viewport.ToLogical(SelectionGeometry.HandlePosition(region.Bounds.ToRectD(), handle));
                var r = new Rect(p.X - (HandleSize / 2), p.Y - (HandleSize / 2), HandleSize, HandleSize);
                context.DrawRectangle(Brushes.White, HandlePen, r, 2, 2);
            }
        }

        DrawDimensions(context, bounds, region.Bounds.Width, region.Bounds.Height);

        if (editor.SelectedAnnotation is { } selected && editor.DraftAnnotation is null)
        {
            foreach (var hp in selected.HandlePoints)
            {
                var p = Viewport.ToLogical(hp);
                context.DrawEllipse(Brushes.White, HandlePen, p, HandleSize / 2, HandleSize / 2);
            }
        }

        if (editor.CropDraft is { } crop)
        {
            var rect = Snap(Viewport.ToLogical(crop.ToRectD()));
            context.DrawRectangle(null, CropPenLight, rect);
            context.DrawRectangle(null, CropPenDark, rect);
            DrawDimensions(context, rect, crop.Width, crop.Height);
        }
    }

    private void DrawDimensions(DrawingContext context, Rect rect, int width, int height)
    {
        var label = string.Format(CultureInfo.InvariantCulture, "{0} × {1}", width, height);
        var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelTypeface, 14, Brushes.White);
        var x = Math.Clamp(rect.Left, 4, Math.Max(4, Bounds.Width - text.Width - 4));
        var y = rect.Top - text.Height - 6;
        if (y >= 0)
        {
            // Above the selection the surroundings are dimmed, so plain text (as in the approved reference) reads well.
            var shadow = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelTypeface, 14, ShadowBrush);
            context.DrawText(shadow, new Point(x + 1, y + 1));
            context.DrawText(text, new Point(x, y));
            return;
        }

        var pill = new Rect(x + 6, Math.Max(0, rect.Top) + 6, text.Width + 12, text.Height + 6);
        context.DrawRectangle(PillBrush, null, pill, 6, 6);
        context.DrawText(text, new Point(pill.X + 6, pill.Y + 3));
    }

    /// <summary>Align a 1.5 px outline to the device pixel grid so it renders crisply.</summary>
    private Rect Snap(Rect r)
    {
        var s = Viewport.RenderScaling;
        double Round(double v) => Math.Round(v * s) / s;
        return new Rect(new Point(Round(r.Left), Round(r.Top)), new Point(Round(r.Right), Round(r.Bottom)));
    }
}
