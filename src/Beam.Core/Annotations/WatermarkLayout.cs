using Beam.Core.Geometry;
using Beam.Core.Settings;

namespace Beam.Core.Annotations;

/// <summary>Placement of the manual watermark (EDT-06) within an exported image.</summary>
public static class WatermarkLayout
{
    /// <summary>Top-left of the watermark text box in image pixels; margin scales with the font size.</summary>
    public static PointD Place(SizeD textSize, SizeD imageSize, WatermarkPosition position, double margin)
    {
        var maxX = Math.Max(0, imageSize.Width - textSize.Width);
        var maxY = Math.Max(0, imageSize.Height - textSize.Height);
        var left = Math.Min(margin, maxX);
        var top = Math.Min(margin, maxY);
        var right = Math.Max(0, maxX - margin);
        var bottom = Math.Max(0, maxY - margin);
        return position switch
        {
            WatermarkPosition.TopLeft => new PointD(left, top),
            WatermarkPosition.TopRight => new PointD(right, top),
            WatermarkPosition.BottomLeft => new PointD(left, bottom),
            WatermarkPosition.Center => new PointD(maxX / 2, maxY / 2),
            _ => new PointD(right, bottom),
        };
    }
}
