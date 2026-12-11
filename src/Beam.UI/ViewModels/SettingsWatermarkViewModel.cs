using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Beam.Core.Annotations;
using Beam.Core.Settings;
using Beam.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Beam.UI.ViewModels;

/// <summary>A palette color offered as a one-click watermark color.</summary>
internal sealed class SettingsColorSwatch(ArgbColor color, string name)
{
    public ArgbColor Color { get; } = color;

    public string Name { get; } = name;

    public IBrush Brush { get; } = new ImmutableSolidColorBrush(new Color(color.A, color.R, color.G, color.B));
}

/// <summary>
/// Watermark configuration (EDT-06). The watermark is applied manually per capture from the toolbar; this page
/// only configures text, color, size, opacity and position, with a live preview.
/// </summary>
internal sealed partial class SettingsWatermarkViewModel : SettingsSectionViewModel
{
    public const int MaxTextLength = 200;

    public SettingsWatermarkViewModel(SettingsContext context)
        : base(context, SettingsStrings.SectionWatermark)
    {
        Swatches =
        [
            new(Palette.Red, Strings.ColorRed),
            new(Palette.Blue, Strings.ColorBlue),
            new(Palette.Green, Strings.ColorGreen),
            new(Palette.Yellow, Strings.ColorYellow),
            new(Palette.Black, Strings.ColorBlack),
            new(Palette.White, Strings.ColorWhite),
        ];
        Positions =
        [
            new(WatermarkPosition.TopLeft, SettingsStrings.PositionTopLeft),
            new(WatermarkPosition.TopRight, SettingsStrings.PositionTopRight),
            new(WatermarkPosition.BottomLeft, SettingsStrings.PositionBottomLeft),
            new(WatermarkPosition.BottomRight, SettingsStrings.PositionBottomRight),
            new(WatermarkPosition.Center, SettingsStrings.PositionCenter),
        ];
        Load(context.Settings.Current);
    }

    public IReadOnlyList<SettingsColorSwatch> Swatches { get; }

    public IReadOnlyList<SettingsChoice<WatermarkPosition>> Positions { get; }

    public int TextMaxLength => MaxTextLength;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewText))]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ColorText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasColorError))]
    public partial string? ColorError { get; set; }

    public bool HasColorError => !string.IsNullOrEmpty(ColorError);

    [ObservableProperty]
    public partial decimal? FontSize { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpacityText))]
    public partial double OpacityPercent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewHorizontalAlignment), nameof(PreviewVerticalAlignment))]
    public partial SettingsChoice<WatermarkPosition>? SelectedPosition { get; set; }

    public string OpacityText => string.Format(System.Globalization.CultureInfo.CurrentCulture, SettingsStrings.PercentFormat, Math.Round(OpacityPercent));

    public string PreviewText => string.IsNullOrWhiteSpace(Text) ? SettingsStrings.WatermarkPreviewPlaceholder : Text;

    public IBrush PreviewBrush => ToBrush(Current.Watermark.Color);

    public double PreviewOpacity => Current.Watermark.Opacity;

    public double PreviewFontSize => Current.Watermark.FontSize;

    /// <summary>Same margin rule as the exporter (AnnotationRenderer.DrawWatermark).</summary>
    public Avalonia.Thickness PreviewMargin => new(Math.Max(8, Current.Watermark.FontSize * 0.6));

    public HorizontalAlignment PreviewHorizontalAlignment => SelectedPosition?.Value switch
    {
        WatermarkPosition.TopLeft or WatermarkPosition.BottomLeft => HorizontalAlignment.Left,
        WatermarkPosition.Center => HorizontalAlignment.Center,
        _ => HorizontalAlignment.Right,
    };

    public VerticalAlignment PreviewVerticalAlignment => SelectedPosition?.Value switch
    {
        WatermarkPosition.TopLeft or WatermarkPosition.TopRight => VerticalAlignment.Top,
        WatermarkPosition.Center => VerticalAlignment.Center,
        _ => VerticalAlignment.Bottom,
    };

    public override void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
        ColorError = errors.FirstOrDefault(e => e.Code == SettingsValidator.WatermarkColorInvalid) is { } error ? SettingsErrorText.Describe(error) : null;
    }

    protected override void OnLoad(BeamSettings settings)
    {
        var watermark = settings.Watermark;
        Text = watermark.Text;
        ColorText = ArgbColor.TryParse(watermark.Color, out var color) ? color.ToHex() : watermark.Color;
        ColorError = null;
        FontSize = (decimal)Math.Round(watermark.FontSize);
        OpacityPercent = Math.Round(watermark.Opacity * 100);
        SelectedPosition = Positions.FirstOrDefault(p => p.Value == watermark.Position) ?? Positions[^1];
        RaisePreviewChanged();
    }

    partial void OnTextChanged(string value)
    {
        var text = value ?? string.Empty;
        if (text.Length > MaxTextLength)
        {
            text = text[..MaxTextLength];
        }

        ApplyWatermark(w => w with { Text = text });
    }

    partial void OnColorTextChanged(string value)
    {
        if (IsLoading)
        {
            return;
        }

        if (!ArgbColor.TryParse(value, out var color))
        {
            ColorError = SettingsErrorText.Describe(new SettingsError(SettingsValidator.WatermarkColorInvalid));
            return;
        }

        ColorError = Apply(s => s with { Watermark = s.Watermark with { Color = color.ToHex() } }, e => e.Code == SettingsValidator.WatermarkColorInvalid);
        RaisePreviewChanged();
    }

    partial void OnFontSizeChanged(decimal? value)
    {
        if (value is { } size)
        {
            ApplyWatermark(w => w with { FontSize = (double)Math.Clamp(size, 8, 200) });
        }
    }

    partial void OnOpacityPercentChanged(double value)
    {
        if (double.IsFinite(value))
        {
            ApplyWatermark(w => w with { Opacity = Math.Clamp(Math.Round(value) / 100, 0.05, 1) });
        }
    }

    partial void OnSelectedPositionChanged(SettingsChoice<WatermarkPosition>? value)
    {
        if (value is not null)
        {
            ApplyWatermark(w => w with { Position = value.Value });
        }
    }

    [RelayCommand]
    private void SelectSwatch(SettingsColorSwatch? swatch)
    {
        if (swatch is not null)
        {
            ColorText = swatch.Color.ToHex();
        }
    }

    private void ApplyWatermark(Func<WatermarkSettings, WatermarkSettings> change)
    {
        if (IsLoading)
        {
            return;
        }

        Apply(s => s with { Watermark = change(s.Watermark) });
        RaisePreviewChanged();
    }

    private void RaisePreviewChanged()
    {
        OnPropertyChanged(nameof(PreviewBrush));
        OnPropertyChanged(nameof(PreviewOpacity));
        OnPropertyChanged(nameof(PreviewFontSize));
        OnPropertyChanged(nameof(PreviewMargin));
    }

    // The exporter replaces the color's alpha with the opacity setting, so the preview does the same.
    private static IBrush ToBrush(string hex) => ArgbColor.TryParse(hex, out var c)
        ? new ImmutableSolidColorBrush(new Color(255, c.R, c.G, c.B))
        : new ImmutableSolidColorBrush(Colors.White);
}
