using Beam.Core.Platform;

namespace Beam.Infrastructure.Storage;

/// <summary>
/// Data locations (docs/adr/0005-storage-settings-history.md):
/// installed builds (an "installed.marker" file beside the EXE) keep settings in %AppData%\Beam;
/// portable builds keep settings beside the EXE and fall back to %AppData%\Beam when that folder is not writable.
/// History, logs, crash reports and temporary files always live in %LocalAppData%\Beam.
/// The BEAM_PROFILE_ROOT environment variable redirects every location (isolated testing only).
/// </summary>
public sealed class AppPaths : IAppPaths
{
    public const string InstalledMarkerFile = "installed.marker";
    public const string PortableSettingsFile = "Beam.settings.json";
    public const string ProfileRootVariable = "BEAM_PROFILE_ROOT";

    public AppPaths()
        : this(AppContext.BaseDirectory, Environment.GetEnvironmentVariable(ProfileRootVariable))
    {
    }

    public AppPaths(string executableDirectory, string? profileRoot)
    {
        ExecutableDirectory = executableDirectory;
        IsPortable = !File.Exists(Path.Combine(executableDirectory, InstalledMarkerFile));
        var roaming = string.IsNullOrWhiteSpace(profileRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Beam")
            : Path.Combine(profileRoot, "Roaming");
        DataDirectory = string.IsNullOrWhiteSpace(profileRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Beam")
            : Path.Combine(profileRoot, "Local");
        RoamingDirectory = roaming;

        var fallback = Path.Combine(roaming, "settings.json");
        if (IsPortable && string.IsNullOrWhiteSpace(profileRoot))
        {
            if (IsWritable(executableDirectory))
            {
                SettingsFile = Path.Combine(executableDirectory, PortableSettingsFile);
            }
            else
            {
                SettingsFile = fallback;
                SettingsUseFallbackLocation = true;
            }
        }
        else
        {
            SettingsFile = fallback;
        }

        DefaultSaveFolder = string.IsNullOrWhiteSpace(profileRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Beam")
            : Path.Combine(profileRoot, "Pictures");
    }

    public bool IsPortable { get; }
    public string ExecutableDirectory { get; }
    public string SettingsFile { get; }
    public bool SettingsUseFallbackLocation { get; }
    public string RoamingDirectory { get; }
    public string DataDirectory { get; }
    public string HistoryDirectory => Path.Combine(DataDirectory, "History");
    public string LogsDirectory => Path.Combine(DataDirectory, "Logs");
    public string CrashDirectory => Path.Combine(DataDirectory, "Crashes");
    public string TempDirectory => Path.Combine(DataDirectory, "Temp");
    public string DefaultSaveFolder { get; }

    private static bool IsWritable(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, ".beam-write-test-" + Environment.ProcessId);
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>Crash-safe file replacement: write a temporary sibling, flush, then atomically replace.</summary>
public static class AtomicFile
{
    public static async Task WriteAllBytesAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
