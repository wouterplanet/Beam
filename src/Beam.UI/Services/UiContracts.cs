using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Beam.Core.Capture;
using Beam.Core.Cloud;
using Beam.Core.History;

namespace Beam.UI.Services;

/// <summary>A request to start a capture (hotkey, tray, command line or toolbar).</summary>
internal sealed record CaptureRequest(CaptureMode Mode, int DelaySeconds = 0, bool PreselectMonitor = false);

internal enum SettingsSection
{
    General,
    Hotkeys,
    Saving,
    Watermark,
    Cloud,
    Privacy,
}

/// <summary>Callbacks from a capture session to the coordinator that owns it.</summary>
internal interface ICaptureHost
{
    void OnSessionClosed(Capture.CaptureSession session);

    void StartCapture(CaptureRequest request);

    void ShowHistory();

    void ShowSettings(SettingsSection section);
}

/// <summary>Starts captures and history re-edits (HIS-05) from the tray, hotkeys and windows.</summary>
internal interface ICaptureLauncher
{
    bool IsCaptureActive { get; }

    void StartCapture(CaptureRequest request);

    Task ReEditAsync(HistoryEntry entry);
}

internal interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText, Window? owner = null);

    Task AlertAsync(string title, string message, Window? owner = null);

    /// <summary>EXP-04: preview of the final image, link policy, explicit confirmation, progress and manual retry.</summary>
    Task<HistoryEntry?> ConfirmUploadAsync(Bitmap preview, CloudLinkPolicy? policy, Func<CancellationToken, Task<HistoryEntry>> upload, Window? owner = null);
}

internal interface IWindowManager
{
    /// <summary>Keep Beam windows above the topmost capture overlay while a session is open.</summary>
    bool OverlayActive { get; set; }

    void ShowSettings(SettingsSection section = SettingsSection.General);

    void ShowHistory();

    void ShowAbout();
}
