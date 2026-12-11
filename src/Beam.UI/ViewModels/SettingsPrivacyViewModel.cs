using System.Globalization;
using Beam.Core.Diagnostics;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Beam.UI.ViewModels;

/// <summary>
/// Privacy settings (SEC-02): crash reporting is opt-in and off by default; reports are only sent to an HTTPS
/// endpoint after the user reviewed each one. Beam sends no telemetry.
/// </summary>
internal sealed partial class SettingsPrivacyViewModel : SettingsSectionViewModel
{
    private readonly CrashHandler _crashHandler;
    private readonly ICrashReportStore _reports;
    private readonly IFileLauncher _files;
    private readonly IAppPaths _paths;
    private readonly ILogger _logger;

    public SettingsPrivacyViewModel(SettingsContext context, CrashHandler crashHandler, ICrashReportStore reports, IFileLauncher files, IAppPaths paths, ILogger logger)
        : base(context, SettingsStrings.SectionPrivacy)
    {
        _crashHandler = crashHandler;
        _reports = reports;
        _files = files;
        _paths = paths;
        _logger = logger;
        Load(context.Settings.Current);
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReviewPendingCommand))]
    public partial bool CrashReportingEnabled { get; set; }

    [ObservableProperty]
    public partial string CrashReportEndpoint { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEndpointError))]
    public partial string? EndpointError { get; set; }

    public bool HasEndpointError => !string.IsNullOrEmpty(EndpointError);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingReportsText))]
    [NotifyCanExecuteChangedFor(nameof(ReviewPendingCommand))]
    public partial int PendingReportCount { get; private set; }

    public string PendingReportsText => PendingReportCount == 0
        ? SettingsStrings.CrashNoPendingReports
        : string.Format(CultureInfo.CurrentCulture, SettingsStrings.CrashPendingReports, PendingReportCount);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReviewPendingCommand))]
    public partial bool IsReviewing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActionError))]
    public partial string? ActionError { get; set; }

    public bool HasActionError => !string.IsNullOrEmpty(ActionError);

    /// <summary>Count the locally stored reports waiting for review (disk IO off the UI thread).</summary>
    public async Task RefreshPendingAsync()
    {
        try
        {
            PendingReportCount = await Task.Run(() => _reports.GetPending().Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Reading pending crash reports failed");
            PendingReportCount = 0;
        }
    }

    public override void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
        var endpoint = Current.Privacy.CrashReportEndpoint;
        EndpointError = errors.Any(e => SettingsErrorText.IsUrlError(e, endpoint)) ? SettingsStrings.ErrorUrlNotHttps : null;
    }

    protected override void OnLoad(BeamSettings settings)
    {
        CrashReportingEnabled = settings.Privacy.CrashReportingEnabled;
        CrashReportEndpoint = settings.Privacy.CrashReportEndpoint;
        EndpointError = null;
    }

    partial void OnCrashReportingEnabledChanged(bool value) =>
        ApplyOrRevert(s => s with { Privacy = s.Privacy with { CrashReportingEnabled = value } });

    partial void OnCrashReportEndpointChanged(string value)
    {
        if (IsLoading)
        {
            return;
        }

        var url = value?.Trim() ?? string.Empty;
        EndpointError = Apply(s => s with { Privacy = s.Privacy with { CrashReportEndpoint = url } }, e => SettingsErrorText.IsUrlError(e, url));
        ReviewPendingCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanReviewPending))]
    private async Task ReviewPendingAsync()
    {
        IsReviewing = true;
        try
        {
            await _crashHandler.ReviewPendingAsync();
            ActionError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Reviewing crash reports failed");
            ActionError = Strings.ActionFailed;
        }
        finally
        {
            IsReviewing = false;
        }

        await RefreshPendingAsync();
    }

    private bool CanReviewPending() =>
        !IsReviewing
        && PendingReportCount > 0
        && Current.Privacy.CrashReportingEnabled
        && SettingsValidator.IsHttpsUrl(Current.Privacy.CrashReportEndpoint);

    [RelayCommand]
    private async Task OpenLogsAsync()
    {
        var folder = _paths.LogsDirectory;
        try
        {
            await Task.Run(() => _files.OpenFolder(folder));
            ActionError = null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Opening the logs folder failed");
            ActionError = SettingsStrings.OpenFolderFailed;
        }
    }
}
