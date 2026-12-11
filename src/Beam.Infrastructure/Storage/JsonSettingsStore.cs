using System.Text.Json;
using Beam.Core.Platform;
using Beam.Core.Serialization;
using Beam.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Storage;

/// <summary>JSON settings file with atomic writes. A corrupt file is preserved as *.corrupt-* and defaults are used.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly ILogger<JsonSettingsStore> _logger;

    public JsonSettingsStore(IAppPaths paths, ILogger<JsonSettingsStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        FilePath = paths.SettingsFile;
        _logger = logger;
    }

    public string FilePath { get; }

    /// <summary>Set when the last load found an unreadable file (shown once in the UI).</summary>
    public string? RecoveredCorruptFile { get; private set; }

    public BeamSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            return new BeamSettings();
        }

        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            return JsonSerializer.Deserialize(bytes, BeamJsonContext.Default.BeamSettings) ?? new BeamSettings();
        }
        catch (JsonException ex)
        {
            var backup = FilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            _logger.LogError(ex, "Settings file is corrupt; using defaults and keeping a backup");
            try
            {
                File.Move(FilePath, backup, overwrite: true);
                RecoveredCorruptFile = backup;
            }
            catch (IOException moveError)
            {
                _logger.LogWarning(moveError, "Could not back up the corrupt settings file");
            }

            return new BeamSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Settings file could not be read; using defaults");
            return new BeamSettings();
        }
    }

    public Task SaveAsync(BeamSettings settings, CancellationToken cancellationToken = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, BeamJsonContext.Default.BeamSettings);
        return AtomicFile.WriteAllBytesAsync(FilePath, bytes, cancellationToken);
    }
}
