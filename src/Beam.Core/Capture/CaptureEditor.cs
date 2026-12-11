using System.Collections.Immutable;
using Beam.Core.Annotations;
using Beam.Core.Geometry;

namespace Beam.Core.Capture;

public enum EditorPhase
{
    /// <summary>No region chosen yet; mode toolbar visible.</summary>
    Selecting,

    /// <summary>Region chosen; annotation and export toolbars visible.</summary>
    Editing,
}

[Flags]
public enum InputModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
}

public enum EscapeResult
{
    InteractionCancelled,
    ToolDeselected,
    CancelCapture,
}

public enum CursorHint
{
    Cross,
    Move,
    SizeNwse,
    SizeNesw,
    SizeNs,
    SizeWe,
    Hand,
}

/// <summary>Undoable editor state: the export region and the annotation layer.</summary>
public sealed record EditorState(CaptureRegion Region, ImmutableList<Annotation> Annotations);

/// <summary>
/// Platform-neutral interaction model for the capture overlay (CAP-01..CAP-06, EDT-02..EDT-05).
/// The UI translates pointer input to image coordinates and renders the exposed state.
/// </summary>
public sealed class CaptureEditor
{
    private const double MinAnnotationSize = 3;

    private UndoRedoStack<EditorState>? _history;
    private EditorState? _live;
    private Interaction _interaction;
    private PointD _press;
    private HandleKind _selectionHandle;
    private int _annotationHandle = -1;
    private Annotation? _interactionOriginal;
    private CaptureRegion? _regionAtPress;
    private readonly List<PointD> _freeform = [];
    private ToolKind _tool;
    private readonly ToolKind _initialTool;

    public CaptureEditor(IntRect imageBounds, CaptureMode mode, ToolKind initialTool, ArgbColor color, StrokeThickness thickness, double imageScale = 1)
    {
        ImageBounds = imageBounds;
        Mode = mode;
        _initialTool = initialTool == ToolKind.Crop ? ToolKind.Select : initialTool;
        _tool = ToolKind.Select;
        Color = color;
        Thickness = thickness;
        ImageScale = imageScale <= 0 ? 1 : imageScale;
    }

    private enum Interaction
    {
        None,
        CreatingSelection,
        CreatingFreeform,
        MovingSelection,
        ResizingSelection,
        DrawingAnnotation,
        MovingAnnotation,
        ResizingAnnotation,
        Cropping,
    }

    public event EventHandler? Changed;

    /// <summary>Raised when tool, color or thickness change so the UI can remember them (EDT-05).</summary>
    public event EventHandler? PreferencesChanged;

    public IntRect ImageBounds { get; }

    public EditorPhase Phase { get; private set; }

    public CaptureMode Mode { get; set; }

    public ToolKind Tool => _tool;

    public ArgbColor Color { get; private set; }

    public StrokeThickness Thickness { get; private set; }

    /// <summary>Display scale of the monitor being captured; converts logical thickness to image pixels.</summary>
    public double ImageScale { get; set; }

    public double StrokeWidth => ThicknessPresets.ToImagePixels(Thickness, ImageScale);

    public EditorState? State => _live ?? _history?.Current;

    public CaptureRegion? Region => State?.Region;

    public ImmutableList<Annotation> Annotations => State?.Annotations ?? [];

    public Guid? SelectedAnnotationId { get; private set; }

    public Annotation? SelectedAnnotation => SelectedAnnotationId is { } id ? Annotations.FirstOrDefault(a => a.Id == id) : null;

    /// <summary>Annotation currently being drawn (not yet committed).</summary>
    public Annotation? DraftAnnotation { get; private set; }

    /// <summary>Selection rectangle being dragged out (Selecting phase or reselecting).</summary>
    public IntRect? DraftSelection { get; private set; }

    public IReadOnlyList<PointD> DraftFreeform => _freeform;

    public IntRect? CropDraft { get; private set; }

    /// <summary>Window, element or monitor highlighted under the pointer in the corresponding modes.</summary>
    public IntRect? HoverCandidate { get; private set; }

    public bool IsInteracting => _interaction != Interaction.None;

    public bool CanUndo => Phase == EditorPhase.Editing && (_history?.CanUndo ?? false);

    public bool CanRedo => Phase == EditorPhase.Editing && (_history?.CanRedo ?? false);

    public bool HasAnnotations => !Annotations.IsEmpty;

    private double DragThreshold => 3 * ImageScale;

