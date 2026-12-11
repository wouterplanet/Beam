using System.Reflection;
using Beam.Core.Updates;

namespace Beam.UI.Services;

/// <summary>Product identity shown in About (UX-05) and used for update checks.</summary>
internal static class AppInfo
{
    public const string ProductName = "Beam";
    public const string Publisher = "Wouter Planet";
    public const string RepositoryUrl = "https://github.com/wouterplanet/Beam";

    public static string Version { get; } = ReadVersion();

    public static SemVersion SemanticVersion { get; } = SemVersion.TryParse(Version, out var v) ? v : new SemVersion(0, 0, 0, "dev");

    public static string Copyright { get; } = $"Copyright © {Publisher}";

    public static Uri Website { get; } = new(RepositoryUrl);

    public static Uri ReleasesPage { get; } = new(RepositoryUrl + "/releases");

    private static string ReadVersion()
    {
        var info = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

        // Strip SourceLink build metadata ("+<commit>").
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus > 0 ? info[..plus] : info;
    }
}
