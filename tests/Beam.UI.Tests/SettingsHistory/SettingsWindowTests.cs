using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beam.Core.Settings;
using Beam.UI.Services;
using Beam.UI.ViewModels;
using Beam.UI.Views;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>UX-03 settings window plumbing: section navigation, page templates in both themes and shortcut recording.</summary>
public sealed class SettingsWindowTests
{
    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public async Task Every_section_shows_its_page(string theme)
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var window = new SettingsWindow(vm) { RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light };
        window.Show();
        try
        {
            var expected = new Dictionary<SettingsSection, Type>
            {
                [SettingsSection.General] = typeof(SettingsGeneralView),
                [SettingsSection.Hotkeys] = typeof(SettingsHotkeysView),
                [SettingsSection.Saving] = typeof(SettingsSavingView),
                [SettingsSection.Watermark] = typeof(SettingsWatermarkView),
                [SettingsSection.Cloud] = typeof(SettingsCloudView),
                [SettingsSection.Privacy] = typeof(SettingsPrivacyView),
            };

            foreach (var (section, viewType) in expected)
            {
                window.ShowSection(section);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var navigation = window.FindControl<ListBox>("Navigation");
                Assert.Equal(section, Assert.IsType<SettingsNavItem>(navigation?.SelectedItem).Section);
                Assert.Contains(window.GetVisualDescendants(), v => v.GetType() == viewType);
                Assert.NotNull(window.CaptureRenderedFrame());
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Clicking_a_navigation_item_selects_the_section()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var window = new SettingsWindow(vm);
        window.Show();
        try
        {
            var navigation = window.FindControl<ListBox>("Navigation");
            Assert.NotNull(navigation);
            navigation.SelectedIndex = 4;

            Assert.Same(vm.Cloud, vm.SelectedSection?.Page);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Pressing_keys_while_recording_assigns_the_shortcut()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var window = new SettingsWindow(vm);
        window.Show();
        try
        {
            window.ShowSection(SettingsSection.Hotkeys);
            Dispatcher.UIThread.RunJobs();
            var row = vm.Hotkeys.Rows.Single(r => r.Action == HotkeyAction.CaptureFreeform);
            row.RecordCommand.Execute(null);

            window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, null);
            window.KeyPress(Key.LeftAlt, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
            Assert.Equal("Ctrl+Alt+…", row.DisplayText);
            window.KeyPress(Key.G, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.G, "g");
            window.KeyRelease(Key.G, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.G, "g");

            Assert.False(vm.Hotkeys.IsRecording);
            Assert.Equal("Ctrl+Alt+G", host.Settings.Current.Hotkeys.CaptureFreeform);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Closing_the_window_while_recording_restores_the_hotkeys()
    {
        await using var host = new SettingsTestHost();
        host.HotkeyManager.Start();
        using var vm = host.CreateViewModel();
        var window = new SettingsWindow(vm);
        window.Show();
        vm.Hotkeys.Rows[0].RecordCommand.Execute(null);
        Assert.Empty(host.Hotkeys.Registered);

        window.Close();

        Assert.False(vm.Hotkeys.IsRecording);
        Assert.NotEmpty(host.Hotkeys.Registered);
        Assert.Null(vm.DialogOwner);
    }
}
