using System.Diagnostics;
using Avalonia.Threading;
using Beam.Core.Capture;
using Beam.Core.Geometry;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Infrastructure.Native;
using Beam.UI.Resources;
using Beam.UI.Services;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Capture;

/// <summary>
/// Owns the single active capture session (CAP-06). Freezes the desktop off the UI thread, shows the overlay,
/// handles delayed captures and history re-edits, and asks before discarding an edited capture.
/// </summary>
internal sealed class CaptureCoordinator : ICaptureHost, ICaptureLauncher
{
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(60);

    private readonly IScreenCaptureService _capture;
    private readonly CaptureServices _services;
    private readonly IWindowManager _windows;
    private readonly HistoryService _history;
    private readonly IClock _clock;
    private readonly ILogger<CaptureCoordinator> _logger;
    private CaptureSession? _session;
    private CountdownWindow? _countdown;
    private bool _starting;

    public CaptureCoordinator(IScreenCaptureService capture, CaptureServices services, IWindowManager windows, HistoryService history, IClock clock, ILogger<CaptureCoordinator> logger)
    {
        _capture = capture;
        _services = services;
        _windows = windows;
        _history = history;
        _clock = clock;
        _logger = logger;
    }

    public bool IsCaptureActive => _session is not null || _countdown is not null || _starting;

    public CaptureSession? ActiveSession => _session;

    public void StartCapture(CaptureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Dispatcher.UIThread.VerifyAccess();
        _ = StartCaptureAsync(request, Stopwatch.StartNew());
    }

    public async Task ReEditAsync(HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_starting)
        {
            return;
        }

        _starting = true;
        try
        {
            if (!await ReleaseActiveSessionAsync())
            {
                return;
            }

            var path = _history.Store.GetImagePath(entry);
            var image = await Task.Run(() => PngCodec.Decode(File.ReadAllBytes(path)));
            var snapshot = DesktopSnapshot.FromImage(image, _clock.Now);
            var opaque = await Task.Run(image.IsFullyOpaque);
            Open(new CaptureSession(snapshot, CaptureMode.Region, _services, this, isReEdit: true, sourceIsOpaque: opaque));
            _session!.SelectAll();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
        {
            _logger.LogWarning(ex, "Opening history image {Id} for editing failed", entry.Id);
            await _services.Dialogs.AlertAsync(Strings.ReEditFailedTitle, Strings.ReEditFailed);
        }
        finally
        {
            _starting = false;
        }
    }

    public void OnSessionClosed(CaptureSession session)
    {
        if (ReferenceEquals(_session, session))
        {
            _session = null;
            _windows.OverlayActive = false;
        }
    }

    public void ShowHistory() => _windows.ShowHistory();

    public void ShowSettings(SettingsSection section) => _windows.ShowSettings(section);

    private async Task StartCaptureAsync(CaptureRequest request, Stopwatch latency)
    {
        if (_starting)
        {
            return;
        }

        if (_countdown is not null)
        {
            // A new request during a countdown replaces it.
            _countdown.CancelCountdown();
            _countdown = null;
        }

        if (_session is { } current && current.Editor.Phase == EditorPhase.Selecting && request.DelaySeconds == 0)
        {
            // Still selecting: switch mode instead of re-freezing (no work is lost).
            current.SelectMode(request.Mode);
            current.Activate();
            if (request.PreselectMonitor)
            {
                current.PreselectMonitorUnderCursor();
            }

            return;
        }

        _starting = true;
        try
        {
            if (!await ReleaseActiveSessionAsync())
            {
                return;
            }

            if (request.DelaySeconds > 0)
            {
                if (!await CountdownAsync(request.DelaySeconds))
                {
                    return;
                }

                latency.Restart();
            }

            var freezeStart = latency.Elapsed;
            var snapshot = await Task.Run(_capture.CaptureDesktop);
            var frozen = latency.Elapsed;

            // Desktop captures are always opaque; only freeform exports introduce transparency.
            var session = new CaptureSession(snapshot, request.Mode, _services, this, isReEdit: false, sourceIsOpaque: true);
            Open(session);
            if (request.PreselectMonitor)
            {
                session.PreselectMonitorUnderCursor();
            }

            _logger.LogInformation(
                "Capture overlay shown: freeze {Freeze:F1} ms, total {Total:F1} ms, {Width}x{Height} via {Source}, {Monitors} monitor(s)",
                (frozen - freezeStart).TotalMilliseconds,
                latency.Elapsed.TotalMilliseconds,
                snapshot.Image.Width,
                snapshot.Image.Height,
                snapshot.Source,
                snapshot.Monitors.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Starting the capture failed");
            _services.Notifications.Show(NotificationKind.Error, Strings.CaptureFailedTitle, Strings.CaptureFailed);
        }
        finally
        {
            _starting = false;
        }
    }

    private void Open(CaptureSession session)
    {
        _session = session;
        _windows.OverlayActive = true;
        session.Show();
    }

    /// <summary>CAP-06: ask before discarding an edited capture. Returns false when the user keeps it.</summary>
    private async Task<bool> ReleaseActiveSessionAsync()
    {
        if (_session is not { } current)
        {
            return true;
        }

        if (current.Editor.Phase == EditorPhase.Editing)
        {
            var discard = await _services.Dialogs.ConfirmAsync(Strings.DiscardCaptureTitle, Strings.DiscardCaptureMessage, Strings.Discard, Strings.KeepEditing, current.ActiveWindow);
            if (!discard)
            {
                if (!current.IsClosed)
                {
                    current.Activate();
                }

                return false;
            }
        }

        current.Close();

        // Give DWM a frame to remove the overlay before the next freeze.
        await Task.Delay(SettleDelay);
        return true;
    }

    private async Task<bool> CountdownAsync(int seconds)
    {
        var cursor = WindowInterop.GetCursorPosition();
        var monitors = _services.Displays.GetMonitors();
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(cursor)) ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? (monitors.Count > 0 ? monitors[0] : null);
        var area = monitor?.WorkArea ?? new IntRect(0, 0, 1280, 720);
        var countdown = _countdown = new CountdownWindow(seconds, area, monitor?.Scale ?? 1);
        var elapsed = await countdown.RunAsync();
        if (ReferenceEquals(_countdown, countdown))
        {
            _countdown = null;
        }

        if (elapsed)
        {
            await Task.Delay(SettleDelay);
        }

        return elapsed;
    }
}
