using System.Globalization;
using Avalonia.Media;
using Beam.Core.Annotations;
using Beam.Core.Capture;
using Beam.UI.Rendering;
using Beam.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Beam.UI.ViewModels;

public sealed partial class ToolItemViewModel(ToolKind kind, string iconKey, string toolTip, IRelayCommand command) : ObservableObject
{
    public ToolKind Kind { get; } = kind;

    public string IconKey { get; } = iconKey;

    public string ToolTip { get; } = toolTip;

    public IRelayCommand Command { get; } = command;

    [ObservableProperty]
    public partial bool IsActive { get; set; }
}

public sealed partial class ColorItemViewModel(ArgbColor color, string name, IRelayCommand command) : ObservableObject
{
    public ArgbColor Color { get; } = color;

    public IBrush Brush { get; } = new SolidColorBrush(AnnotationRenderer.ToColor(color));

    public string ToolTip { get; } = name;

    public IRelayCommand Command { get; } = command;

    [ObservableProperty]
    public partial bool IsActive { get; set; }
}

public sealed partial class ThicknessItemViewModel(StrokeThickness thickness, string name, IRelayCommand command) : ObservableObject
{
    public StrokeThickness Thickness { get; } = thickness;

    /// <summary>Height of the sample bar shown in the toolbar.</summary>
    public double SampleHeight { get; } = ThicknessPresets.ToLogical(thickness);

    public string ToolTip { get; } = name;

    public IRelayCommand Command { get; } = command;

    [ObservableProperty]
    public partial bool IsActive { get; set; }
}

public sealed partial class ModeItemViewModel(CaptureMode mode, string iconKey, string toolTip, IRelayCommand command) : ObservableObject
{
    public CaptureMode Mode { get; } = mode;

    public string IconKey { get; } = iconKey;

    public string ToolTip { get; } = toolTip;

    public IRelayCommand Command { get; } = command;

    [ObservableProperty]
    public partial bool IsActive { get; set; }
}

public sealed record DelayItemViewModel(int Seconds, string Label, string ToolTip, IRelayCommand Command);

/// <summary>
/// State and commands for the overlay toolbars (EDT-01, EDT-03, UX-02). Fixed tool order follows the approved
/// capture reference; tooltips include keyboard shortcuts.
/// </summary>
public sealed partial class ToolbarViewModel : ObservableObject
{
    private readonly CaptureEditor _editor;
    private readonly ICaptureCommands _commands;

    public ToolbarViewModel(CaptureEditor editor, ICaptureCommands commands, bool shareSupported)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(commands);
        _editor = editor;
        _commands = commands;
        IsShareSupported = shareSupported;

        Tools =
        [
            Tool(ToolKind.Select, "Icon.Select", Strings.ToolSelect, "V"),
            Tool(ToolKind.Arrow, "Icon.Arrow", Strings.ToolArrow, "A"),
            Tool(ToolKind.Rectangle, "Icon.Rectangle", Strings.ToolRectangle, "R"),
            Tool(ToolKind.Line, "Icon.Line", Strings.ToolLine, "L"),
            Tool(ToolKind.Blur, "Icon.Blur", Strings.ToolBlur, "B"),
            Tool(ToolKind.Pixelate, "Icon.Pixelate", Strings.ToolPixelate, "P"),
            Tool(ToolKind.Redact, "Icon.Redact", Strings.ToolRedact, "X"),
            Tool(ToolKind.Crop, "Icon.Crop", Strings.ToolCrop, "C"),
        ];

        var colorNames = new[] { Strings.ColorRed, Strings.ColorBlue, Strings.ColorGreen, Strings.ColorYellow, Strings.ColorBlack, Strings.ColorWhite };
        Colors = [.. Palette.All.Select((c, i) => new ColorItemViewModel(c, WithShortcut(colorNames[i], (i + 1).ToString(CultureInfo.InvariantCulture)), new RelayCommand(() => _commands.SelectColor(c))))];

        Thicknesses =
        [
            Thickness(StrokeThickness.Thin, Strings.ThicknessThin),
            Thickness(StrokeThickness.Medium, Strings.ThicknessMedium),
            Thickness(StrokeThickness.Thick, Strings.ThicknessThick),
        ];

