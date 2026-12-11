using Avalonia.Headless.XUnit;
using Beam.Core.Annotations;
using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.UI.ViewModels;

namespace Beam.UI.Tests.ViewModels;

/// <summary>EDT-01/EDT-03/UX-02: toolbar order, shortcuts in tooltips, state sync and command routing.</summary>
public sealed class ToolbarViewModelTests
{
    [AvaloniaFact]
    public void Tools_follow_the_approved_order_with_shortcuts()
    {
        var (vm, _, _) = Create();

        Assert.Equal(
            [ToolKind.Select, ToolKind.Arrow, ToolKind.Rectangle, ToolKind.Line, ToolKind.Blur, ToolKind.Pixelate, ToolKind.Redact, ToolKind.Crop],
            vm.Tools.Select(t => t.Kind));
        Assert.All(vm.Tools, t => Assert.Matches(@"\(.+\)", t.ToolTip));
        Assert.Contains("Ctrl+C", vm.CopyToolTip, StringComparison.Ordinal);
        Assert.Contains("Esc", vm.CloseToolTip, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Palette_thickness_mode_and_delay_options_are_complete()
    {
        var (vm, _, _) = Create();

        Assert.Equal(Palette.All, vm.Colors.Select(c => c.Color));
        Assert.Equal([StrokeThickness.Thin, StrokeThickness.Medium, StrokeThickness.Thick], vm.Thicknesses.Select(t => t.Thickness));
        Assert.Equal(5, vm.Modes.Count);
        Assert.Equal([3, 5, 10], vm.Delays.Select(d => d.Seconds));
    }

    [AvaloniaFact]
    public void Refresh_marks_exactly_the_editor_state_as_active()
    {
        var (vm, editor, _) = Create();
        editor.SetTool(ToolKind.Redact);
        editor.SetColor(Palette.Green);
        editor.SetThickness(StrokeThickness.Thick);

        vm.Refresh();

        Assert.Equal(ToolKind.Redact, Assert.Single(vm.Tools, t => t.IsActive).Kind);
        Assert.Equal(Palette.Green, Assert.Single(vm.Colors, c => c.IsActive).Color);
        Assert.Equal(StrokeThickness.Thick, Assert.Single(vm.Thicknesses, t => t.IsActive).Thickness);
        Assert.Equal(CaptureMode.Region, Assert.Single(vm.Modes, m => m.IsActive).Mode);
        Assert.False(vm.CanUndo);
    }

    [AvaloniaFact]
    public void Item_commands_route_to_the_capture_session()
    {
        var (vm, _, commands) = Create();

        vm.Tools.Single(t => t.Kind == ToolKind.Arrow).Command.Execute(null);
        vm.Colors[3].Command.Execute(null);
        vm.Thicknesses[0].Command.Execute(null);
        vm.Modes.Single(m => m.Mode == CaptureMode.Window).Command.Execute(null);
        vm.Delays[1].Command.Execute(null);
        vm.UndoCommand.Execute(null);
        vm.CloseCommand.Execute(null);

        Assert.Equal(
            ["tool:Arrow", $"color:{Palette.Yellow}", "thickness:Thin", "mode:Window", "delay:5", "undo", "cancel"],
            commands.Calls);
    }

    [AvaloniaFact]
    public async Task Busy_state_disables_output_commands()
    {
        var (vm, _, commands) = Create();

        vm.IsBusy = true;

        Assert.False(vm.CopyCommand.CanExecute(null));
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.False(vm.ShareCommand.CanExecute(null));
        Assert.False(vm.UploadCommand.CanExecute(null));

        vm.IsBusy = false;
        await vm.CopyCommand.ExecuteAsync(null);
        Assert.Equal(["copy"], commands.Calls);
    }

    private static (ToolbarViewModel Vm, CaptureEditor Editor, RecordingCommands Commands) Create()
    {
        var editor = new CaptureEditor(new IntRect(0, 0, 800, 600), CaptureMode.Region, ToolKind.Arrow, Palette.Red, StrokeThickness.Medium);
        var commands = new RecordingCommands();
        return (new ToolbarViewModel(editor, commands, shareSupported: true), editor, commands);
    }

    private sealed class RecordingCommands : ICaptureCommands
    {
        public List<string> Calls { get; } = [];

        public void SelectTool(ToolKind tool) => Calls.Add($"tool:{tool}");

        public void SelectColor(ArgbColor color) => Calls.Add($"color:{color}");

        public void SelectThickness(StrokeThickness thickness) => Calls.Add($"thickness:{thickness}");

        public void SelectMode(CaptureMode mode) => Calls.Add($"mode:{mode}");

        public void Undo() => Calls.Add("undo");

        public void Redo() => Calls.Add("redo");

        public void ToggleWatermark() => Calls.Add("watermark");

        public Task CopyAsync()
        {
            Calls.Add("copy");
            return Task.CompletedTask;
        }

        public Task SaveAsync()
        {
            Calls.Add("save");
            return Task.CompletedTask;
        }

        public Task ShareAsync()
        {
            Calls.Add("share");
            return Task.CompletedTask;
        }

        public Task UploadAsync()
        {
            Calls.Add("upload");
            return Task.CompletedTask;
        }

        public void OpenHistory() => Calls.Add("history");

        public void StartDelayed(int seconds) => Calls.Add($"delay:{seconds}");

        public void Cancel() => Calls.Add("cancel");
    }
}
