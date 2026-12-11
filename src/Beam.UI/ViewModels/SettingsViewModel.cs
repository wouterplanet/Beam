using Avalonia.Controls;
using Beam.Core.Cloud;
using Beam.Core.Diagnostics;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Beam.UI.ViewModels;

/// <summary>An entry of the settings navigation list.</summary>
internal sealed record SettingsNavItem(SettingsSection Section, string Title, SettingsSectionViewModel Page)
{
    public override string ToString() => Title;
}

/// <summary>
/// Settings window (UX-03). Every change is validated and applied immediately through <see cref="SettingsService"/>;
/// invalid input keeps the last valid value and shows an inline error.
/// </summary>
internal sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly SettingsContext _context;
    private readonly IDialogService _dialogs;
    private readonly ILogger<SettingsViewModel> _logger;
    private bool _disposed;

    public SettingsViewModel(
        SettingsService settings,
        ICredentialStore credentials,
        CloudShareService cloud,
        HotkeyManager hotkeys,
        IDesktopShortcutService shortcut,
        IDialogService dialogs,
        IWindowManager windows,
        IFileLauncher files,
        IAppPaths paths,
        CrashHandler crashHandler,
        ICrashReportStore crashReports,
        ILogger<SettingsViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _context = new SettingsContext(settings);
        _dialogs = dialogs;
        _logger = logger;

        General = new SettingsGeneralViewModel(_context, shortcut, windows, logger);
        Hotkeys = new SettingsHotkeysViewModel(_context, hotkeys);
        Saving = new SettingsSavingViewModel(_context, files, paths, windows, logger);
        Watermark = new SettingsWatermarkViewModel(_context);
        Cloud = new SettingsCloudViewModel(_context, credentials, cloud, logger);
        Privacy = new SettingsPrivacyViewModel(_context, crashHandler, crashReports, files, paths, logger);
        Sections =
        [
            new(SettingsSection.General, SettingsStrings.SectionGeneral, General),
            new(SettingsSection.Hotkeys, SettingsStrings.SectionHotkeys, Hotkeys),
            new(SettingsSection.Saving, SettingsStrings.SectionSaving, Saving),
            new(SettingsSection.Watermark, SettingsStrings.SectionWatermark, Watermark),
            new(SettingsSection.Cloud, SettingsStrings.SectionCloud, Cloud),
            new(SettingsSection.Privacy, SettingsStrings.SectionPrivacy, Privacy),
        ];
        SelectedSection = Sections[0];

        ShowStoredErrors();
        settings.Changed += OnSettingsChanged;
    }

    public SettingsGeneralViewModel General { get; }

    public SettingsHotkeysViewModel Hotkeys { get; }

    public SettingsSavingViewModel Saving { get; }

    public SettingsWatermarkViewModel Watermark { get; }

    public SettingsCloudViewModel Cloud { get; }

    public SettingsPrivacyViewModel Privacy { get; }

    public IReadOnlyList<SettingsNavItem> Sections { get; }

    [ObservableProperty]
    public partial SettingsNavItem? SelectedSection { get; set; }

    /// <summary>Owner for confirmation dialogs; set by the window.</summary>
    public Window? DialogOwner { get; set; }

    public void Select(SettingsSection section) =>
        SelectedSection = Sections.FirstOrDefault(s => s.Section == section) ?? Sections[0];

    /// <summary>Called when the window is shown or re-activated: refresh state that can change outside Beam.</summary>
    public async Task RefreshExternalStateAsync()
    {
        General.RefreshShortcutState();
        Hotkeys.RetryUnavailable();
        await Privacy.RefreshPendingAsync();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _context.Settings.Changed -= OnSettingsChanged;
        Hotkeys.Dispose();
        Cloud.Dispose();
        _ = FlushAsync();
    }

    partial void OnSelectedSectionChanged(SettingsNavItem? value)
    {
        Hotkeys.CancelRecording();
        value?.Page.OnShown();
    }

    [RelayCommand]
    private async Task ResetToDefaultsAsync()
    {
        Hotkeys.CancelRecording();
        var confirmed = await _dialogs.ConfirmAsync(SettingsStrings.ResetTitle, SettingsStrings.ResetMessage, SettingsStrings.ResetConfirm, Strings.Cancel, DialogOwner);
        if (!confirmed || _disposed)
        {
            return;
        }

        _context.Apply(_ => new BeamSettings());
        ReloadAll();
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        // Our own edits are already shown; reloading would overwrite what the user is typing.
        if (_context.IsApplyingOnCurrentThread)
        {
            return;
        }

        _context.Dispatch(() =>
        {
            if (!_disposed)
            {
                ReloadAll();
            }
        });
    }

    private void ReloadAll()
    {
        var current = _context.Settings.Current;
        foreach (var section in Sections)
        {
            section.Page.Load(current);
        }

        ShowStoredErrors();
    }

    private void ShowStoredErrors()
    {
        var errors = SettingsValidator.Validate(_context.Settings.Current).Errors;
        if (errors.Count == 0)
        {
            return;
        }

        foreach (var section in Sections)
        {
            section.Page.ShowErrors(errors);
        }
    }

    private async Task FlushAsync()
    {
        try
        {
            await _context.Settings.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Saving settings on close failed");
        }
    }
}
