using System.Globalization;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Core.Updates;
using Beam.UI.Resources;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Services;

internal enum UpdateCheckStatus
{
    NotChecked,
    UpToDate,
    UpdateAvailable,
    Failed,
}

/// <summary>
/// DST-02: periodic update checks with a notification. Beam never downloads or installs updates itself.
/// Checks run off the capture path, only when enabled in settings.
/// </summary>
internal sealed class UpdateService : IDisposable
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(30);
    private readonly IUpdateChecker _checker;
    private readonly SettingsService _settings;
    private readonly INotificationService _notifications;
    private readonly ILogger<UpdateService> _logger;
    private readonly CancellationTokenSource _cts = new();
    private SemVersion? _notifiedVersion;

    public UpdateService(IUpdateChecker checker, SettingsService settings, INotificationService notifications, ILogger<UpdateService> logger)
    {
        _checker = checker;
        _settings = settings;
        _notifications = notifications;
        _logger = logger;
    }

    public UpdateCheckStatus LatestStatus { get; private set; }

    public UpdateInfo? LatestUpdate { get; private set; }

    public void StartBackgroundChecks() => _ = Task.Run(() => LoopAsync(_cts.Token));

    public async Task<UpdateCheckStatus> CheckNowAsync(bool notify, CancellationToken cancellationToken = default)
    {
        try
        {
            var current = AppInfo.SemanticVersion;
            var latest = await _checker.GetLatestAsync(current.IsPrerelease, cancellationToken).ConfigureAwait(false);
            LatestUpdate = UpdatePolicy.IsNewer(current, latest) ? latest : null;
            LatestStatus = LatestUpdate is null ? UpdateCheckStatus.UpToDate : UpdateCheckStatus.UpdateAvailable;
            if (notify && LatestUpdate is { } update && update.Version != _notifiedVersion)
            {
                _notifiedVersion = update.Version;
                _notifications.Show(NotificationKind.Info, Strings.UpdateAvailableTitle, string.Format(CultureInfo.CurrentCulture, Strings.UpdateAvailable, update.Version));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "Update check failed");
            LatestStatus = UpdateCheckStatus.Failed;
        }

        return LatestStatus;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private async Task LoopAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(InitialDelay, token).ConfigureAwait(false);
            while (!token.IsCancellationRequested)
            {
                if (_settings.Current.CheckForUpdates)
                {
                    await CheckNowAsync(notify: true, token).ConfigureAwait(false);
                }

                await Task.Delay(UpdatePolicy.CheckInterval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
