using System.Globalization;
using Avalonia.Input;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Infrastructure.Hotkeys;
using Beam.UI.Resources;
using Beam.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Beam.UI.ViewModels;

internal enum SettingsHotkeyState
{
    NotAssigned,
    Active,
    Unavailable,
    Invalid,
    Pending,
}

/// <summary>One configurable global shortcut (CAP-04) with its registration status and guidance.</summary>
internal sealed partial class SettingsHotkeyRowViewModel : ObservableObject
{
    private readonly SettingsHotkeysViewModel _owner;

    public SettingsHotkeyRowViewModel(HotkeyAction action, string label, SettingsHotkeysViewModel owner)
    {
        Action = action;
        Label = label;
        _owner = owner;
        RecordName = string.Format(CultureInfo.CurrentCulture, SettingsStrings.HotkeyRecordName, label);
        ClearName = string.Format(CultureInfo.CurrentCulture, SettingsStrings.HotkeyClearName, label);
        RetryName = string.Format(CultureInfo.CurrentCulture, SettingsStrings.HotkeyRetryName, label);
    }

    public HotkeyAction Action { get; }

    public string Label { get; }

    public string RecordName { get; }

    public string ClearName { get; }

    public string RetryName { get; }

    /// <summary>The stored gesture text, or null when no shortcut is assigned.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    public partial string? Gesture { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText), nameof(RecordButtonText), nameof(HasStatus), nameof(IsActive), nameof(HasProblem), nameof(CanRetry))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool IsRecording { get; set; }

    /// <summary>Modifiers held so far while recording, e.g. "Ctrl+Shift+…".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    public partial string? RecordingPreview { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(HasProblem), nameof(HasStatus), nameof(CanRetry))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial SettingsHotkeyState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus), nameof(IsActive), nameof(HasProblem), nameof(CanRetry))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial string? StatusText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGuidance))]
    public partial string? Guidance { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    public string DisplayText => IsRecording
        ? RecordingPreview ?? SettingsStrings.HotkeyPressKeys
        : Gesture ?? SettingsStrings.HotkeyNotAssigned;

    public string RecordButtonText => IsRecording ? Strings.Cancel : SettingsStrings.HotkeyRecord;

    public bool HasStatus => !IsRecording && !string.IsNullOrEmpty(StatusText);

    public bool IsActive => HasStatus && State == SettingsHotkeyState.Active;

    public bool HasProblem => HasStatus && State is SettingsHotkeyState.Unavailable or SettingsHotkeyState.Invalid or SettingsHotkeyState.Pending;

    /// <summary>Another app held the shortcut; offer to register it again once that app released it.</summary>
    public bool CanRetry => HasStatus && State == SettingsHotkeyState.Unavailable;

    public bool HasGuidance => !string.IsNullOrEmpty(Guidance);

    public bool HasError => !string.IsNullOrEmpty(Error);

    [RelayCommand]
    private void Record() => _owner.ToggleRecording(this);

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear() => _owner.Clear(this);

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private void Retry() => _owner.RetryUnavailable();

    private bool CanClear() => Gesture is not null || IsRecording;
}

/// <summary>
/// Global shortcut configuration (UX-03, CAP-04). Global hotkeys are suspended while a new gesture is recorded;
/// internal duplicates are rejected and OS-level conflicts are shown with actionable guidance.
/// </summary>
internal sealed partial class SettingsHotkeysViewModel : SettingsSectionViewModel, IDisposable
{
    private readonly HotkeyManager _hotkeys;
    private bool _suspended;
    private bool _disposed;

    public SettingsHotkeysViewModel(SettingsContext context, HotkeyManager hotkeys)
        : base(context, SettingsStrings.SectionHotkeys)
    {
        _hotkeys = hotkeys;
        Rows =
        [
            new(HotkeyAction.CaptureRegion, Strings.TrayCaptureRegion, this),
            new(HotkeyAction.CaptureWindow, Strings.TrayCaptureWindow, this),
            new(HotkeyAction.CaptureMonitor, Strings.TrayCaptureMonitor, this),
            new(HotkeyAction.CaptureFreeform, Strings.TrayCaptureFreeform, this),
            new(HotkeyAction.CaptureElement, Strings.TrayCaptureElement, this),
        ];
        _hotkeys.RegistrationChanged += OnRegistrationChanged;
        Load(context.Settings.Current);
    }