    public void SetHoverCandidate(IntRect? rect)
    {
        var clipped = rect?.Intersect(ImageBounds);
        if (clipped is { IsEmpty: true })
        {
            clipped = null;
        }

        if (HoverCandidate != clipped)
        {
            HoverCandidate = clipped;
            OnChanged();
        }
    }

    /// <summary>Select a region programmatically (window/monitor/element click, monitor hotkey, re-edit).</summary>
    public void SelectRegion(CaptureRegion region)
    {
        var bounds = region.Bounds.Intersect(ImageBounds);
        if (bounds.IsEmpty)
        {
            return;
        }

        CommitRegion(region.IsFreeform ? region : CaptureRegion.Rectangle(bounds));
    }

    public void SetTool(ToolKind tool)
    {
        if (_tool == tool)
        {
            return;
        }

        _tool = tool;
        CropDraft = null;
        if (tool != ToolKind.Select && tool != ToolKind.Crop)
        {
            SelectedAnnotationId = null;
        }

        OnPreferencesChanged();
        OnChanged();
    }

    public void SetColor(ArgbColor color)
    {
        Color = color;
        if (SelectedAnnotation is { } a && Phase == EditorPhase.Editing)
        {
            Annotation? updated = a switch
            {
                SegmentAnnotation s => s with { Color = color },
                BoxAnnotation { BoxKind: AnnotationKind.Rectangle or AnnotationKind.Redact } b => b with { Color = color },
                _ => null,
            };
            if (updated is not null && updated != a)
            {
                PushAnnotations(Annotations.Replace(a, updated));
            }
        }

        OnPreferencesChanged();
        OnChanged();
    }

    public void SetThickness(StrokeThickness thickness)
    {
        Thickness = thickness;
        if (SelectedAnnotation is { } a && Phase == EditorPhase.Editing)
        {
            Annotation? updated = a switch
            {
                SegmentAnnotation s => s with { Thickness = StrokeWidth },
                BoxAnnotation { BoxKind: AnnotationKind.Rectangle } b => b with { Thickness = StrokeWidth },
                _ => null,
            };
            if (updated is not null && updated != a)
            {
                PushAnnotations(Annotations.Replace(a, updated));
            }
        }

        OnPreferencesChanged();
        OnChanged();
    }

    public bool DeleteSelected()
    {
        if (SelectedAnnotation is not { } a || IsInteracting)
        {
            return false;
        }

        PushAnnotations(Annotations.Remove(a));
        SelectedAnnotationId = null;
        OnChanged();
        return true;
    }

    public bool Undo()
    {
        if (!CanUndo || IsInteracting)
        {
            return false;
        }

        _history!.Undo();
        ValidateSelection();
        OnChanged();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo || IsInteracting)
        {
            return false;
        }

