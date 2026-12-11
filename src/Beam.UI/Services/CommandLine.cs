using Beam.Core.Capture;

namespace Beam.UI.Services;

internal enum StartupAction
{
    None,
    Capture,
    Settings,
    History,
    About,
    Exit,
}

/// <summary>
/// Parsed command line. Supported: <c>--capture [region|window|monitor|freeform|element] [--delay N]</c>,
/// <c>--settings [section]</c>, <c>--history</c>, <c>--about</c>, <c>--background</c>, <c>--exit</c>
/// and <c>--uninstall-cleanup</c> (installer only).
/// </summary>
internal sealed record CommandLine(StartupAction Action, CaptureMode Mode, int DelaySeconds, SettingsSection Section, bool Background, bool UninstallCleanup)
{
    public static CommandLine Empty { get; } = new(StartupAction.None, CaptureMode.Region, 0, SettingsSection.General, false, false);

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var result = Empty;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i].Trim().ToLowerInvariant();
            var next = i + 1 < args.Count ? args[i + 1].Trim() : null;
            switch (arg)
            {
                case "--capture" or "/capture":
                    result = result with { Action = StartupAction.Capture };
                    if (next is not null && Enum.TryParse<CaptureMode>(next, ignoreCase: true, out var mode) && Enum.IsDefined(mode))
                    {
                        result = result with { Mode = mode };
                        i++;
                    }

                    break;
                case "--delay":
                    if (next is not null && int.TryParse(next, out var seconds) && CaptureDelays.IsValid(seconds))
                    {
                        result = result with { DelaySeconds = seconds };
                        i++;
                    }

                    break;
                case "--settings":
                    result = result with { Action = StartupAction.Settings };
                    if (next is not null && Enum.TryParse<SettingsSection>(next, ignoreCase: true, out var section) && Enum.IsDefined(section))
                    {
                        result = result with { Section = section };
                        i++;
                    }

                    break;
                case "--history":
                    result = result with { Action = StartupAction.History };
                    break;
                case "--about":
                    result = result with { Action = StartupAction.About };
                    break;
                case "--exit":
                    result = result with { Action = StartupAction.Exit };
                    break;
                case "--background":
                    result = result with { Background = true };
                    break;
                case "--uninstall-cleanup":
                    result = result with { UninstallCleanup = true };
                    break;
            }
        }

        return result;
    }
}