    public IReadOnlyList<SettingsHotkeyRowViewModel> Rows { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRecording))]
    public partial SettingsHotkeyRowViewModel? RecordingRow { get; private set; }

    public bool IsRecording => RecordingRow is not null;

    public void ToggleRecording(SettingsHotkeyRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (ReferenceEquals(RecordingRow, row))
        {
            CancelRecording();
            return;
        }

        StopRecording(resume: false);
        if (!_suspended)
        {
            // Release Beam's own hotkeys so the current shortcut can be pressed and recorded again.
            _hotkeys.Suspend();
            _suspended = true;
        }

        row.Error = null;
        row.RecordingPreview = null;
        row.IsRecording = true;
        RecordingRow = row;
    }

    /// <summary>Stop recording without changing the shortcut (Escape, focus loss, window closed).</summary>
    public void CancelRecording() => StopRecording(resume: true);

    /// <summary>Try again to register shortcuts that another app held; the status rows follow the new result.</summary>
    public void RetryUnavailable()
    {
        if (_disposed || _suspended)
        {
            return;
        }

        _hotkeys.RetryUnavailable();
    }

    public override void OnShown() => RetryUnavailable();

    public void Clear(SettingsHotkeyRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Assign(row, null);
    }

    /// <summary>
    /// Handle a key press while recording. Escape cancels, Backspace/Delete without modifiers remove the shortcut,
    /// modifier keys update the preview and any other supported key completes the gesture.
    /// Returns true when the key was consumed.
    /// </summary>
    public bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (RecordingRow is not { } row)
        {
            return false;
        }

        var mods = ToHotkeyModifiers(modifiers) | SettingsHotkeyKeyMap.ModifierFor(key);
        if (SettingsHotkeyKeyMap.IsModifierKey(key))
        {
            row.RecordingPreview = FormatModifiers(mods) + "…";
            return true;
        }

        if (mods == HotkeyModifiers.None && key == Key.Escape)
        {
            CancelRecording();
            return true;
        }

        if (mods == HotkeyModifiers.None && key is Key.Back or Key.Delete)
        {
            Assign(row, null);
            return true;
        }

        if (!SettingsHotkeyKeyMap.TryGetKeyName(key, out var name))
        {
            row.Error = SettingsStrings.HotkeyUnsupportedKey;
            return true;
        }

        if (!HotkeyGesture.TryParse(FormatModifiers(mods) + name, out var gesture))
        {
            row.Error = SettingsStrings.HotkeyNeedsModifier;
            return true;
        }

        Assign(row, gesture.ToString());
        return true;
    }

    /// <summary>
    /// Handle a key release while recording. Windows usually reports Print Screen only on release, so it completes
    /// the gesture here; releasing a modifier updates the preview. Returns true when the key was consumed.
    /// </summary>
    public bool HandleKeyUp(Key key, KeyModifiers modifiers)
    {
        if (RecordingRow is not { } row)
        {
            return false;
        }

        if (key == Key.Snapshot)
        {
            return HandleKey(key, modifiers);
        }

        if (SettingsHotkeyKeyMap.IsModifierKey(key))
        {
            var mods = ToHotkeyModifiers(modifiers) & ~SettingsHotkeyKeyMap.ModifierFor(key);
            row.RecordingPreview = mods == HotkeyModifiers.None ? null : FormatModifiers(mods) + "…";
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelRecording();
        _hotkeys.RegistrationChanged -= OnRegistrationChanged;
    }

    public override void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
        foreach (var row in Rows)
        {
            row.Error = errors.FirstOrDefault(e => IsRowError(e, row.Action)) is { } error ? DescribeRowError(error, row.Action) : null;
        }
    }

    protected override void OnLoad(BeamSettings settings)
    {
        foreach (var row in Rows)
        {
            var text = settings.Hotkeys.Get(row.Action);
            row.Gesture = string.IsNullOrWhiteSpace(text) ? null : HotkeyGesture.TryParse(text, out var g) ? g.ToString() : text;
            row.Error = null;
        }

        RefreshStatus();
    }

    internal void RefreshStatus()
    {
        var results = _hotkeys.Results;
        foreach (var row in Rows)
        {
            if (row.Gesture is null)
            {
                SetStatus(row, SettingsHotkeyState.NotAssigned, null, null);
                continue;
            }

            if (!HotkeyGesture.TryParse(row.Gesture, out var gesture))
            {
                SetStatus(row, SettingsHotkeyState.Invalid, SettingsStrings.HotkeyStatusInvalid, Strings.HotkeyInvalidGuidance);
                continue;
            }

            var result = results.FirstOrDefault(r => r.Action == row.Action && r.Gesture == gesture);
            switch (result?.Status)
            {
                case HotkeyRegistrationStatus.Registered:
                    SetStatus(row, SettingsHotkeyState.Active, SettingsStrings.HotkeyStatusActive, IsSnippingPrintScreen(gesture) ? Strings.HotkeyPrintScreenGuidance : null);
                    break;
                case HotkeyRegistrationStatus.Conflict:
                    SetStatus(row, SettingsHotkeyState.Unavailable, SettingsStrings.HotkeyStatusUnavailable, HotkeyManager.GuidanceFor(result));
                    break;
                case HotkeyRegistrationStatus.Invalid:
                    SetStatus(row, SettingsHotkeyState.Invalid, SettingsStrings.HotkeyStatusInvalid, HotkeyManager.GuidanceFor(result));
                    break;
                default:
                    SetStatus(row, SettingsHotkeyState.Pending, _suspended ? null : SettingsStrings.HotkeyStatusNotRegistered, null);
                    break;
            }
        }
    }

    private static void SetStatus(SettingsHotkeyRowViewModel row, SettingsHotkeyState state, string? text, string? guidance)
    {
        row.State = state;
        row.StatusText = text;
        row.Guidance = guidance;
    }

    /// <summary>Plain PrintScreen may still open Snipping Tool when Windows' Print Screen setting is on.</summary>
    private static bool IsSnippingPrintScreen(HotkeyGesture gesture) =>
        gesture.VirtualKey == HotkeyGesture.VkPrintScreen
        && gesture.Modifiers == HotkeyModifiers.None
        && Win32HotkeyService.IsPrintScreenReservedBySnipping() == true;

    private static HotkeyModifiers ToHotkeyModifiers(KeyModifiers modifiers)
    {
        var mods = HotkeyModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            mods |= HotkeyModifiers.Control;
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            mods |= HotkeyModifiers.Alt;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            mods |= HotkeyModifiers.Shift;
        }

        if (modifiers.HasFlag(KeyModifiers.Meta))
        {
            mods |= HotkeyModifiers.Windows;
        }

        return mods;
    }

    /// <summary>"Ctrl+Alt+" style prefix in the canonical <see cref="HotkeyGesture"/> order.</summary>
    private static string FormatModifiers(HotkeyModifiers mods)
    {
        var text = string.Empty;
        if (mods.HasFlag(HotkeyModifiers.Control))
        {
            text += "Ctrl+";
        }

        if (mods.HasFlag(HotkeyModifiers.Alt))
        {
            text += "Alt+";
        }

        if (mods.HasFlag(HotkeyModifiers.Shift))
        {
            text += "Shift+";
        }

        if (mods.HasFlag(HotkeyModifiers.Windows))
        {
            text += "Win+";
        }

        return text;
    }

    private static bool IsRowError(SettingsError error, HotkeyAction action) => error.Code switch
    {
        SettingsValidator.HotkeyInvalid => error.Detail == action.ToString(),
        SettingsValidator.HotkeyDuplicate => error.Detail?.Split('/').Contains(action.ToString()) == true,
        _ => false,
    };

    private void Assign(SettingsHotkeyRowViewModel row, string? gesture)
    {
        var error = Apply(s => s with { Hotkeys = s.Hotkeys.With(row.Action, gesture) }, e => IsRowError(e, row.Action));
        var duplicate = error is null ? null : FindDuplicateOwner(row, gesture);
        StopRecording(resume: false);
        if (error is null)
        {
            row.Gesture = gesture;
            row.Error = null;
        }
        else
        {
            row.Error = duplicate is null ? error : string.Format(CultureInfo.CurrentCulture, SettingsStrings.HotkeyDuplicate, duplicate.Label);
        }

        ResumeHotkeys();
        RefreshStatus();
    }

    private SettingsHotkeyRowViewModel? FindDuplicateOwner(SettingsHotkeyRowViewModel row, string? gesture)
    {
        if (gesture is null || !HotkeyGesture.TryParse(gesture, out var wanted))
        {
            return null;
        }

        return Rows.FirstOrDefault(r => !ReferenceEquals(r, row) && r.Gesture is not null && HotkeyGesture.TryParse(r.Gesture, out var other) && other == wanted);
    }

    private string DescribeRowError(SettingsError error, HotkeyAction action)
    {
        if (error.Code == SettingsValidator.HotkeyDuplicate && error.Detail?.Split('/') is { } pair)
        {
            var other = pair.FirstOrDefault(a => a != action.ToString());
            if (Rows.FirstOrDefault(r => r.Action.ToString() == other) is { } otherRow)
            {
                return string.Format(CultureInfo.CurrentCulture, SettingsStrings.HotkeyDuplicate, otherRow.Label);
            }
        }

        return SettingsErrorText.Describe(error);
    }

    private void StopRecording(bool resume)
    {
        if (RecordingRow is { } row)
        {
            row.IsRecording = false;
            row.RecordingPreview = null;
            RecordingRow = null;
        }

        if (resume)
        {
            ResumeHotkeys();
            RefreshStatus();
        }
    }

    private void ResumeHotkeys()
    {
        if (_suspended)
        {
            _suspended = false;
            _hotkeys.Resume();
        }
    }

    private void OnRegistrationChanged(object? sender, EventArgs e) => Context.Dispatch(() =>
    {
        if (!_disposed)
        {
            RefreshStatus();
        }
    });
}

