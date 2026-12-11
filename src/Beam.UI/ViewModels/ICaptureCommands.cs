using Beam.Core.Annotations;
using Beam.Core.Capture;

namespace Beam.UI.ViewModels;

/// <summary>Actions the overlay toolbars invoke on the active capture session.</summary>
public interface ICaptureCommands
{
    void SelectTool(ToolKind tool);

    void SelectColor(ArgbColor color);

    void SelectThickness(StrokeThickness thickness);

    void SelectMode(CaptureMode mode);

    void Undo();

    void Redo();

    void ToggleWatermark();

    Task CopyAsync();

    Task SaveAsync();

    Task ShareAsync();

    Task UploadAsync();

    void OpenHistory();

    void StartDelayed(int seconds);

    void Cancel();
}
