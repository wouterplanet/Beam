using Beam.Core.Annotations;
using Beam.Core.Capture;

namespace Beam.Core.Settings;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

public enum WatermarkPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    Center,
}

public enum CloudProviderKind
{
    None,
    R2Direct,
    Gateway,
}

/// <summary>
/// User settings (UX-03). Stored as JSON; secrets are never part of this object (see ICredentialStore).
/// Defaults follow BUILD-ALL.md V3 defaults and docs/adr/0005-storage-settings-history.md.
/// </summary>
public sealed record BeamSettings
{
    public const int CurrentSchemaVersion = 1;
    public const int DefaultHistoryMaxCount = 500;
    public const int MinHistoryMaxCount = 10;
    public const int MaxHistoryMaxCount = 10_000;
    public const int HistoryRetentionDays = 30;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public bool StartWithWindows { get; init; }
    public ThemePreference Theme { get; init; } = ThemePreference.System;
    public CaptureMode DefaultCaptureMode { get; init; } = CaptureMode.Region;

    /// <summary>Empty means the default folder (Pictures\Beam).</summary>
    public string SaveFolder { get; init; } = string.Empty;

    public int HistoryMaxCount { get; init; } = DefaultHistoryMaxCount;
    public bool ShowNotifications { get; init; } = true;
    public bool CheckForUpdates { get; init; } = true;
    public HotkeySettings Hotkeys { get; init; } = new();
    public EditorPreferences Editor { get; init; } = new();
    public WatermarkSettings Watermark { get; init; } = new();
    public CloudSettings Cloud { get; init; } = new();
    public PrivacySettings Privacy { get; init; } = new();
}

public sealed record HotkeySettings
{
    public string? CaptureRegion { get; init; } = "PrintScreen";
    public string? CaptureWindow { get; init; } = "Alt+PrintScreen";
    public string? CaptureMonitor { get; init; } = "Ctrl+PrintScreen";
    public string? CaptureFreeform { get; init; }
    public string? CaptureElement { get; init; }

    public string? Get(HotkeyAction action) => action switch
    {
        HotkeyAction.CaptureRegion => CaptureRegion,
        HotkeyAction.CaptureWindow => CaptureWindow,
        HotkeyAction.CaptureMonitor => CaptureMonitor,
        HotkeyAction.CaptureFreeform => CaptureFreeform,
        _ => CaptureElement,
    };

    public HotkeySettings With(HotkeyAction action, string? gesture) => action switch
    {
        HotkeyAction.CaptureRegion => this with { CaptureRegion = gesture },
        HotkeyAction.CaptureWindow => this with { CaptureWindow = gesture },
        HotkeyAction.CaptureMonitor => this with { CaptureMonitor = gesture },
        HotkeyAction.CaptureFreeform => this with { CaptureFreeform = gesture },
        _ => this with { CaptureElement = gesture },
    };

    /// <summary>Parsed gestures for assigned, valid hotkeys.</summary>
    public IReadOnlyDictionary<HotkeyAction, HotkeyGesture> ToGestures()
    {
        var map = new Dictionary<HotkeyAction, HotkeyGesture>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (HotkeyGesture.TryParse(Get(action), out var g))
            {
                map[action] = g;
            }
        }

        return map;
    }
}

/// <summary>Remembered editor state (EDT-05).</summary>
public sealed record EditorPreferences
{
    public ToolKind LastTool { get; init; } = ToolKind.Select;
    public string LastColor { get; init; } = Palette.Red.ToHex();
    public StrokeThickness LastThickness { get; init; } = StrokeThickness.Medium;
}

/// <summary>Watermark (EDT-06). Applied manually per capture; off by default (V3 default).</summary>
public sealed record WatermarkSettings
{
    public string Text { get; init; } = string.Empty;
    public string Color { get; init; } = "#FFFFFFFF";
    public double FontSize { get; init; } = 24;
    public double Opacity { get; init; } = 0.6;
    public WatermarkPosition Position { get; init; } = WatermarkPosition.BottomRight;
}

/// <summary>Cloud configuration (EXP-03..EXP-06). Secrets live in the Windows credential store.</summary>
public sealed record CloudSettings
{
    public const int MaxPresignedExpiryDays = 7;

    public CloudProviderKind Provider { get; init; } = CloudProviderKind.None;
    public string R2AccountId { get; init; } = string.Empty;
    public string R2Bucket { get; init; } = string.Empty;
    public string R2AccessKeyId { get; init; } = string.Empty;

    /// <summary>Optional public custom-domain base URL. When empty, links are presigned (max 7 days).</summary>
    public string R2PublicBaseUrl { get; init; } = string.Empty;

    public int R2PresignedExpiryDays { get; init; } = MaxPresignedExpiryDays;
    public string GatewayUrl { get; init; } = string.Empty;

    /// <summary>Client-side throttle only; it is not server-side rate limiting.</summary>
    public int ClientUploadsPerMinute { get; init; } = 10;
}

/// <summary>Crash reporting (SEC-02): opt-in, off by default, no live submission without endpoint.</summary>
public sealed record PrivacySettings
{
    public bool CrashReportingEnabled { get; init; }
    public string CrashReportEndpoint { get; init; } = string.Empty;
}