/// <summary>Maps Avalonia keys to the key names understood by <see cref="HotkeyGesture"/>.</summary>
internal static class SettingsHotkeyKeyMap
{
    public static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    public static HotkeyModifiers ModifierFor(Key key) => key switch
    {
        Key.LeftCtrl or Key.RightCtrl => HotkeyModifiers.Control,
        Key.LeftAlt or Key.RightAlt => HotkeyModifiers.Alt,
        Key.LeftShift or Key.RightShift => HotkeyModifiers.Shift,
        Key.LWin or Key.RWin => HotkeyModifiers.Windows,
        _ => HotkeyModifiers.None,
    };

    public static bool TryGetKeyName(Key key, out string name)
    {
        name = key switch
        {
            Key.Snapshot => "PrintScreen",
            Key.Pause => "Pause",
            Key.Scroll => "ScrollLock",
            Key.Insert => "Insert",
            Key.Delete => "Delete",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Space => "Space",
            >= Key.A and <= Key.Z => ((char)('A' + (key - Key.A))).ToString(),
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(CultureInfo.InvariantCulture),
            >= Key.NumPad0 and <= Key.NumPad9 => "NumPad" + ((int)(key - Key.NumPad0)).ToString(CultureInfo.InvariantCulture),
            >= Key.F1 and <= Key.F24 => "F" + ((int)(key - Key.F1) + 1).ToString(CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
        return name.Length > 0;
    }
}
