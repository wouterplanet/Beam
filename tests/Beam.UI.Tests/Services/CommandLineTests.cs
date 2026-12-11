using Beam.Core.Capture;
using Beam.UI.Services;

namespace Beam.UI.Tests.Services;

public sealed class CommandLineTests
{
    [Fact]
    public void Empty_arguments_have_no_action()
    {
        var result = CommandLine.Parse([]);

        Assert.Equal(CommandLine.Empty, result);
    }

    [Theory]
    [InlineData("region", CaptureMode.Region)]
    [InlineData("WINDOW", CaptureMode.Window)]
    [InlineData("monitor", CaptureMode.Monitor)]
    [InlineData("freeform", CaptureMode.Freeform)]
    [InlineData("element", CaptureMode.Element)]
    public void Capture_accepts_every_mode_case_insensitively(string mode, CaptureMode expected)
    {
        var result = CommandLine.Parse(["--capture", mode]);

        Assert.Equal(StartupAction.Capture, result.Action);
        Assert.Equal(expected, result.Mode);
    }

    [Fact]
    public void Capture_without_mode_defaults_to_region_and_does_not_consume_the_next_switch()
    {
        var result = CommandLine.Parse(["--capture", "--background"]);

        Assert.Equal(StartupAction.Capture, result.Action);
        Assert.Equal(CaptureMode.Region, result.Mode);
        Assert.True(result.Background);
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("5", 5)]
    [InlineData("10", 10)]
    [InlineData("4", 0)]
    [InlineData("-3", 0)]
    [InlineData("abc", 0)]
    public void Delay_accepts_only_supported_values(string value, int expected)
    {
        var result = CommandLine.Parse(["--capture", "window", "--delay", value]);

        Assert.Equal(expected, result.DelaySeconds);
        Assert.Equal(CaptureMode.Window, result.Mode);
    }

    [Theory]
    [InlineData("hotkeys", nameof(SettingsSection.Hotkeys))]
    [InlineData("Cloud", nameof(SettingsSection.Cloud))]
    [InlineData("privacy", nameof(SettingsSection.Privacy))]
    [InlineData("bogus", nameof(SettingsSection.General))]
    public void Settings_section_is_parsed(string section, string expected)
    {
        var result = CommandLine.Parse(["--settings", section]);

        Assert.Equal(StartupAction.Settings, result.Action);
        Assert.Equal(Enum.Parse<SettingsSection>(expected), result.Section);
    }

    [Theory]
    [InlineData("--history", nameof(StartupAction.History))]
    [InlineData("--about", nameof(StartupAction.About))]
    [InlineData("--exit", nameof(StartupAction.Exit))]
    [InlineData("/capture", nameof(StartupAction.Capture))]
    public void Simple_actions_are_recognized(string arg, string expected)
    {
        Assert.Equal(Enum.Parse<StartupAction>(expected), CommandLine.Parse([arg]).Action);
    }

    [Fact]
    public void Numeric_enum_values_are_not_accepted_as_modes()
    {
        var result = CommandLine.Parse(["--capture", "42"]);

        Assert.Equal(CaptureMode.Region, result.Mode);
    }

    [Fact]
    public void Uninstall_cleanup_and_unknown_arguments()
    {
        var result = CommandLine.Parse(["--unknown", "--uninstall-cleanup"]);

        Assert.True(result.UninstallCleanup);
        Assert.Equal(StartupAction.None, result.Action);
    }
}