        Modes =
        [
            Mode(CaptureMode.Region, "Icon.Region", Strings.ModeRegion),
            Mode(CaptureMode.Window, "Icon.Window", Strings.ModeWindow),
            Mode(CaptureMode.Monitor, "Icon.Monitor", Strings.ModeMonitor),
            Mode(CaptureMode.Element, "Icon.Element", Strings.ModeElement),
            Mode(CaptureMode.Freeform, "Icon.Freeform", Strings.ModeFreeform),
        ];

        Delays = [.. CaptureDelays.AllowedSeconds.Where(s => s > 0).Select(s => new DelayItemViewModel(
            s,
            string.Format(CultureInfo.CurrentCulture, Strings.DelaySecondsShort, s),
            string.Format(CultureInfo.CurrentCulture, Strings.DelayToolTip, s),
            new RelayCommand(() => _commands.StartDelayed(s))))];

        Refresh();
    }

    public IReadOnlyList<ToolItemViewModel> Tools { get; }

    public IReadOnlyList<ColorItemViewModel> Colors { get; }

    public IReadOnlyList<ThicknessItemViewModel> Thicknesses { get; }

    public IReadOnlyList<ModeItemViewModel> Modes { get; }

    public IReadOnlyList<DelayItemViewModel> Delays { get; }

    public bool IsShareSupported { get; }

    public string UndoToolTip { get; } = WithShortcut(Strings.Undo, "Ctrl+Z");

    public string RedoToolTip { get; } = WithShortcut(Strings.Redo, "Ctrl+Y");

    public string WatermarkToolTip { get; } = WithShortcut(Strings.Watermark, "W");

    public string HistoryToolTip { get; } = WithShortcut(Strings.History, "Ctrl+H");

    public string CopyToolTip { get; } = WithShortcut(Strings.CopyToolTip, "Ctrl+C");

    public string SaveToolTip { get; } = WithShortcut(Strings.SaveToolTip, "Ctrl+S");

    public string ShareToolTip { get; } = WithShortcut(Strings.ShareToolTip, "Ctrl+E");

    public string UploadToolTip { get; } = WithShortcut(Strings.UploadToolTip, "Ctrl+U");

    public string CloseToolTip { get; } = WithShortcut(Strings.CloseCapture, "Esc");

    [ObservableProperty]
    public partial bool CanUndo { get; set; }

    [ObservableProperty]
    public partial bool CanRedo { get; set; }

    [ObservableProperty]
    public partial bool IsWatermarkOn { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand), nameof(SaveCommand), nameof(ShareCommand), nameof(UploadCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Sync toolbar state with the editor (called after every editor change).</summary>
    public void Refresh()
    {
        foreach (var t in Tools)
        {
            t.IsActive = t.Kind == _editor.Tool;
        }

        foreach (var c in Colors)
        {
            c.IsActive = c.Color == _editor.Color;
        }

        foreach (var t in Thicknesses)
        {
            t.IsActive = t.Thickness == _editor.Thickness;
        }

        foreach (var m in Modes)
        {
            m.IsActive = m.Mode == _editor.Mode;
        }

        CanUndo = _editor.CanUndo;
        CanRedo = _editor.CanRedo;
    }

    [RelayCommand]
    private void Undo() => _commands.Undo();

    [RelayCommand]
    private void Redo() => _commands.Redo();

    [RelayCommand]
    private void ToggleWatermark() => _commands.ToggleWatermark();

    [RelayCommand]
    private void OpenHistory() => _commands.OpenHistory();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task CopyAsync() => _commands.CopyAsync();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SaveAsync() => _commands.SaveAsync();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ShareAsync() => _commands.ShareAsync();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task UploadAsync() => _commands.UploadAsync();

    [RelayCommand]
    private void Close() => _commands.Cancel();

    private bool IsIdle() => !IsBusy;

    private static string WithShortcut(string name, string shortcut) =>
        string.Format(CultureInfo.CurrentCulture, Strings.ToolTipWithShortcut, name, shortcut);

    private ToolItemViewModel Tool(ToolKind kind, string icon, string name, string shortcut) =>
        new(kind, icon, WithShortcut(name, shortcut), new RelayCommand(() => _commands.SelectTool(kind)));

    private ThicknessItemViewModel Thickness(StrokeThickness thickness, string name) =>
        new(thickness, WithShortcut(name, "[ ]"), new RelayCommand(() => _commands.SelectThickness(thickness)));

    private ModeItemViewModel Mode(CaptureMode mode, string icon, string name) =>
        new(mode, icon, name, new RelayCommand(() => _commands.SelectMode(mode)));
}
