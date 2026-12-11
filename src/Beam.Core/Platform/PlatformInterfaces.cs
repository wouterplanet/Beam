using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.Core.Imaging;
using Beam.Core.Settings;

namespace Beam.Core.Platform;

/// <summary>Freezes the whole virtual desktop (CAP-02). Must not touch network or disk.</summary>
public interface IScreenCaptureService
{
    DesktopSnapshot CaptureDesktop();
}

/// <summary>Current monitor layout in physical virtual-desktop pixels.</summary>
public interface IDisplayLayout
{
    IReadOnlyList<MonitorInfo> GetMonitors();
}

/// <summary>UI element detection (CAP-01, CAP-08). Returns null when inaccessible so the UI falls back to manual selection.</summary>
public interface IUiElementLocator
{
    Task<IntRect?> FindElementBoundsAsync(IntPoint screenPoint, WindowInfo window, CancellationToken cancellationToken);
}

public interface IClipboardService
{
    /// <summary>Place a flattened image on the clipboard as PNG plus DIB/DIBV5 bitmaps, with bounded retry on contention.</summary>
    Task SetImageAsync(PixelBuffer image, byte[] png, CancellationToken cancellationToken = default);

    Task SetTextAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>The clipboard stayed locked by another application after bounded retries.</summary>
public sealed class ClipboardUnavailableException(string message) : IOException(message);

public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>Native Windows notifications (EXP-07).</summary>
public interface INotificationService
{
    void Show(NotificationKind kind, string title, string message);
}

/// <summary>Windows native share sheet (EXP-01).</summary>
public interface IShareService
{
    bool IsSupported { get; }

    Task<bool> ShareFileAsync(string filePath, nint ownerWindow, string title, CancellationToken cancellationToken = default);
}

public interface IFileLauncher
{
    void OpenFolderAndSelect(string filePath);

    void OpenFolder(string folderPath);

    void OpenUrl(Uri url);
}

/// <summary>Windows startup registration (CAP-05).</summary>
public interface IStartupRegistration
{
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}

/// <summary>Desktop shortcut that starts a capture (CAP-04).</summary>
public interface IDesktopShortcutService
{
    bool Exists { get; }

    void Create();

    void Remove();
}

public enum HotkeyRegistrationStatus
{
    Registered,
    Conflict,
    Invalid,
}

public sealed record HotkeyRegistrationResult(HotkeyAction Action, HotkeyGesture Gesture, HotkeyRegistrationStatus Status, string? Guidance = null);

public sealed class HotkeyPressedEventArgs(HotkeyAction action) : EventArgs
{
    public HotkeyAction Action { get; } = action;
}

/// <summary>System-wide hotkeys (CAP-04). Conflicts are reported with actionable guidance.</summary>
public interface IHotkeyService : IDisposable
{
    /// <summary>Raised on a background thread; consumers must marshal to the UI thread.</summary>
    event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    IReadOnlyList<HotkeyRegistrationResult> RegisterAll(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> gestures);

    void UnregisterAll();

    /// <summary>Check whether a gesture is free at the OS level without keeping it registered.</summary>
    HotkeyRegistrationStatus Probe(HotkeyGesture gesture);
}

public interface ICredentialStore
{
    string? Read(string name);

    void Write(string name, string secret);

    void Delete(string name);

    /// <summary>Remove every credential Beam created (uninstall cleanup).</summary>
    int DeleteAll();
}

public interface IClock
{
    DateTimeOffset Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Application data locations (BUILD-ALL.md portable/installed defaults).</summary>
public interface IAppPaths
{
    bool IsPortable { get; }

    string ExecutableDirectory { get; }

    string SettingsFile { get; }

    /// <summary>True when portable settings could not be written beside the executable and AppData is used instead.</summary>
    bool SettingsUseFallbackLocation { get; }

    string DataDirectory { get; }

    string HistoryDirectory { get; }

    string LogsDirectory { get; }

    string CrashDirectory { get; }

    string TempDirectory { get; }

    string DefaultSaveFolder { get; }
}
