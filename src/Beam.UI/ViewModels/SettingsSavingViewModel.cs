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

    public override void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
        SaveFolderError = errors.FirstOrDefault(e => e.Code == SettingsValidator.SaveFolderInvalid) is { } error ? SettingsErrorText.Describe(error) : null;
    }

    protected override void OnLoad(BeamSettings settings)
    {
        SaveFolder = settings.SaveFolder;
        SaveFolderError = null;
        HistoryMaxCount = settings.HistoryMaxCount;
    }

    partial void OnSaveFolderChanged(string value)
    {
        if (IsLoading)
        {
            return;
        }

        var folder = value?.Trim() ?? string.Empty;
        SaveFolderError = Apply(s => s with { SaveFolder = folder }, e => e.Code == SettingsValidator.SaveFolderInvalid);
        OnPropertyChanged(nameof(EffectiveSaveFolder));
    }

    partial void OnHistoryMaxCountChanged(decimal? value)
    {
        if (IsLoading || value is not { } count)
        {
            return;
        }

        var clamped = (int)Math.Clamp(Math.Round(count), BeamSettings.MinHistoryMaxCount, BeamSettings.MaxHistoryMaxCount);
        ApplyOrRevert(s => s with { HistoryMaxCount = clamped });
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
