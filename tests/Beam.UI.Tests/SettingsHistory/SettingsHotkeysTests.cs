using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.ViewModels;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>CAP-04 / UX-03: recording, clearing and validating global shortcuts with live registration status.</summary>
public sealed class SettingsHotkeysTests
{
    [AvaloniaFact]
    public async Task Rows_show_registration_status_and_conflict_guidance()
    {
        await using var host = new SettingsTestHost();
        host.Hotkeys.Statuses["Ctrl+PrintScreen"] = HotkeyRegistrationStatus.Conflict;
        host.HotkeyManager.Start();
        using var vm = host.CreateViewModel();

        var region = Row(vm, HotkeyAction.CaptureRegion);
        Assert.Equal("PrintScreen", region.DisplayText);
        Assert.Equal(SettingsHotkeyState.Active, region.State);
        Assert.Equal(SettingsStrings.HotkeyStatusActive, region.StatusText);

        var monitor = Row(vm, HotkeyAction.CaptureMonitor);
        Assert.Equal(SettingsHotkeyState.Unavailable, monitor.State);
        Assert.Equal(SettingsStrings.HotkeyStatusUnavailable, monitor.StatusText);
        Assert.Equal(Strings.HotkeyConflictGuidance, monitor.Guidance);
        Assert.True(monitor.HasProblem);

        var freeform = Row(vm, HotkeyAction.CaptureFreeform);
        Assert.Equal(SettingsHotkeyState.NotAssigned, freeform.State);
        Assert.Equal(SettingsStrings.HotkeyNotAssigned, freeform.DisplayText);
        Assert.False(freeform.HasStatus);
        Assert.False(freeform.ClearCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Registration_changes_refresh_the_status()
    {
        await using var host = new SettingsTestHost();
        host.HotkeyManager.Start();
        using var vm = host.CreateViewModel();
        var window = Row(vm, HotkeyAction.CaptureWindow);
        Assert.Equal(SettingsHotkeyState.Active, window.State);

        host.Hotkeys.Statuses["Alt+PrintScreen"] = HotkeyRegistrationStatus.Conflict;
        host.HotkeyManager.Resume();

        Assert.Equal(SettingsHotkeyState.Unavailable, window.State);
    }

    [AvaloniaFact]
    public async Task Recording_suspends_hotkeys_and_assigns_the_pressed_gesture()
    {
        await using var host = new SettingsTestHost();
        host.HotkeyManager.Start();
        using var vm = host.CreateViewModel();
        var row = Row(vm, HotkeyAction.CaptureFreeform);
        var unregistered = host.Hotkeys.UnregisterCalls;

        row.RecordCommand.Execute(null);

        Assert.True(row.IsRecording);
        Assert.True(vm.Hotkeys.IsRecording);
        Assert.Equal(unregistered + 1, host.Hotkeys.UnregisterCalls);
        Assert.Empty(host.Hotkeys.Registered);
        Assert.Equal(SettingsStrings.HotkeyPressKeys, row.DisplayText);
        Assert.Equal(Strings.Cancel, row.RecordButtonText);

        Assert.True(vm.Hotkeys.HandleKey(Key.LeftCtrl, KeyModifiers.Control));
        Assert.Equal("Ctrl+…", row.DisplayText);
        Assert.True(vm.Hotkeys.HandleKey(Key.LeftShift, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal("Ctrl+Shift+…", row.DisplayText);
        Assert.True(vm.Hotkeys.HandleKey(Key.F, KeyModifiers.Control | KeyModifiers.Shift));

        Assert.False(row.IsRecording);
        Assert.False(vm.Hotkeys.IsRecording);
        Assert.Equal("Ctrl+Shift+F", row.Gesture);
        Assert.Equal("Ctrl+Shift+F", host.Settings.Current.Hotkeys.CaptureFreeform);
        Assert.Contains(HotkeyAction.CaptureFreeform, host.Hotkeys.Registered.Keys);
        Assert.Equal(SettingsHotkeyState.Active, row.State);
        Assert.Null(row.Error);
    }

    [AvaloniaFact]
    public async Task Duplicate_gestures_are_rejected_naming_the_other_action()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var row = Row(vm, HotkeyAction.CaptureFreeform);

        row.RecordCommand.Execute(null);
        vm.Hotkeys.HandleKey(Key.Snapshot, KeyModifiers.Control);

        Assert.Equal(string.Format(CultureInfo.CurrentCulture, SettingsStrings.HotkeyDuplicate, Strings.TrayCaptureMonitor), row.Error);
        Assert.True(row.HasError);
        Assert.Null(row.Gesture);
        Assert.Null(host.Settings.Current.Hotkeys.CaptureFreeform);
        Assert.False(row.IsRecording);
    }

    [AvaloniaFact]
    public async Task Escape_cancels_recording_and_backspace_removes_the_shortcut()
    {
        await using var host = new SettingsTestHost();
        host.HotkeyManager.Start();
        using var vm = host.CreateViewModel();
        var region = Row(vm, HotkeyAction.CaptureRegion);

        region.RecordCommand.Execute(null);
        var registered = host.Hotkeys.RegisterCalls;
        Assert.True(vm.Hotkeys.HandleKey(Key.Escape, KeyModifiers.None));

        Assert.False(region.IsRecording);
        Assert.Equal("PrintScreen", region.Gesture);
        Assert.Equal("PrintScreen", host.Settings.Current.Hotkeys.CaptureRegion);
        Assert.True(host.Hotkeys.RegisterCalls > registered);

        region.RecordCommand.Execute(null);
        Assert.True(vm.Hotkeys.HandleKey(Key.Back, KeyModifiers.None));

        Assert.Null(region.Gesture);
        Assert.Null(host.Settings.Current.Hotkeys.CaptureRegion);
        Assert.Equal(SettingsHotkeyState.NotAssigned, region.State);
        Assert.DoesNotContain(HotkeyAction.CaptureRegion, host.Hotkeys.Registered.Keys);
    }

    [AvaloniaFact]
    public async Task Unusable_keys_show_an_error_and_keep_recording()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var row = Row(vm, HotkeyAction.CaptureElement);
        row.RecordCommand.Execute(null);

        vm.Hotkeys.HandleKey(Key.A, KeyModifiers.None);
        Assert.Equal(SettingsStrings.HotkeyNeedsModifier, row.Error);
        Assert.True(row.IsRecording);

        vm.Hotkeys.HandleKey(Key.OemComma, KeyModifiers.Control);
        Assert.Equal(SettingsStrings.HotkeyUnsupportedKey, row.Error);
        Assert.True(row.IsRecording);
        Assert.Null(host.Settings.Current.Hotkeys.CaptureElement);

        vm.Hotkeys.HandleKey(Key.F13, KeyModifiers.None);
        Assert.Equal("F13", host.Settings.Current.Hotkeys.CaptureElement);
        Assert.Null(row.Error);
    }

    [AvaloniaFact]
    public async Task Print_screen_completes_on_key_release_and_released_modifiers_update_the_preview()
    {
        await using var host = new SettingsTestHost(new BeamSettings { Hotkeys = new HotkeySettings { CaptureRegion = null } });
        using var vm = host.CreateViewModel();
        var row = Row(vm, HotkeyAction.CaptureFreeform);
        row.RecordCommand.Execute(null);

        vm.Hotkeys.HandleKey(Key.LeftCtrl, KeyModifiers.Control);
        vm.Hotkeys.HandleKey(Key.LeftShift, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.True(vm.Hotkeys.HandleKeyUp(Key.LeftShift, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal("Ctrl+…", row.DisplayText);

        Assert.True(vm.Hotkeys.HandleKeyUp(Key.Snapshot, KeyModifiers.Shift));

        Assert.Equal("Shift+PrintScreen", row.Gesture);
        Assert.Equal("Shift+PrintScreen", host.Settings.Current.Hotkeys.CaptureFreeform);
    }

    [AvaloniaFact]
    public async Task Clear_removes_an_assigned_shortcut()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var window = Row(vm, HotkeyAction.CaptureWindow);
        Assert.True(window.ClearCommand.CanExecute(null));

        window.ClearCommand.Execute(null);

        Assert.Null(window.Gesture);
        Assert.Null(host.Settings.Current.Hotkeys.CaptureWindow);
        Assert.False(window.ClearCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Switching_rows_keeps_hotkeys_suspended_until_recording_ends()
    {
        await using var host = new SettingsTestHost();
        host.HotkeyManager.Start();
        using var vm = host.CreateViewModel();
        var first = Row(vm, HotkeyAction.CaptureRegion);
        var second = Row(vm, HotkeyAction.CaptureWindow);
        var unregistered = host.Hotkeys.UnregisterCalls;

        first.RecordCommand.Execute(null);
        second.RecordCommand.Execute(null);

        Assert.False(first.IsRecording);
        Assert.True(second.IsRecording);
        Assert.Equal(unregistered + 1, host.Hotkeys.UnregisterCalls);
        Assert.Empty(host.Hotkeys.Registered);

        second.RecordCommand.Execute(null);

        Assert.False(vm.Hotkeys.IsRecording);
        Assert.NotEmpty(host.Hotkeys.Registered);
    }

    [AvaloniaFact]
    public async Task Disposing_while_recording_resumes_hotkeys()
    {
        await using var host = new SettingsTestHost();
        host.HotkeyManager.Start();
        var vm = host.CreateViewModel();
        Row(vm, HotkeyAction.CaptureRegion).RecordCommand.Execute(null);
        Assert.Empty(host.Hotkeys.Registered);

        vm.Dispose();

        Assert.NotEmpty(host.Hotkeys.Registered);
    }

    private static SettingsHotkeyRowViewModel Row(SettingsViewModel vm, HotkeyAction action) => vm.Hotkeys.Rows.Single(r => r.Action == action);
}
