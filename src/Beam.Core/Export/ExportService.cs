using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Beam.Core.Export;

public sealed record SaveResult(string FilePath, HistoryEntry Entry);

/// <summary>
/// Local export actions (EXP-01, EXP-02): clipboard, automatic PNG save and share preparation.
/// Encoding and file IO run on background threads; the capture overlay stays open.
/// </summary>
public sealed class ExportService
{
    private readonly IClipboardService _clipboard;
    private readonly HistoryService _history;
    private readonly SettingsService _settings;
    private readonly IAppPaths _paths;
    private readonly IClock _clock;
    private readonly ILogger<ExportService> _logger;

    public ExportService(IClipboardService clipboard, HistoryService history, SettingsService settings, IAppPaths paths, IClock clock, ILogger<ExportService> logger)
    {
        _clipboard = clipboard;
        _history = history;
        _settings = settings;
        _paths = paths;
        _clock = clock;
        _logger = logger;
    }

    public string SaveFolder => string.IsNullOrWhiteSpace(_settings.Current.SaveFolder) ? _paths.DefaultSaveFolder : _settings.Current.SaveFolder;

    /// <summary>Copy to clipboard. Returns once the clipboard holds the image; history is recorded in the background.</summary>
    public async Task<Task<HistoryEntry?>> CopyAsync(PixelBuffer image, Guid sessionId, CancellationToken cancellationToken = default)
    {
        var png = await Task.Run(() => PngCodec.Encode(image, PngCompression.Fastest), cancellationToken);
        await _clipboard.SetImageAsync(image, png, cancellationToken);
        return RecordSafeAsync(sessionId, image, png, e => e with { CopiedToClipboard = true });
    }

    /// <summary>Save a PNG to the configured folder without a dialog, using a collision-free timestamp name.</summary>
    public async Task<SaveResult> SaveAsync(PixelBuffer image, Guid sessionId, CancellationToken cancellationToken = default)
    {
        var folder = SaveFolder;
        var png = await Task.Run(() => PngCodec.Encode(image, PngCompression.Optimal), cancellationToken);
        var path = await WriteUniqueAsync(folder, png, cancellationToken);
        var entry = await _history.RecordAsync(sessionId, image, png, e => e with { SavedPath = path }, cancellationToken);
        return new SaveResult(path, entry);
    }

    /// <summary>Write a temporary PNG for the native share sheet and record the export.</summary>
    public async Task<string> PrepareShareFileAsync(PixelBuffer image, Guid sessionId, CancellationToken cancellationToken = default)
    {
        var png = await Task.Run(() => PngCodec.Encode(image, PngCompression.Optimal), cancellationToken);
        var folder = Path.Combine(_paths.TempDirectory, "share");
        var path = await WriteUniqueAsync(folder, png, cancellationToken);
        _ = RecordSafeAsync(sessionId, image, png, e => e);
        return path;
    }

    private async Task<string> WriteUniqueAsync(string folder, byte[] png, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var name = ScreenshotFileNamer.Create(_clock.Now.LocalDateTime, n => File.Exists(Path.Combine(folder, n)));
            var path = Path.Combine(folder, name);
            try
            {
                await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
                await stream.WriteAsync(png, cancellationToken);
                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
                // Lost a race with another writer; pick the next suffix.
            }
        }

        throw new IOException("Could not create a unique file name in " + folder);
    }

    private async Task<HistoryEntry?> RecordSafeAsync(Guid sessionId, PixelBuffer image, byte[] png, Func<HistoryEntry, HistoryEntry> apply)
    {
        try
        {
            return await _history.RecordAsync(sessionId, image, png, apply);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Recording history entry failed");
            return null;
        }
    }
}
