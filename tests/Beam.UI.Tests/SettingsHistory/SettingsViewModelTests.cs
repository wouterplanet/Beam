using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Beam.Core.Capture;
using Beam.Core.Cloud;
using Beam.Core.Diagnostics;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.Services;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>UX-03 settings window: auto-apply, inline validation that keeps the last valid value, reset and privacy.</summary>
public sealed class SettingsViewModelTests
{
    private static string HistoryLimitError => string.Format(
        CultureInfo.CurrentCulture,
        SettingsStrings.ErrorHistoryLimitRange,
        BeamSettings.MinHistoryMaxCount,
        BeamSettings.MaxHistoryMaxCount);

    [AvaloniaFact]
    public async Task Opening_shows_the_stored_settings()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Shots");
        await using var host = new SettingsTestHost(new BeamSettings
        {
            Theme = ThemePreference.Light,
            DefaultCaptureMode = CaptureMode.Monitor,
            SaveFolder = folder,
            HistoryMaxCount = 42,
            Watermark = new WatermarkSettings { Text = "ACME", Position = WatermarkPosition.TopLeft },
        });
        using var vm = host.CreateViewModel();

        Assert.Equal(ThemePreference.Light, vm.General.SelectedTheme?.Value);
        Assert.Equal(CaptureMode.Monitor, vm.General.SelectedCaptureMode?.Value);
        Assert.Equal(folder, vm.Saving.SaveFolder);
        Assert.Equal(42m, vm.Saving.HistoryMaxCount);
        Assert.Equal("ACME", vm.Watermark.Text);
        Assert.Equal(WatermarkPosition.TopLeft, vm.Watermark.SelectedPosition?.Value);
        Assert.Equal(HorizontalAlignment.Left, vm.Watermark.PreviewHorizontalAlignment);
        Assert.Equal(VerticalAlignment.Top, vm.Watermark.PreviewVerticalAlignment);
        Assert.Same(vm.General, vm.SelectedSection?.Page);
        Assert.Empty(host.Store.Saved);
    }

    [AvaloniaFact]
    public async Task General_changes_apply_immediately_and_are_saved()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.General.SelectedTheme = vm.General.Themes.Single(t => t.Value == ThemePreference.Dark);
        vm.General.SelectedCaptureMode = vm.General.CaptureModes.Single(m => m.Value == CaptureMode.Window);
        vm.General.StartWithWindows = true;
        vm.General.ShowNotifications = false;
        vm.General.CheckForUpdates = false;

        var current = host.Settings.Current;
        Assert.Equal(ThemePreference.Dark, current.Theme);
        Assert.Equal(CaptureMode.Window, current.DefaultCaptureMode);
        Assert.True(current.StartWithWindows);
        Assert.False(current.ShowNotifications);
        Assert.False(current.CheckForUpdates);

        await host.Settings.FlushAsync();
        Assert.Equal(current, host.Store.Saved.Last());
    }

    [AvaloniaFact]
    public async Task Invalid_save_folder_keeps_the_last_valid_value_and_shows_an_error()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.Saving.SaveFolder = "relative\\Shots";

        Assert.Equal(SettingsStrings.ErrorSaveFolderInvalid, vm.Saving.SaveFolderError);
        Assert.True(vm.Saving.HasSaveFolderError);
        Assert.Equal(string.Empty, host.Settings.Current.SaveFolder);
        Assert.Equal(host.Paths.DefaultSaveFolder, vm.Saving.EffectiveSaveFolder);

        var folder = Path.Combine(AppContext.BaseDirectory, "Shots");
        vm.Saving.SaveFolder = folder;

        Assert.Null(vm.Saving.SaveFolderError);
        Assert.Equal(folder, host.Settings.Current.SaveFolder);
        Assert.Equal(folder, vm.Saving.EffectiveSaveFolder);
    }

    [AvaloniaFact]
    public async Task Own_changes_do_not_overwrite_text_that_is_still_being_typed()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.Saving.SaveFolder = "Sho";
        vm.General.ShowNotifications = false;

        Assert.False(host.Settings.Current.ShowNotifications);
        Assert.Equal("Sho", vm.Saving.SaveFolder);
        Assert.Equal(SettingsStrings.ErrorSaveFolderInvalid, vm.Saving.SaveFolderError);
    }

    [AvaloniaFact]
    public async Task Save_folder_with_characters_Windows_rejects_is_not_applied()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.Saving.SaveFolder = @"C:\bad<>|name";

        Assert.Equal(SettingsStrings.ErrorSaveFolderInvalidCharacters, vm.Saving.SaveFolderError);
        Assert.True(vm.Saving.HasSaveFolderError);
        Assert.Equal(string.Empty, host.Settings.Current.SaveFolder);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData(3.0)]
    [InlineData(10001.0)]
    [InlineData(25.5)]
    public async Task Invalid_history_limits_show_an_error_and_keep_the_last_valid_limit(double? input)
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        vm.Saving.HistoryMaxCount = 250;
        Assert.Equal(250, host.Settings.Current.HistoryMaxCount);
        Assert.Null(vm.Saving.HistoryMaxCountError);

        vm.Saving.HistoryMaxCount = (decimal?)input;

        Assert.Equal(HistoryLimitError, vm.Saving.HistoryMaxCountError);
        Assert.True(vm.Saving.HasHistoryMaxCountError);
        Assert.Equal(250, host.Settings.Current.HistoryMaxCount);

        vm.Saving.CommitHistoryMaxCount();

        Assert.Equal(250m, vm.Saving.HistoryMaxCount);
        Assert.Null(vm.Saving.HistoryMaxCountError);
        Assert.Equal(250, host.Settings.Current.HistoryMaxCount);

        vm.Saving.HistoryMaxCount = 10000;

        Assert.Null(vm.Saving.HistoryMaxCountError);
        Assert.Equal(10000, host.Settings.Current.HistoryMaxCount);
    }

    [AvaloniaTheory]
    [InlineData("abc", true)]
    [InlineData("", true)]
    [InlineData("9", true)]
    [InlineData("12.5", true)]
    [InlineData("10", false)]
    [InlineData("10000", false)]
    public async Task Typed_history_limit_text_is_validated(string text, bool invalid)
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.Saving.ValidateHistoryMaxCountInput(text.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal));

        Assert.Equal(invalid ? HistoryLimitError : null, vm.Saving.HistoryMaxCountError);
    }

    [AvaloniaFact]
    public async Task Returning_to_the_saving_section_shows_the_limit_in_effect()
    {
        await using var host = new SettingsTestHost(new BeamSettings { HistoryMaxCount = 42 });
        using var vm = host.CreateViewModel();
        vm.Select(SettingsSection.Saving);

        vm.Saving.HistoryMaxCount = null;
        Assert.True(vm.Saving.HasHistoryMaxCountError);
        vm.Select(SettingsSection.General);
        vm.Select(SettingsSection.Saving);

        Assert.Equal(42m, vm.Saving.HistoryMaxCount);
        Assert.Null(vm.Saving.HistoryMaxCountError);
        Assert.Equal(42, host.Settings.Current.HistoryMaxCount);
    }

    [AvaloniaFact]
    public async Task Saving_actions_open_the_folder_and_the_history_window()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        await vm.Saving.OpenSaveFolderCommand.ExecuteAsync(null);
        vm.Saving.OpenHistoryCommand.Execute(null);

        Assert.Equal(host.Paths.DefaultSaveFolder, Assert.Single(host.Files.Folders));
        Assert.Null(vm.Saving.ActionError);
        Assert.Equal(1, host.Windows.HistoryShown);

        host.Files.Fail = true;
        await vm.Saving.OpenSaveFolderCommand.ExecuteAsync(null);
        Assert.Equal(SettingsStrings.OpenFolderFailed, vm.Saving.ActionError);
    }

    [AvaloniaFact]
    public async Task Watermark_rejects_invalid_colors_and_accepts_palette_swatches()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var defaultColor = host.Settings.Current.Watermark.Color;

        vm.Watermark.Text = "© ACME";
        vm.Watermark.ColorText = "not a color";

        Assert.Equal(SettingsStrings.ErrorWatermarkColorInvalid, vm.Watermark.ColorError);
        Assert.Equal(defaultColor, host.Settings.Current.Watermark.Color);
        Assert.Equal("© ACME", host.Settings.Current.Watermark.Text);

        var blue = vm.Watermark.Swatches.Single(s => s.Name == Strings.ColorBlue);
        vm.Watermark.SelectSwatchCommand.Execute(blue);

        Assert.Null(vm.Watermark.ColorError);
        Assert.Equal(blue.Color.ToHex(), vm.Watermark.ColorText);
        Assert.Equal(blue.Color.ToHex(), host.Settings.Current.Watermark.Color);
    }

    [AvaloniaFact]
    public async Task Watermark_size_opacity_and_position_apply_and_update_the_preview()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.Watermark.FontSize = 40;
        vm.Watermark.OpacityPercent = 35;
        vm.Watermark.SelectedPosition = vm.Watermark.Positions.Single(p => p.Value == WatermarkPosition.Center);

        var watermark = host.Settings.Current.Watermark;
        Assert.Equal(40, watermark.FontSize);
        Assert.Equal(0.35, watermark.Opacity, 3);
        Assert.Equal(WatermarkPosition.Center, watermark.Position);
        Assert.Equal(40, vm.Watermark.PreviewFontSize);
        Assert.Equal(0.35, vm.Watermark.PreviewOpacity, 3);
        Assert.Equal(HorizontalAlignment.Center, vm.Watermark.PreviewHorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, vm.Watermark.PreviewVerticalAlignment);
    }

    [AvaloniaFact]
    public async Task Crash_reporting_endpoint_must_use_https()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        Assert.False(vm.Privacy.CrashReportingEnabled);

        vm.Privacy.CrashReportEndpoint = "http://crash.example.com/report";

        Assert.Equal(SettingsStrings.ErrorUrlNotHttps, vm.Privacy.EndpointError);
        Assert.Equal(string.Empty, host.Settings.Current.Privacy.CrashReportEndpoint);

        vm.Privacy.CrashReportEndpoint = "https://crash.example.com/report";

        Assert.Null(vm.Privacy.EndpointError);
        Assert.Equal("https://crash.example.com/report", host.Settings.Current.Privacy.CrashReportEndpoint);
    }

    [AvaloniaFact]
    public async Task Pending_crash_reports_are_only_sent_after_opt_in_and_review()
    {
        await using var host = new SettingsTestHost();
        host.CrashReports.SavePending(new CrashReport { Id = "r1", ExceptionType = "System.InvalidOperationException", Message = "boom" });
        using var vm = host.CreateViewModel();
        await vm.RefreshExternalStateAsync();

        Assert.Equal(1, vm.Privacy.PendingReportCount);
        Assert.False(vm.Privacy.ReviewPendingCommand.CanExecute(null));

        vm.Privacy.CrashReportingEnabled = true;
        vm.Privacy.CrashReportEndpoint = "https://crash.example.com/report";
        Assert.True(vm.Privacy.ReviewPendingCommand.CanExecute(null));

        host.Dialogs.ConfirmResult = true;
        await vm.Privacy.ReviewPendingCommand.ExecuteAsync(null);

        var submitted = Assert.Single(host.CrashSubmitter.Submitted);
        Assert.Equal("r1", submitted.Report.Id);
        Assert.Equal(new Uri("https://crash.example.com/report"), submitted.Endpoint);
        Assert.Empty(host.CrashReports.GetPending());
        Assert.Equal(0, vm.Privacy.PendingReportCount);
        Assert.Equal(SettingsStrings.CrashNoPendingReports, vm.Privacy.PendingReportsText);
        Assert.False(vm.Privacy.ReviewPendingCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Open_logs_opens_the_logs_folder()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        await vm.Privacy.OpenLogsCommand.ExecuteAsync(null);

        Assert.Equal(host.Paths.LogsDirectory, Assert.Single(host.Files.Folders));
    }

    [AvaloniaFact]
    public async Task Desktop_shortcut_toggle_creates_removes_and_reports_failures()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.General.DesktopShortcut = true;
        Assert.True(host.Shortcut.Exists);

        vm.General.DesktopShortcut = false;
        Assert.False(host.Shortcut.Exists);

        host.Shortcut.FailCreate = true;
        vm.General.DesktopShortcut = true;

        Assert.False(vm.General.DesktopShortcut);
        Assert.Equal(SettingsStrings.ShortcutCreateFailed, vm.General.ShortcutError);
    }

    [AvaloniaFact]
    public async Task Refresh_picks_up_a_shortcut_created_outside_Beam()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        host.Shortcut.Exists = true;
        await vm.RefreshExternalStateAsync();

        Assert.True(vm.General.DesktopShortcut);
    }

    [AvaloniaFact]
    public async Task About_opens_the_about_window()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.General.ShowAboutCommand.Execute(null);

        Assert.Equal(1, host.Windows.AboutShown);
        Assert.Contains(AppInfo.Version, vm.General.VersionText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Reset_to_defaults_requires_confirmation_and_keeps_stored_credentials()
    {
        await using var host = new SettingsTestHost(new BeamSettings { Theme = ThemePreference.Dark, HistoryMaxCount = 42 });
        host.Credentials.Secrets[CredentialNames.GatewayApiKey] = "stored-key";
        using var vm = host.CreateViewModel();

        host.Dialogs.ConfirmResult = false;
        await vm.ResetToDefaultsCommand.ExecuteAsync(null);
        Assert.Equal(ThemePreference.Dark, host.Settings.Current.Theme);

        host.Dialogs.ConfirmResult = true;
        await vm.ResetToDefaultsCommand.ExecuteAsync(null);

        Assert.Equal(2, host.Dialogs.Confirmations.Count);
        Assert.Equal(SettingsStrings.ResetTitle, host.Dialogs.Confirmations[1].Title);
        Assert.Equal(ThemePreference.System, host.Settings.Current.Theme);
        Assert.Equal(BeamSettings.DefaultHistoryMaxCount, host.Settings.Current.HistoryMaxCount);
        Assert.Equal(ThemePreference.System, vm.General.SelectedTheme?.Value);
        Assert.Equal(BeamSettings.DefaultHistoryMaxCount, vm.Saving.HistoryMaxCount);
        Assert.Equal("stored-key", host.Credentials.Secrets[CredentialNames.GatewayApiKey]);
        Assert.True(vm.Cloud.HasGatewayKey);
    }

    [AvaloniaFact]
    public async Task External_changes_are_shown()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        host.Settings.Update(s => s with { HistoryMaxCount = 77, Theme = ThemePreference.Light });

        Assert.Equal(77m, vm.Saving.HistoryMaxCount);
        Assert.Equal(ThemePreference.Light, vm.General.SelectedTheme?.Value);
    }

    [AvaloniaFact]
    public async Task Invalid_stored_settings_are_flagged_and_other_edits_explain_why_they_are_rejected()
    {
        await using var host = new SettingsTestHost(new BeamSettings { Privacy = new PrivacySettings { CrashReportEndpoint = "http://crash.example.com" } });
        using var vm = host.CreateViewModel();

        Assert.Equal(SettingsStrings.ErrorUrlNotHttps, vm.Privacy.EndpointError);

        vm.General.ShowNotifications = false;

        Assert.True(host.Settings.Current.ShowNotifications);
        Assert.True(vm.General.ShowNotifications);
        Assert.True(vm.General.HasSectionError);
        Assert.Contains(SettingsStrings.ErrorUrlNotHttps, vm.General.SectionError, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Show_section_selects_the_page_and_stops_recording()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();

        vm.Select(SettingsSection.Hotkeys);
        vm.Hotkeys.Rows[0].RecordCommand.Execute(null);
        Assert.True(vm.Hotkeys.IsRecording);

        vm.Select(SettingsSection.Cloud);

        Assert.Same(vm.Cloud, vm.SelectedSection?.Page);
        Assert.False(vm.Hotkeys.IsRecording);
        Assert.Equal(
            new[] { SettingsSection.General, SettingsSection.Hotkeys, SettingsSection.Saving, SettingsSection.Watermark, SettingsSection.Cloud, SettingsSection.Privacy },
            vm.Sections.Select(s => s.Section));
    }

    [AvaloniaFact]
    public async Task Dispose_stops_listening_to_settings_changes()
    {
        await using var host = new SettingsTestHost();
        var vm = host.CreateViewModel();

        vm.Dispose();
        host.Settings.Update(s => s with { HistoryMaxCount = 99 });

        Assert.Equal(BeamSettings.DefaultHistoryMaxCount, vm.Saving.HistoryMaxCount);
    }
}