        _history!.Redo();
        ValidateSelection();
        OnChanged();
        return true;
    }

    /// <summary>CAP-06: Escape cancels an in-progress drag, then deselects the active tool, then cancels the capture.</summary>
    public EscapeResult Escape()
    {
        if (IsInteracting)
        {
            CancelInteraction();
            return EscapeResult.InteractionCancelled;
        }

        if (Phase == EditorPhase.Editing && _tool != ToolKind.Select)
        {
            _tool = ToolKind.Select;
            CropDraft = null;
            OnPreferencesChanged();
            OnChanged();
            return EscapeResult.ToolDeselected;
        }

        return EscapeResult.CancelCapture;
    }

    public void PointerPressed(PointD p, InputModifiers modifiers, double tolerance)
    {
        _ = modifiers;
        if (IsInteracting)
        {
            return;
        }

        _press = p;
        if (Phase == EditorPhase.Selecting)
        {
            if (Mode == CaptureMode.Freeform)
            {
                _freeform.Clear();
                _freeform.Add(Clamp(p));
                _interaction = Interaction.CreatingFreeform;
            }
            else
            {
                DraftSelection = null;
                _interaction = Interaction.CreatingSelection;
            }

            OnChanged();
            return;
        }

        var region = Region!;
        if (_tool == ToolKind.Crop)
        {
            _interaction = Interaction.Cropping;
            CropDraft = null;
            OnChanged();
            return;
        }

        if (SelectedAnnotation is { } selected)
        {
            var h = selected.HitHandle(p, tolerance);
            if (h >= 0)
            {
                _interaction = Interaction.ResizingAnnotation;
                _annotationHandle = h;
                _interactionOriginal = selected;
                return;
            }
        }

        var handle = SelectionGeometry.HitTest(region.Bounds.ToRectD(), p, tolerance);
        var isDrawingTool = AnnotationFactory.KindForTool(_tool) is not null;
        if (handle is not HandleKind.None and not HandleKind.Move && (!isDrawingTool || IsCornerOrMidHandle(region.Bounds, handle, p, tolerance)))
        {
            _interaction = Interaction.ResizingSelection;
            _selectionHandle = handle;
            _regionAtPress = region;
            return;
        }

        if (AnnotationFactory.KindForTool(_tool) is { } kind)
        {
            SelectedAnnotationId = null;
            DraftAnnotation = AnnotationFactory.Create(kind, p, p, Color, StrokeWidth, false);
            _interaction = Interaction.DrawingAnnotation;
            OnChanged();
            return;
        }

        var hit = Annotations.Reverse().FirstOrDefault(a => a.HitTest(p, tolerance));
        if (hit is not null)
        {
            SelectedAnnotationId = hit.Id;
            _interactionOriginal = hit;
            _interaction = Interaction.MovingAnnotation;
            OnChanged();
            return;
        }

        SelectedAnnotationId = null;
        if (handle == HandleKind.Move)
        {
            _interaction = Interaction.MovingSelection;
            _regionAtPress = region;
        }
        else
        {
            DraftSelection = null;
            _interaction = Interaction.CreatingSelection;
        }

        OnChanged();
    }

    public void PointerMoved(PointD p, InputModifiers modifiers)
    {
        var shift = modifiers.HasFlag(InputModifiers.Shift);
        switch (_interaction)
        {
            case Interaction.CreatingSelection:
                if (DraftSelection is not null || PointD.Distance(p, _press) >= DragThreshold)
                {
                    DraftSelection = SelectionGeometry.FromDrag(_press, p, ImageBounds, shift);
                }

                break;
            case Interaction.CreatingFreeform:
                var c = Clamp(p);
                if (PointD.Distance(_freeform[^1], c) >= 1.5)
                {
                    _freeform.Add(c);
                }

                break;
            case Interaction.MovingSelection:
                var delta = (p - _press).Round();
                SetLiveRegion(_regionAtPress!.WithBounds(SelectionGeometry.Move(_regionAtPress.Bounds, delta, ImageBounds)));
                break;
            case Interaction.ResizingSelection:
                SetLiveRegion(_regionAtPress!.WithBounds(SelectionGeometry.Resize(_regionAtPress.Bounds, _selectionHandle, p.Round(), ImageBounds)));
                break;
            case Interaction.DrawingAnnotation:
                DraftAnnotation = AnnotationFactory.Create(DraftAnnotation!.Kind, _press, p, Color, StrokeWidth, shift);
                break;
            case Interaction.MovingAnnotation:
                SetLiveAnnotation(_interactionOriginal!.MoveBy(p - _press));
                break;
            case Interaction.ResizingAnnotation:
                SetLiveAnnotation(_interactionOriginal!.DragHandle(_annotationHandle, p, shift));
                break;
            case Interaction.Cropping:
                if (CropDraft is not null || PointD.Distance(p, _press) >= DragThreshold)
                {
                    CropDraft = SelectionGeometry.FromDrag(_press, p, Region!.Bounds, shift);
                }

                break;
            default:
                return;
        }

        OnChanged();
    }

    public void PointerReleased(PointD p, InputModifiers modifiers)
    {
        if (_interaction == Interaction.None)
        {
            return;
        }

        PointerMoved(p, modifiers);
        var interaction = _interaction;
        _interaction = Interaction.None;
        switch (interaction)
        {
            case Interaction.CreatingSelection:
                var draft = DraftSelection;
                DraftSelection = null;
                if (draft is { Width: >= 2, Height: >= 2 })
                {
                    CommitRegion(CaptureRegion.Rectangle(draft.Value));
                }
                else if (Phase == EditorPhase.Selecting && HoverCandidate is { } candidate)
                {
                    CommitRegion(CaptureRegion.Rectangle(candidate));
                }

                break;
            case Interaction.CreatingFreeform:
                var region = CaptureRegion.FromPolygon(_freeform, ImageBounds);
                _freeform.Clear();
                if (region is not null)
                {
                    CommitRegion(region);
                }

                break;
            case Interaction.DrawingAnnotation:
                var annotation = DraftAnnotation!;
                DraftAnnotation = null;
                if (!annotation.IsDegenerate(MinAnnotationSize))
                {
                    PushAnnotations(Annotations.Add(annotation));
                    SelectedAnnotationId = annotation.Id;
                }

                break;
            case Interaction.Cropping:
                var crop = CropDraft;
                CropDraft = null;
                if (crop is { Width: >= 2, Height: >= 2 })
                {
                    _history!.Push(new EditorState(CaptureRegion.Rectangle(crop.Value), Annotations));
                    _tool = ToolKind.Select;
                    OnPreferencesChanged();
                }

                break;
            default:
                CommitLive();
                break;
        }

        _interactionOriginal = null;
        _regionAtPress = null;
        _annotationHandle = -1;
        OnChanged();
    }

    public CursorHint GetCursor(PointD p, double tolerance)
    {
        if (Phase == EditorPhase.Selecting || Region is null)
        {
            return CursorHint.Cross;
        }

        if (_tool == ToolKind.Crop)
        {
            return CursorHint.Cross;
        }

        if (SelectedAnnotation is { } s && s.HitHandle(p, tolerance) >= 0)
        {
            return CursorHint.SizeNwse;
        }

        var handle = SelectionGeometry.HitTest(Region.Bounds.ToRectD(), p, tolerance);
        var isDrawingTool = AnnotationFactory.KindForTool(_tool) is not null;
        if (handle is not HandleKind.None and not HandleKind.Move && (!isDrawingTool || IsCornerOrMidHandle(Region.Bounds, handle, p, tolerance)))
        {
            return handle switch
            {
                HandleKind.TopLeft or HandleKind.BottomRight => CursorHint.SizeNwse,
                HandleKind.TopRight or HandleKind.BottomLeft => CursorHint.SizeNesw,
                HandleKind.Top or HandleKind.Bottom => CursorHint.SizeNs,
                _ => CursorHint.SizeWe,
            };
        }

        if (isDrawingTool)
        {
            return CursorHint.Cross;
        }

        if (Annotations.Any(a => a.HitTest(p, tolerance)))
        {
            return CursorHint.Hand;
        }

        return handle == HandleKind.Move ? CursorHint.Move : CursorHint.Cross;
    }

    private static bool IsCornerOrMidHandle(IntRect rect, HandleKind handle, PointD p, double tolerance) =>
        PointD.Distance(SelectionGeometry.HandlePosition(rect.ToRectD(), handle), p) <= tolerance;

    private PointD Clamp(PointD p) =>
        new(Math.Clamp(p.X, ImageBounds.Left, ImageBounds.Right), Math.Clamp(p.Y, ImageBounds.Top, ImageBounds.Bottom));

    private void CommitRegion(CaptureRegion region)
    {
        if (Phase == EditorPhase.Selecting || _history is null)
        {
            _history = new UndoRedoStack<EditorState>(new EditorState(region, Annotations));
            Phase = EditorPhase.Editing;
            _tool = _initialTool;
        }
        else
        {
            _history.Push(new EditorState(region, Annotations));
        }

        HoverCandidate = null;
        OnChanged();
    }

    private void PushAnnotations(ImmutableList<Annotation> annotations)
    {
        if (_history is null)
        {
            return;
        }

        _history.Push(_history.Current with { Annotations = annotations });
    }

    private void SetLiveRegion(CaptureRegion region) => _live = (_history?.Current ?? throw new InvalidOperationException()) with { Region = region };

    private void SetLiveAnnotation(Annotation updated)
    {
        var current = _history!.Current;
        var index = current.Annotations.FindIndex(a => a.Id == updated.Id);
        if (index >= 0)
        {
            _live = current with { Annotations = current.Annotations.SetItem(index, updated) };
        }
    }

    private void CommitLive()
    {
        if (_live is { } live && _history is not null && live != _history.Current)
        {
            _history.Push(live);
        }

        _live = null;
    }

    private void CancelInteraction()
    {
        _interaction = Interaction.None;
        _live = null;
        DraftAnnotation = null;
        DraftSelection = null;
        CropDraft = null;
        _freeform.Clear();
        _interactionOriginal = null;
        _regionAtPress = null;
        OnChanged();
    }

    private void ValidateSelection()
    {
        if (SelectedAnnotationId is { } id && Annotations.All(a => a.Id != id))
        {
            SelectedAnnotationId = null;
        }
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private void OnPreferencesChanged() => PreferencesChanged?.Invoke(this, EventArgs.Empty);
}
