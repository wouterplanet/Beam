using Beam.Core.Platform;
using Beam.UI.Resources;
using Beam.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Beam.UI.ViewModels;

/// <summary>About window (UX-05): logo, version, copyright, website, third-party notices and update status.</summary>
internal sealed partial class AboutViewModel : ObservableObject
{
    private readonly IFileLauncher _launcher;
    private readonly UpdateService _updates;

    public AboutViewModel(IFileLauncher launcher, UpdateService updates)
    {
        _launcher = launcher;
        _updates = updates;
        UpdateStatus = Describe(updates.LatestStatus);
        ThirdPartyNotices = LoadNotices();
    }

    public string ProductName => AppInfo.ProductName;

    public string VersionText { get; } = string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.AboutVersion, AppInfo.Version);

    public string Tagline => Strings.AboutTagline;

    public string Copyright => AppInfo.Copyright;

    public string Website => AppInfo.Website.AbsoluteUri;

    public string ThirdPartyNotices { get; }

    [ObservableProperty]
    public partial string UpdateStatus { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    public partial bool IsChecking { get; set; }

    [ObservableProperty]
    public partial bool HasUpdate { get; set; }

    [RelayCommand]
    private void OpenWebsite() => _launcher.OpenUrl(AppInfo.Website);

    [RelayCommand]
    private void OpenReleases() => _launcher.OpenUrl(_updates.LatestUpdate?.ReleasePage ?? AppInfo.ReleasesPage);

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckForUpdatesAsync()
    {
        IsChecking = true;
        UpdateStatus = Strings.UpdateChecking;
        try
        {
            var status = await _updates.CheckNowAsync(notify: false);
            UpdateStatus = Describe(status);
        }
        finally
        {
            IsChecking = false;
        }
    }

    private bool CanCheck() => !IsChecking;

    private string Describe(UpdateCheckStatus status)
    {
        HasUpdate = status == UpdateCheckStatus.UpdateAvailable;
        return status switch
        {
            UpdateCheckStatus.UpToDate => Strings.UpdateUpToDate,
            UpdateCheckStatus.UpdateAvailable => string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.UpdateAvailable, _updates.LatestUpdate?.Version),
            UpdateCheckStatus.Failed => Strings.UpdateCheckFailed,
            _ => Strings.UpdateNotChecked,
        };
    }

    private static string LoadNotices()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
            return File.Exists(path) ? File.ReadAllText(path) : Strings.NoticesMissing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Strings.NoticesMissing;
        }
    }
}
