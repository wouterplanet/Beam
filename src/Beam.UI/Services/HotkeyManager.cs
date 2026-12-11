using System.Globalization;
using Avalonia.Threading;
using Beam.Core.Capture;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Infrastructure.Hotkeys;
using Beam.UI.Resources;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Services;

/// <summary>
/// Keeps global hotkeys registered according to settings (CAP-04) and turns presses into capture requests.
/// Conflicts are surfaced once per change with actionable guidance.
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    private readonly IHotkeyService _hotkeys;
    private readonly SettingsService _settings;
    private readonly ICaptureLauncher _launcher;
    private readonly INotificationService _notifications;
    private readonly ILogger<HotkeyManager> _logger;
    private IReadOnlyList<HotkeyRegistrationResult> _results = [];
    private bool _suspended;

    public HotkeyManager(IHotkeyService hotkeys, SettingsService settings, ICaptureLauncher launcher, INotificationService notifications, ILogger<HotkeyManager> logger)
    {
        _hotkeys = hotkeys;
        _settings = settings;
        _launcher = launcher;
        _notifications = notifications;
        _logger = logger;
        _hotkeys.HotkeyPressed += OnHotkeyPressed;
        _settings.Changed += OnSettingsChanged;
    }

    public event EventHandler? RegistrationChanged;

    public IReadOnlyList<HotkeyRegistrationResult> Results => _results;

    public void Start() => Register(notify: true);

    /// <summary>Temporarily release hotkeys while the user records a new gesture in Settings.</summary>
    public void Suspend()
    {
        _suspended = true;
        _hotkeys.UnregisterAll();
    }

    public void Resume()
    {
        _suspended = false;
        Register(notify: false);
    }

    public HotkeyRegistrationStatus Probe(HotkeyGesture gesture) => _hotkeys.Probe(gesture);

    /// <summary>
    /// Register again when a shortcut was unavailable because another app held it, so it becomes active once that
    /// app has released it.
    /// </summary>
    public void RetryUnavailable()
    {
        if (!_suspended && _results.Any(r => r.Status == HotkeyRegistrationStatus.Conflict))
        {
            Register(notify: false);
        }
    }

    public static string? GuidanceFor(HotkeyRegistrationResult result) => result.Status switch
    {
        HotkeyRegistrationStatus.Conflict when result.Gesture.VirtualKey == HotkeyGesture.VkPrintScreen && result.Gesture.Modifiers == HotkeyModifiers.None
            => Strings.HotkeyPrintScreenGuidance,
        HotkeyRegistrationStatus.Conflict => Strings.HotkeyConflictGuidance,
        HotkeyRegistrationStatus.Invalid => Strings.HotkeyInvalidGuidance,
        _ => null,
    };

    public void Dispose()
    {
        _hotkeys.HotkeyPressed -= OnHotkeyPressed;
        _settings.Changed -= OnSettingsChanged;
    }

    private void Register(bool notify)
    {
        if (_suspended)
        {
            return;
        }

        try
        {
            _results = _hotkeys.RegisterAll(_settings.Current.Hotkeys.ToGestures());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogError(ex, "Registering hotkeys failed");
            _results = [];
        }

        RegistrationChanged?.Invoke(this, EventArgs.Empty);
        var failed = _results.Where(r => r.Status != HotkeyRegistrationStatus.Registered).ToList();
        if (notify && failed.Count > 0)
        {
            var names = string.Join(", ", failed.Select(r => r.Gesture.ToString()));
            var guidance = GuidanceFor(failed[0]) ?? string.Empty;
            _notifications.Show(NotificationKind.Warning, Strings.HotkeyConflictTitle, string.Format(CultureInfo.CurrentCulture, Strings.HotkeyConflictMessage, names) + " " + guidance);
        }

        if (Win32HotkeyService.IsPrintScreenReservedBySnipping() == true
            && _results.Any(r => r.Status == HotkeyRegistrationStatus.Registered && r.Gesture.VirtualKey == HotkeyGesture.VkPrintScreen && r.Gesture.Modifiers == HotkeyModifiers.None))
        {
            _logger.LogInformation("PrintScreen registered while Windows reports the Snipping Tool PrintScreen setting as enabled");
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Hotkeys != e.Current.Hotkeys)
        {
            Dispatcher.UIThread.Post(() => Register(notify: false));
        }
    }

    private void OnHotkeyPressed(object? sender, HotkeyPressedEventArgs e)
    {
        var request = e.Action switch
        {
            HotkeyAction.CaptureWindow => new CaptureRequest(CaptureMode.Window),
            HotkeyAction.CaptureMonitor => new CaptureRequest(CaptureMode.Monitor, PreselectMonitor: true),
            HotkeyAction.CaptureFreeform => new CaptureRequest(CaptureMode.Freeform),
            HotkeyAction.CaptureElement => new CaptureRequest(CaptureMode.Element),
            _ => new CaptureRequest(CaptureMode.Region),
        };

        Dispatcher.UIThread.Post(() => _launcher.StartCapture(request));
    }
}
