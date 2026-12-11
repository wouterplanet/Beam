using System.Text.Json;
using Beam.Core.History;
using Beam.Core.Platform;
using Beam.Core.Serialization;
using Beam.Infrastructure.Shell;
using Beam.Infrastructure.Storage;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Maintenance;

public sealed record UninstallCleanupResult(int DeletedFiles, int DeletedCredentials, IReadOnlyList<string> PreservedFiles, IReadOnlyList<string> Errors);

/// <summary>
/// Removes application-owned data on uninstall (BUILD-ALL.md defaults): settings, history copies and index, logs,
/// crash reports, temporary files, Beam credentials, the Run value, the notification identity and the desktop
/// shortcut. Explicit exports (saved PNGs) are preserved, and remote cloud objects are never deleted.
/// </summary>
public sealed class UninstallCleaner
{
    /// <summary>Icon file extracted for Windows notifications (unpackaged AppUserModelID).</summary>
    public const string NotificationIconFile = "beam-notification.png";

    private readonly AppPaths _paths;
    private readonly ICredentialStore _credentials;
    private readonly IDesktopShortcutService _shortcut;
    private readonly ILogger<UninstallCleaner> _logger;

    public UninstallCleaner(AppPaths paths, ICredentialStore credentials, IDesktopShortcutService shortcut, ILogger<UninstallCleaner> logger)
    {
        _paths = paths;
        _credentials = credentials;
        _shortcut = shortcut;
        _logger = logger;
    }

    public UninstallCleanupResult Run()
    {
        var deleted = 0;
        var errors = new List<string>();
        var preserved = new List<string>();
        var protectedFiles = CollectExplicitExports();

        void DeleteFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                if (protectedFiles.Contains(Path.GetFullPath(path)))
                {
                    preserved.Add(path);
                    return;
                }

                File.Delete(path);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(ex.Message);
            }
        }

        // Settings: portable file beside the EXE and the AppData location (either may exist).
        DeleteFile(Path.Combine(_paths.ExecutableDirectory, AppPaths.PortableSettingsFile));
        DeleteFile(Path.Combine(_paths.RoamingDirectory, "settings.json"));
        foreach (var dir in new[] { _paths.ExecutableDirectory, _paths.RoamingDirectory })
        {
            if (Directory.Exists(dir))
            {
                foreach (var corrupt in Directory.EnumerateFiles(dir, "*settings.json.corrupt-*"))
                {
                    DeleteFile(corrupt);
                }
            }
        }

        // Application-owned folders. Only Beam's own file types are deleted, so user files placed there survive.
        foreach (var (dir, patterns) in new (string, string[])[]
        {
            (_paths.HistoryDirectory, ["Screenshot_*.png", "index.json", "index.json.corrupt-*", ".index.json.*.tmp"]),
            (_paths.LogsDirectory, ["beam-*.log"]),
            (_paths.CrashDirectory, ["crash-*.json"]),
            (Path.Combine(_paths.TempDirectory, "share"), ["Screenshot_*.png"]),
        })
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var pattern in patterns)
            {
                foreach (var file in Directory.EnumerateFiles(dir, pattern))
                {
                    DeleteFile(file);
                }
            }

            TryRemoveEmptyDirectory(dir);
        }

        DeleteFile(Path.Combine(_paths.DataDirectory, NotificationIconFile));
        TryRemoveEmptyDirectory(_paths.TempDirectory);
        TryRemoveEmptyDirectory(_paths.DataDirectory);
        TryRemoveEmptyDirectory(_paths.RoamingDirectory);

        var credentials = 0;
        try
        {
            credentials = _credentials.DeleteAll();
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
        }

        TryRun(RunKeyStartupRegistration.Remove, errors);
        TryRun(AppUserModel.Unregister, errors);
        TryRun(_shortcut.Remove, errors);
        _logger.LogInformation("Uninstall cleanup removed {Files} files and {Credentials} credentials; preserved {Preserved}", deleted, credentials, preserved.Count);
        return new UninstallCleanupResult(deleted, credentials, preserved, errors);
    }

    private HashSet<string> CollectExplicitExports()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = Path.Combine(_paths.HistoryDirectory, JsonHistoryStore.IndexFileName);
        try
        {
            if (File.Exists(index) && JsonSerializer.Deserialize(File.ReadAllBytes(index), BeamJsonContext.Default.HistoryIndex) is { } parsed)
            {
                foreach (var entry in parsed.Entries.Where(e => !string.IsNullOrEmpty(e.SavedPath)))
                {
                    set.Add(Path.GetFullPath(entry.SavedPath!));
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or ArgumentException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Could not read history index during cleanup");
        }

        return set;
    }

    private static void TryRemoveEmptyDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryRun(Action action, List<string> errors)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
        }
    }
}
