using System.Globalization;
using Avalonia.Threading;
using Beam.Core.Settings;
using Beam.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Beam.UI.ViewModels;

/// <summary>An option shown in a settings drop-down; the label is what the ComboBox displays.</summary>
internal sealed record SettingsChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Shared settings access for the settings sections. Remembers which thread is applying a change so the window
/// can ignore its own change notifications (and keep what the user is typing) while still reloading after
/// external changes such as "Reset to defaults".
/// </summary>
internal sealed class SettingsContext
{
    private int _applyingThread;

    public SettingsContext(SettingsService settings, Action<Action>? dispatch = null)
    {
        Settings = settings;
        Dispatch = dispatch ?? RunOnUiThread;
    }

    public SettingsService Settings { get; }

    /// <summary>Runs an action on the UI thread (inline when already there).</summary>
    public Action<Action> Dispatch { get; }

    public bool IsApplyingOnCurrentThread => Volatile.Read(ref _applyingThread) == Environment.CurrentManagedThreadId;

    public IReadOnlyList<SettingsError> Apply(Func<BeamSettings, BeamSettings> change)
    {
        var previous = Interlocked.Exchange(ref _applyingThread, Environment.CurrentManagedThreadId);
        try
        {
            return Settings.Update(change);
        }
        finally
        {
            Volatile.Write(ref _applyingThread, previous);
        }
    }

    private static void RunOnUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }
}

/// <summary>
/// Base for one settings page (UX-03). Changes auto-apply through <see cref="SettingsService.Update"/>; rejected
/// values keep the last valid setting and surface an inline error for the edited field.
/// </summary>
internal abstract partial class SettingsSectionViewModel : ObservableObject
{
    private bool _loading;

    protected SettingsSectionViewModel(SettingsContext context, string title)
    {
        Context = context;
        Title = title;
    }

    public string Title { get; }

    /// <summary>Error that does not belong to a single field (for example another setting is invalid).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSectionError))]
    public partial string? SectionError { get; set; }

    public bool HasSectionError => !string.IsNullOrEmpty(SectionError);

    protected SettingsContext Context { get; }

    protected BeamSettings Current => Context.Settings.Current;

    protected bool IsLoading => _loading;

    /// <summary>Refresh every field from <paramref name="settings"/> without writing anything back.</summary>
    public void Load(BeamSettings settings)
    {
        _loading = true;
        try
        {
            SectionError = null;
            OnLoad(settings);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Show validation errors of the stored settings (for example a hand-edited settings file).</summary>
    public virtual void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
    }

    /// <summary>Called when the page is selected, to refresh state that may be stale since it was last shown.</summary>
    public virtual void OnShown()
    {
    }

    protected abstract void OnLoad(BeamSettings settings);

    /// <summary>
    /// Apply a change and return the error text for the edited field, or null when the change was applied.
    /// Without a field predicate (toggles and drop-downs) the error is also reported as <see cref="SectionError"/>.
    /// </summary>
    protected string? Apply(Func<BeamSettings, BeamSettings> change, Func<SettingsError, bool>? isFieldError = null)
    {
        if (_loading)
        {
            return null;
        }

        var errors = Context.Apply(change);
        if (errors.Count == 0)
        {
            SectionError = null;
            return null;
        }

        var own = isFieldError is null ? null : errors.FirstOrDefault(isFieldError);
        if (own is not null)
        {
            return SettingsErrorText.Describe(own);
        }

        var message = string.Format(CultureInfo.CurrentCulture, SettingsStrings.ErrorOtherSettingInvalid, SettingsErrorText.Describe(errors[0]));
        if (isFieldError is null)
        {
            SectionError = message;
        }

        return message;
    }

    /// <summary>Apply a change to a non-text field; when rejected, the field reverts to the stored value.</summary>
    protected void ApplyOrRevert(Func<BeamSettings, BeamSettings> change)
    {
        if (_loading)
        {
            return;
        }

        if (Apply(change) is not null)
        {
            var error = SectionError;
            Load(Current);
            SectionError = error;
        }
    }
}

internal static class SettingsErrorText
{
    public static string Describe(SettingsError error) => error.Code switch
    {
        SettingsValidator.HotkeyInvalid => SettingsStrings.ErrorHotkeyInvalid,
        SettingsValidator.HotkeyDuplicate => SettingsStrings.ErrorHotkeyDuplicate,
        SettingsValidator.UrlNotHttps => SettingsStrings.ErrorUrlNotHttps,
        SettingsValidator.SaveFolderInvalid => SettingsStrings.ErrorSaveFolderInvalid,
        SettingsValidator.SaveFolderInvalidCharacters => SettingsStrings.ErrorSaveFolderInvalidCharacters,
        SettingsValidator.WatermarkColorInvalid => SettingsStrings.ErrorWatermarkColorInvalid,
        _ => SettingsStrings.ErrorUnknown,
    };

    public static bool IsUrlError(SettingsError error, string url) =>
        error.Code == SettingsValidator.UrlNotHttps && string.Equals(error.Detail?.Trim(), url.Trim(), StringComparison.Ordinal);
}
