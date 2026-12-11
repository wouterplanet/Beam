using System.Runtime.InteropServices;
using Avalonia.Threading;
using Beam.Core.Diagnostics;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Services;

/// <summary>
/// SEC-02: unhandled errors are logged and stored locally as sanitized reports. Reports are only sent after the
/// user enabled crash reporting, configured an HTTPS endpoint and approved the previewed report.
/// </summary>
internal sealed class CrashHandler
{
    private readonly ICrashReportStore _store;
    private readonly ICrashReportSubmitter _submitter;
    private readonly SettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IClock _clock;
    private readonly ILogger<CrashHandler> _logger;

    public CrashHandler(ICrashReportStore store, ICrashReportSubmitter submitter, SettingsService settings, IDialogService dialogs, IClock clock, ILogger<CrashHandler> logger)
    {
        _store = store;
        _submitter = submitter;
        _settings = settings;
        _dialogs = dialogs;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Raised on the UI thread after a recoverable UI-thread error so open captures can be closed.</summary>
    public event EventHandler? RecoverableErrorOccurred;

    public void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                _logger.LogCritical(ex, "Unhandled exception (terminating: {Terminating})", e.IsTerminating);
                Record(ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _logger.LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            _logger.LogError(e.Exception, "Unhandled UI exception");
            Record(e.Exception);

            // Keep the tray app alive; the active capture is closed because its state may be inconsistent.
            e.Handled = true;
            RecoverableErrorOccurred?.Invoke(this, EventArgs.Empty);
        };
    }

    public void Record(Exception exception)
    {
        try
        {
            var report = CrashReportSanitizer.FromException(exception, AppInfo.Version, RuntimeInformation.OSDescription, RuntimeInformation.ProcessArchitecture.ToString(), _clock.Now);
            _store.SavePending(report);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Saving the crash report failed");
        }
    }

    /// <summary>Offer pending reports for submission (explicit consent per report).</summary>
    public async Task ReviewPendingAsync(CancellationToken cancellationToken = default)
    {
        var privacy = _settings.Current.Privacy;
        if (!privacy.CrashReportingEnabled || !SettingsValidator.IsHttpsUrl(privacy.CrashReportEndpoint))
        {
            return;
        }

        foreach (var report in _store.GetPending())
        {
            var preview = $"{report.ExceptionType}: {report.Message}\n\n{report.StackTrace}";
            if (preview.Length > 1200)
            {
                preview = preview[..1200] + "…";
            }

            var send = await _dialogs.ConfirmAsync(Strings.CrashReportTitle, Strings.CrashReportMessage + "\n\n" + preview, Strings.Send, Strings.DontSend);
            if (send)
            {
                try
                {
                    await _submitter.SubmitAsync(report, new Uri(privacy.CrashReportEndpoint), cancellationToken);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "Submitting crash report failed");
                    continue;
                }
            }

            _store.Delete(report.Id);
        }
    }
}
