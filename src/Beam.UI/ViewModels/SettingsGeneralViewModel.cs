using System.Globalization;
using Beam.Core.Capture;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Beam.UI.ViewModels;

/// <summary>General settings: theme (UX-02), startup (CAP-05), default capture mode, notifications, updates, desktop shortcut.</summary>
internal sealed partial class SettingsGeneralViewModel : SettingsSectionViewModel
{
    private readonly IDesktopShortcutService _shortcut;
    private readonly IWindowManager _windows;
    private readonly ILogger _logger;
    private bool _syncingShortcut;

    public SettingsGeneralViewModel(SettingsContext context, IDesktopShortcutService shortcut, IWindowManager windows, ILogger logger)
        : base(context, SettingsStrings.SectionGeneral)
    {
        _shortcut = shortcut;
        _windows = windows;
        _logger = logger;
        Themes =
        [
            new(ThemePreference.System, SettingsStrings.ThemeSystem),
            new(ThemePreference.Light, SettingsStrings.ThemeLight),
            new(ThemePreference.Dark, SettingsStrings.ThemeDark),
        ];
        CaptureModes =
        [
            new(CaptureMode.Region, Strings.ModeRegion),
            new(CaptureMode.Window, Strings.ModeWindow),
            new(CaptureMode.Monitor, Strings.ModeMonitor),
            new(CaptureMode.Freeform, Strings.ModeFreeform),
            new(CaptureMode.Element, Strings.ModeElement),
        ];
        Load(context.Settings.Current);
        RefreshShortcutState();
    }

    public IReadOnlyList<SettingsChoice<ThemePreference>> Themes { get; }

    public IReadOnlyList<SettingsChoice<CaptureMode>> CaptureModes { get; }

    public string VersionText { get; } = string.Format(CultureInfo.CurrentCulture, Strings.AboutVersion, AppInfo.Version);

    [ObservableProperty]
    public partial SettingsChoice<ThemePreference>? SelectedTheme { get; set; }

    [ObservableProperty]
    public partial SettingsChoice<CaptureMode>? SelectedCaptureMode { get; set; }

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    [ObservableProperty]
    public partial bool ShowNotifications { get; set; }

    [ObservableProperty]
    public partial bool CheckForUpdates { get; set; }

    [ObservableProperty]
    public partial bool DesktopShortcut { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShortcutError))]
    public partial string? ShortcutError { get; set; }

    public bool HasShortcutError => !string.IsNullOrEmpty(ShortcutError);

    /// <summary>Re-read whether the desktop shortcut exists (it can be deleted outside Beam).</summary>
    public void RefreshShortcutState()
    {
        _syncingShortcut = true;
        try
        {
            DesktopShortcut = _shortcut.Exists;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Reading the desktop shortcut state failed");
        }
        finally
        {
            _syncingShortcut = false;
        }
    }

    protected override void OnLoad(BeamSettings settings)
    {
        SelectedTheme = Themes.FirstOrDefault(t => t.Value == settings.Theme) ?? Themes[0];
        SelectedCaptureMode = CaptureModes.FirstOrDefault(m => m.Value == settings.DefaultCaptureMode) ?? CaptureModes[0];
        StartWithWindows = settings.StartWithWindows;
        ShowNotifications = settings.ShowNotifications;
        CheckForUpdates = settings.CheckForUpdates;
    }

    partial void OnSelectedThemeChanged(SettingsChoice<ThemePreference>? value)
    {
        if (value is not null)
        {
            ApplyOrRevert(s => s with { Theme = value.Value });
        }
    }

    partial void OnSelectedCaptureModeChanged(SettingsChoice<CaptureMode>? value)
    {
        if (value is not null)
        {
            ApplyOrRevert(s => s with { DefaultCaptureMode = value.Value });
        }
    }

    partial void OnStartWithWindowsChanged(bool value) => ApplyOrRevert(s => s with { StartWithWindows = value });

    partial void OnShowNotificationsChanged(bool value) => ApplyOrRevert(s => s with { ShowNotifications = value });

    partial void OnCheckForUpdatesChanged(bool value) => ApplyOrRevert(s => s with { CheckForUpdates = value });

    partial void OnDesktopShortcutChanged(bool value)
    {
        if (_syncingShortcut)
        {
            return;
        }

        try
        {
            if (value)
            {
                _shortcut.Create();
            }
            else
            {
                _shortcut.Remove();
            }

            ShortcutError = null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Updating the desktop shortcut failed");
            ShortcutError = value ? SettingsStrings.ShortcutCreateFailed : SettingsStrings.ShortcutRemoveFailed;
            RefreshShortcutState();
        }
    }

    [RelayCommand]
    private void ShowAbout() => _windows.ShowAbout();
}
