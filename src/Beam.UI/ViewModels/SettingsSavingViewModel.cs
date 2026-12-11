using System.Globalization;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Beam.UI.ViewModels;

/// <summary>Saving and history settings (EXP-02, HIS-01, HIS-02).</summary>
internal sealed partial class SettingsSavingViewModel : SettingsSectionViewModel
{
    private readonly IFileLauncher _files;
    private readonly IAppPaths _paths;
    private readonly IWindowManager _windows;
    private readonly ILogger _logger;
    private bool _restoringHistoryMaxCount;

    public SettingsSavingViewModel(SettingsContext context, IFileLauncher files, IAppPaths paths, IWindowManager windows, ILogger logger)
        : base(context, SettingsStrings.SectionSaving)
    {
        _files = files;
        _paths = paths;
        _windows = windows;
        _logger = logger;
        Load(context.Settings.Current);
    }

    public string DefaultSaveFolder => _paths.DefaultSaveFolder;

    public decimal MinHistoryCount => BeamSettings.MinHistoryMaxCount;

    public decimal MaxHistoryCount => BeamSettings.MaxHistoryMaxCount;

    public string HistoryHint { get; } = string.Format(
        CultureInfo.CurrentCulture,
        SettingsStrings.HistoryLimitHint,
        BeamSettings.MinHistoryMaxCount,
        BeamSettings.MaxHistoryMaxCount,
        BeamSettings.HistoryRetentionDays);

    [ObservableProperty]
    public partial string SaveFolder { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSaveFolderError))]
    public partial string? SaveFolderError { get; set; }

    public bool HasSaveFolderError => !string.IsNullOrEmpty(SaveFolderError);

    [ObservableProperty]
    public partial decimal? HistoryMaxCount { get; set; }

    /// <summary>Shown while the history limit box holds an empty, non-numeric or out-of-range value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistoryMaxCountError))]
    public partial string? HistoryMaxCountError { get; set; }

    public bool HasHistoryMaxCountError => !string.IsNullOrEmpty(HistoryMaxCountError);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActionError))]
    public partial string? ActionError { get; set; }

    public bool HasActionError => !string.IsNullOrEmpty(ActionError);

    /// <summary>The folder screenshots are saved to (the default when none is configured).</summary>
    public string EffectiveSaveFolder => string.IsNullOrWhiteSpace(Current.SaveFolder) ? _paths.DefaultSaveFolder : Current.SaveFolder;

    /// <summary>Set the save folder chosen with the folder picker.</summary>
    public void SetPickedFolder(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        SaveFolder = path;
    }

    /// <summary>Validate what is being typed in the history limit box; text that is not a valid limit is never applied.</summary>
    public void ValidateHistoryMaxCountInput(string? text)
    {
        var valid = decimal.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out var count) && IsValidHistoryMaxCount(count);
        HistoryMaxCountError = valid ? null : HistoryRangeError;
    }

    /// <summary>Show the limit that is in effect again once editing ends, for example after the box was cleared.</summary>
    public void CommitHistoryMaxCount()
    {
        HistoryMaxCountError = null;
        if (HistoryMaxCount == Current.HistoryMaxCount)
        {
            return;
        }

        _restoringHistoryMaxCount = true;
        try
        {
            HistoryMaxCount = Current.HistoryMaxCount;
        }
        finally
        {
            _restoringHistoryMaxCount = false;
        }
    }

    public override void OnShown() => CommitHistoryMaxCount();

    public override void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
        SaveFolderError = errors.FirstOrDefault(IsSaveFolderError) is { } error ? SettingsErrorText.Describe(error) : null;
    }

    protected override void OnLoad(BeamSettings settings)
    {
        SaveFolder = settings.SaveFolder;
        SaveFolderError = null;
        HistoryMaxCount = settings.HistoryMaxCount;
        HistoryMaxCountError = null;
    }

    private static string HistoryRangeError => string.Format(
        CultureInfo.CurrentCulture,
        SettingsStrings.ErrorHistoryLimitRange,
        BeamSettings.MinHistoryMaxCount,
        BeamSettings.MaxHistoryMaxCount);

    private static bool IsSaveFolderError(SettingsError error) =>
        error.Code is SettingsValidator.SaveFolderInvalid or SettingsValidator.SaveFolderInvalidCharacters;

    private static bool IsValidHistoryMaxCount(decimal count) =>
        count == decimal.Truncate(count) && count >= BeamSettings.MinHistoryMaxCount && count <= BeamSettings.MaxHistoryMaxCount;

    partial void OnSaveFolderChanged(string value)
    {
        if (IsLoading)
        {
            return;
        }

        var folder = value?.Trim() ?? string.Empty;
        SaveFolderError = Apply(s => s with { SaveFolder = folder }, IsSaveFolderError);
        OnPropertyChanged(nameof(EffectiveSaveFolder));
    }

    partial void OnHistoryMaxCountChanged(decimal? value)
    {
        if (IsLoading || _restoringHistoryMaxCount)
        {
            return;
        }

        if (value is not { } count || !IsValidHistoryMaxCount(count))
        {
            HistoryMaxCountError = HistoryRangeError;
            return;
        }

        HistoryMaxCountError = null;
        ApplyOrRevert(s => s with { HistoryMaxCount = (int)count });
    }

    [RelayCommand]
    private async Task OpenSaveFolderAsync()
    {
        var folder = EffectiveSaveFolder;
        try
        {
            // OpenFolder creates a missing folder first; keep that disk work off the UI thread.
            await Task.Run(() => _files.OpenFolder(folder));
            ActionError = null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Opening the save folder failed");
            ActionError = SettingsStrings.OpenFolderFailed;
        }
    }

    [RelayCommand]
    private void OpenHistory() => _windows.ShowHistory();
}
