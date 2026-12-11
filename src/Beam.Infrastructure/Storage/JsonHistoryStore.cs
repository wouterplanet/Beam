using System.Text.Json;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Serialization;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Storage;

/// <summary>
/// History folder with PNG copies and an atomic JSON index (HIS-01..HIS-03, HIS-06).
/// A missing or corrupt index is rebuilt from the PNG files; entries whose files vanished are dropped.
/// </summary>
public sealed class JsonHistoryStore : IHistoryStore, IDisposable
{
    public const string IndexFileName = "index.json";
    private readonly ILogger<JsonHistoryStore> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<HistoryEntry>? _entries;

    public JsonHistoryStore(IAppPaths paths, ILogger<JsonHistoryStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        HistoryDirectory = paths.HistoryDirectory;
        _logger = logger;
    }

    public event EventHandler? Changed;

    public string HistoryDirectory { get; }

    private string IndexPath => Path.Combine(HistoryDirectory, IndexFileName);

    public async Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return [.. (await LoadAsync(cancellationToken)).OrderByDescending(e => e.CreatedAt)];
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<HistoryEntry> AddAsync(byte[] png, HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(png);
        ArgumentNullException.ThrowIfNull(entry);
        HistoryEntry stored;
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var entries = await LoadAsync(cancellationToken);
            Directory.CreateDirectory(HistoryDirectory);
            string path;
            string name;
            while (true)
            {
                name = ScreenshotFileNamer.Create(entry.CreatedAt.LocalDateTime, n => File.Exists(Path.Combine(HistoryDirectory, n)) || entries.Any(e => e.FileName == n));
                path = Path.Combine(HistoryDirectory, name);
                try
                {
                    await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
                    await stream.WriteAsync(png, cancellationToken);
                    break;
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Another writer took the name; try the next suffix.
                }
            }

            stored = entry with { FileName = name, SizeBytes = png.LongLength };
            entries.Add(stored);
            await SaveAsync(entries, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return stored;
    }

    public async Task UpdateAsync(HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var entries = await LoadAsync(cancellationToken);
            var index = entries.FindIndex(e => e.Id == entry.Id);
            if (index < 0)
            {
                return;
            }

            entries[index] = entry with { FileName = entries[index].FileName };
            await SaveAsync(entries, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var entries = await LoadAsync(cancellationToken);
            var entry = entries.FirstOrDefault(e => e.Id == id);
            if (entry is null)
            {
                return;
            }

            DeleteImage(entry);
            entries.Remove(entry);
            await SaveAsync(entries, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string GetImagePath(HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // The index is user-writable; never follow names that escape the history folder.
        var name = Path.GetFileName(entry.FileName);
        if (string.IsNullOrEmpty(name) || name != entry.FileName)
        {
            throw new InvalidDataException("History entry has an invalid file name.");
        }

        return Path.Combine(HistoryDirectory, name);
    }

    public async Task<int> CleanupAsync(DateTimeOffset now, TimeSpan maxAge, int maxCount, CancellationToken cancellationToken = default)
    {
        int removed;
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var entries = await LoadAsync(cancellationToken);
            var remove = HistoryRetentionPolicy.SelectForRemoval(entries, now, maxAge, maxCount);
            foreach (var entry in remove)
            {
                DeleteImage(entry);
                entries.Remove(entry);
            }

            removed = remove.Count;
            if (removed > 0)
            {
                await SaveAsync(entries, cancellationToken);
            }
        }
        finally
        {
            _lock.Release();
        }

        if (removed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public void Dispose() => _lock.Dispose();

    private void DeleteImage(HistoryEntry entry)
    {
        try
        {
            var path = GetImagePath(entry);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.LogWarning(ex, "Could not delete history image {Id}", entry.Id);
        }
    }

    private async Task<List<HistoryEntry>> LoadAsync(CancellationToken cancellationToken)
    {
        if (_entries is not null)
        {
            return _entries;
        }

        List<HistoryEntry>? loaded = null;
        if (File.Exists(IndexPath))
        {
            try
            {
                await using var stream = File.OpenRead(IndexPath);
                var index = await JsonSerializer.DeserializeAsync(stream, BeamJsonContext.Default.HistoryIndex, cancellationToken);
                loaded = index?.Entries ?? [];
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "History index is corrupt; rebuilding from image files");
                try
                {
                    File.Move(IndexPath, IndexPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture), overwrite: true);
                }
                catch (IOException)
                {
                }
            }
        }

        loaded ??= Rebuild();
        var valid = loaded.Where(e =>
        {
            if (e is null)
            {
                return false;
            }

            try
            {
                return File.Exists(GetImagePath(e));
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }).ToList();
        _entries = valid;
        if (valid.Count != loaded.Count)
        {
            await SaveAsync(valid, cancellationToken);
        }

        return _entries;
    }

    private List<HistoryEntry> Rebuild()
    {
        var entries = new List<HistoryEntry>();
        if (!Directory.Exists(HistoryDirectory))
        {
            return entries;
        }

        var header = new byte[24];
        foreach (var file in Directory.EnumerateFiles(HistoryDirectory, "*.png"))
        {
            try
            {
                var info = new FileInfo(file);
                using (var s = info.OpenRead())
                {
                    s.ReadExactly(header);
                }

                var (w, h) = PngCodec.ReadSize(header);
                entries.Add(new HistoryEntry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    FileName = info.Name,
                    CreatedAt = info.CreationTime,
                    Width = w,
                    Height = h,
                    SizeBytes = info.Length,
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException or ArgumentException)
            {
                _logger.LogWarning(ex, "Skipping unreadable history file");
            }
        }

        return entries;
    }

    private Task SaveAsync(List<HistoryEntry> entries, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new HistoryIndex { Entries = entries }, BeamJsonContext.Default.HistoryIndex);
        return AtomicFile.WriteAllBytesAsync(IndexPath, bytes, cancellationToken);
    }
}
