using System.Globalization;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.Services;
using Beam.UI.ViewModels;
using Beam.UI.Views;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>UX-03 settings window plumbing: section navigation, page templates in both themes, shortcut recording, inline validation and accessible names.</summary>
public sealed class SettingsWindowTests
{
    private static string HistoryLimitError => string.Format(
        CultureInfo.CurrentCulture,
        SettingsStrings.ErrorHistoryLimitRange,
        BeamSettings.MinHistoryMaxCount,
        BeamSettings.MaxHistoryMaxCount);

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

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("abc")]
    public async Task Invalid_history_limit_text_shows_an_error_and_the_box_returns_to_the_limit_in_effect(string typed)
    {
        await using var host = new SettingsTestHost(new BeamSettings { HistoryMaxCount = 42 });
        using var vm = host.CreateViewModel();
        var window = new SettingsWindow(vm);
        window.Show();
        try
        {
            ShowSection(window, SettingsSection.Saving);
            var limit = window.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "HistoryLimit");
            var box = TemplatePart<TextBox>(limit, "PART_TextBox");
            var panel = Assert.IsAssignableFrom<Panel>(limit.Parent);
            var error = Assert.IsType<TextBlock>(panel.Children[panel.Children.IndexOf(limit) + 1]);
            Assert.False(error.IsVisible);

            box.Focus();
            box.Text = typed;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(HistoryLimitError, vm.Saving.HistoryMaxCountError);
            Assert.True(error.IsVisible);
            Assert.Equal(42, host.Settings.Current.HistoryMaxCount);

            window.GetVisualDescendants().OfType<TextBox>().First(t => !limit.IsVisualAncestorOf(t)).Focus();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(42m, limit.Value);
            Assert.Equal("42", box.Text);
            Assert.Null(vm.Saving.HistoryMaxCountError);
            Assert.False(error.IsVisible);
            Assert.Equal(42, host.Settings.Current.HistoryMaxCount);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Secret_fields_are_masked_and_do_not_expose_their_text_to_assistive_technology()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var window = new SettingsWindow(vm);
        window.Show();
        try
        {
            ShowSection(window, SettingsSection.Cloud);
            var secrets = window.GetVisualDescendants().OfType<SettingsSecretTextBox>().ToList();
            Assert.Equal(
                new[] { SettingsStrings.CloudR2SecretAccessKey, SettingsStrings.CloudGatewayApiKey },
                secrets.Select(AutomationProperties.GetName));

            foreach (var secret in secrets)
            {
                Assert.NotEqual('\0', secret.PasswordChar);
                Assert.False(secret.RevealPassword);
                secret.Text = "s3cr3t-value";
                var peer = ControlAutomationPeer.CreatePeerForElement(secret);
                Assert.Equal(AutomationControlType.Edit, peer.GetAutomationControlType());
                Assert.DoesNotContain("s3cr3t", peer.GetProvider<IValueProvider>()?.Value ?? string.Empty, StringComparison.Ordinal);
            }

            Assert.Equal("s3cr3t-value", vm.Cloud.R2SecretInput);
            Assert.Equal("s3cr3t-value", vm.Cloud.GatewayKeyInput);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Number_boxes_spinner_buttons_swatches_and_slider_thumb_have_accessible_names()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        var window = new SettingsWindow(vm);
        window.Show();
        try
        {
            ShowSection(window, SettingsSection.Saving);
            var limit = window.GetVisualDescendants().OfType<NumericUpDown>().Single();
            Assert.Equal(SettingsStrings.HistoryMaxCountLabel, NameOf(TemplatePart<TextBox>(limit, "PART_TextBox")));
            Assert.Equal(SettingsStrings.NumberIncrease, NameOf(TemplatePart<RepeatButton>(limit, "PART_IncreaseButton")));
            Assert.Equal(SettingsStrings.NumberDecrease, NameOf(TemplatePart<RepeatButton>(limit, "PART_DecreaseButton")));

            ShowSection(window, SettingsSection.Watermark);
            var fontSize = window.GetVisualDescendants().OfType<NumericUpDown>().Single();
            Assert.Equal(SettingsStrings.WatermarkFontSizeLabel, NameOf(TemplatePart<TextBox>(fontSize, "PART_TextBox")));
            var slider = window.GetVisualDescendants().OfType<Slider>().Single();
            Assert.Equal(SettingsStrings.WatermarkOpacityLabel, NameOf(slider.GetVisualDescendants().OfType<Thumb>().Single()));
            var swatches = window.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.ItemsSource == vm.Watermark.Swatches);
            Assert.Equal(SettingsStrings.WatermarkSwatchesName, NameOf(swatches));
            Assert.All(swatches.GetVisualDescendants().OfType<Button>(), b => Assert.False(string.IsNullOrEmpty(NameOf(b))));
        }
        finally
        {
            window.Close();
        }
    }

    private static void ShowSection(SettingsWindow window, SettingsSection section)
    {
        window.ShowSection(section);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T TemplatePart<T>(Control owner, string name)
        where T : Control =>
        owner.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static string? NameOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();
}
