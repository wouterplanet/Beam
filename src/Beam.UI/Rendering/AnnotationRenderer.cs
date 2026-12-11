using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Beam.Core.Annotations;
using Beam.Core.Geometry;
using Beam.Core.Settings;

namespace Beam.UI.Rendering;

/// <summary>Watermark to draw for a capture (EDT-06). Font size is in image pixels.</summary>
internal sealed record WatermarkSpec(string Text, ArgbColor Color, double FontSize, double Opacity, WatermarkPosition Position)
{
    public static WatermarkSpec? FromSettings(WatermarkSettings settings, double imageScale)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(settings.Text))
        {
            return null;
        }

        var color = ArgbColor.TryParse(settings.Color, out var c) ? c : Palette.White;
        return new WatermarkSpec(settings.Text.Trim(), color, settings.FontSize * Math.Max(1, imageScale), Math.Clamp(settings.Opacity, 0.05, 1), settings.Position);
    }
}

/// <summary>
/// Draws annotation and watermark layers in image coordinates. Used by both the live overlay and the exporter
/// so that the exported pixels match the preview (EDT-07).
/// </summary>
internal static class AnnotationRenderer
{
    public static Color ToColor(ArgbColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>
    /// Draws blur/pixelate effects first, then redactions and shapes in creation order. Effects are computed from the
    /// original pixels, so drawing one above an opaque redaction would reintroduce hidden content (EDT-07).
    /// </summary>
    public static void DrawAnnotations(DrawingContext context, IEnumerable<Annotation> annotations, EffectCache effects, Annotation? draft = null)
    {
        ArgumentNullException.ThrowIfNull(annotations);
        var all = draft is null ? annotations.ToList() : [.. annotations, draft];
        foreach (var annotation in all.Where(IsSourceEffect))
        {
            Draw(context, annotation, effects);
        }

        foreach (var annotation in all.Where(a => !IsSourceEffect(a)))
        {
            Draw(context, annotation, effects);
        }
    }

    private static bool IsSourceEffect(Annotation annotation) =>
        annotation is BoxAnnotation { BoxKind: AnnotationKind.Blur or AnnotationKind.Pixelate };

    public static void Draw(DrawingContext context, Annotation annotation, EffectCache effects)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(effects);
        switch (annotation)
        {
            case BoxAnnotation { BoxKind: AnnotationKind.Rectangle } box:
                var pen = new Pen(new SolidColorBrush(ToColor(box.Color)), box.Thickness, lineJoin: PenLineJoin.Miter);
                context.DrawRectangle(null, pen, ToRect(box.Rect));
                break;
            case BoxAnnotation { BoxKind: AnnotationKind.Redact } redact:
                // Opaque replacement over whole pixels; the original pixels are not recoverable from the export.
                var target = effects.TargetRect(redact);
                if (!target.IsEmpty)
                {
                    context.FillRectangle(new SolidColorBrush(ToColor(redact.Color.WithAlpha(255))), ToRect(target));
                }

                break;
            case BoxAnnotation effect:
                if (effects.Get(effect) is { } patch)
                {
                    var dest = ToRect(patch.Rect);
                    context.DrawImage(patch.Bitmap, new Rect(0, 0, patch.Rect.Width, patch.Rect.Height), dest);
                }

                break;
            case SegmentAnnotation { SegmentKind: AnnotationKind.Arrow } arrow:
                DrawArrow(context, arrow);
                break;
            case SegmentAnnotation line:
                var linePen = new Pen(new SolidColorBrush(ToColor(line.Color)), line.Thickness, lineCap: PenLineCap.Round);
                context.DrawLine(linePen, ToPoint(line.Start), ToPoint(line.End));
                break;
        }
    }

    public static void DrawWatermark(DrawingContext context, WatermarkSpec spec, IntRect region)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(spec);
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var alpha = (byte)Math.Round(255 * spec.Opacity);
        var text = new FormattedText(spec.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, spec.FontSize,
            new SolidColorBrush(ToColor(spec.Color.WithAlpha(alpha))));
        var shadow = new FormattedText(spec.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, spec.FontSize,
            new SolidColorBrush(Color.FromArgb((byte)(alpha / 2), 0, 0, 0)));
        var margin = Math.Max(8, spec.FontSize * 0.6);
        var offset = WatermarkLayout.Place(new SizeD(text.Width, text.Height), new SizeD(region.Width, region.Height), spec.Position, margin);
        var origin = new Point(region.X + offset.X, region.Y + offset.Y);
        var shadowOffset = Math.Max(1, spec.FontSize / 24);
        using (context.PushClip(ToRect(region)))
        {
            context.DrawText(shadow, origin + new Point(shadowOffset, shadowOffset));
            context.DrawText(text, origin);
        }
    }

    public static Rect ToRect(RectD r) => new(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

    public static Rect ToRect(IntRect r) => new(r.X, r.Y, r.Width, r.Height);

    public static Point ToPoint(PointD p) => new(p.X, p.Y);

    private static void DrawArrow(DrawingContext context, SegmentAnnotation arrow)
    {
        var d = arrow.End - arrow.Start;
        var length = d.Length;
        if (length < 0.5)
        {
            return;
        }

        var u = d * (1 / length);
        var perp = new PointD(-u.Y, u.X);
        var head = Math.Min(arrow.ArrowHeadLength, length);
        var halfWidth = head * 0.5;
        var basePoint = arrow.End - (u * head);
        var brush = new SolidColorBrush(ToColor(arrow.Color));

        // Stop the shaft inside the head so the round cap never pokes through the tip.
        var shaftEnd = arrow.End - (u * (head * 0.6));
        if (length > head * 0.6)
        {
            context.DrawLine(new Pen(brush, arrow.Thickness, lineCap: PenLineCap.Round), ToPoint(arrow.Start), ToPoint(shaftEnd));
        }

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(ToPoint(arrow.End), true);
            g.LineTo(ToPoint(basePoint + (perp * halfWidth)));
            g.LineTo(ToPoint(basePoint - (perp * halfWidth)));
            g.EndFigure(true);
        }

        context.DrawGeometry(brush, new Pen(brush, Math.Max(1, arrow.Thickness / 3), lineJoin: PenLineJoin.Round), geometry);
    }
}
