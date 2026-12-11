using System.Collections.Concurrent;
using System.Globalization;
using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.Core.Tests.TestDoubles;

public sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now { get; set; } = now;

    public void Advance(TimeSpan by) => Now += by;
}

public sealed class InMemorySettingsStore(BeamSettings? initial = null) : ISettingsStore
{
    private readonly ConcurrentQueue<BeamSettings> _saved = new();

    public string FilePath => "memory://settings.json";

    public BeamSettings Initial { get; set; } = initial ?? new BeamSettings();

    public IReadOnlyCollection<BeamSettings> Saved => _saved;

    public BeamSettings? LastSaved => _saved.LastOrDefault();

    public BeamSettings Load() => Initial;

    public Task SaveAsync(BeamSettings settings, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _saved.Enqueue(settings);
        return Task.CompletedTask;
    }
}

/// <summary>Unique temporary directory removed on dispose.</summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "beam-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public sealed class FakeAppPaths(string root) : IAppPaths
{
    public bool IsPortable => true;
    public string ExecutableDirectory => Path.Combine(root, "exe");
    public string SettingsFile => Path.Combine(root, "settings.json");
    public bool SettingsUseFallbackLocation => false;
    public string DataDirectory => Path.Combine(root, "Local");
    public string HistoryDirectory => Path.Combine(DataDirectory, "History");
    public string LogsDirectory => Path.Combine(DataDirectory, "Logs");
    public string CrashDirectory => Path.Combine(DataDirectory, "Crashes");
    public string TempDirectory => Path.Combine(DataDirectory, "Temp");
    public string DefaultSaveFolder => Path.Combine(root, "Pictures");
}

/// <summary>History store backed by a real directory so image paths point at real files.</summary>
public sealed class DirectoryHistoryStore(string directory) : IHistoryStore
{
    private readonly List<HistoryEntry> _entries = [];
    private readonly Lock _gate = new();

    public event EventHandler? Changed;

    public string HistoryDirectory { get; } = directory;

    public Exception? FailAdd { get; set; }

    public int UpdateCount { get; private set; }

    public Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<HistoryEntry>>([.. _entries.OrderByDescending(e => e.CreatedAt)]);
        }
    }

    public Task<HistoryEntry> AddAsync(byte[] png, HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        if (FailAdd is { } failure)
        {
            throw failure;
        }

        Directory.CreateDirectory(HistoryDirectory);
        HistoryEntry stored;
        lock (_gate)
        {
            var name = ScreenshotFileNamer.Create(entry.CreatedAt.LocalDateTime, n => _entries.Any(e => e.FileName == n) || File.Exists(Path.Combine(HistoryDirectory, n)));
            File.WriteAllBytes(Path.Combine(HistoryDirectory, name), png);
            stored = entry with { FileName = name, SizeBytes = png.LongLength };
            _entries.Add(stored);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return Task.FromResult(stored);
    }

    public Task UpdateAsync(HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var index = _entries.FindIndex(e => e.Id == entry.Id);
            if (index >= 0)
            {
                _entries[index] = entry with { FileName = _entries[index].FileName };
                UpdateCount++;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _entries.RemoveAll(e => e.Id == id);
        }

        return Task.CompletedTask;
    }

    public string GetImagePath(HistoryEntry entry) => Path.Combine(HistoryDirectory, entry.FileName);

    public Task<int> CleanupAsync(DateTimeOffset now, TimeSpan maxAge, int maxCount, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var remove = HistoryRetentionPolicy.SelectForRemoval(_entries, now, maxAge, maxCount);
            foreach (var e in remove)
            {
                _entries.Remove(e);
                File.Delete(GetImagePath(e));
            }

            return Task.FromResult(remove.Count);
        }
    }
}

public sealed class FakeClipboard : IClipboardService
{
    private readonly List<(PixelBuffer Image, byte[] Png)> _images = [];
    private readonly List<string> _texts = [];

    /// <summary>When set, SetImageAsync waits for this task before completing.</summary>
    public Task? ImageGate { get; set; }

    public IReadOnlyList<(PixelBuffer Image, byte[] Png)> Images
    {
        get
        {
            lock (_images)
            {
                return [.. _images];
            }
        }
    }

    public IReadOnlyList<string> Texts
    {
        get
        {
            lock (_texts)
            {
                return [.. _texts];
            }
        }
    }

    public async Task SetImageAsync(PixelBuffer image, byte[] png, CancellationToken cancellationToken = default)
    {
        if (ImageGate is { } gate)
        {
            await gate;
        }

        lock (_images)
        {
            _images.Add((image, png));
        }
    }

    public Task SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        lock (_texts)
        {
            _texts.Add(text);
        }

        return Task.CompletedTask;
    }
}

public sealed class FakeCloudProvider : ICloudProvider
{
    private int _counter;

    public string Name => "fake";

    public CloudLinkPolicy LinkPolicy { get; } = new(CloudLinkKind.Presigned, TimeSpan.FromDays(7), false);

    public List<byte[]> Uploads { get; } = [];

    public List<string> Deletes { get; } = [];

    public DateTimeOffset? ExpiresAt { get; set; }

    public Task<CloudUploadResult> UploadAsync(byte[] png, CancellationToken cancellationToken)
    {
        Uploads.Add(png);
        var key = "i/key" + Interlocked.Increment(ref _counter).ToString(CultureInfo.InvariantCulture) + ".png";
        return Task.FromResult(new CloudUploadResult("https://cdn.example.com/" + key, key, ExpiresAt));
    }

    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        Deletes.Add(objectKey);
        return Task.CompletedTask;
    }

    public Task TestConnectionAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class FakeCloudProviderFactory(ICloudProvider? provider) : ICloudProviderFactory
{
    public ICloudProvider? Provider { get; set; } = provider;

    public ICloudProvider? Create() => Provider;
}

public static class TestServices
{
    public static SettingsService Settings(BeamSettings? initial = null) =>
        new(new InMemorySettingsStore(initial), NullLogger<SettingsService>.Instance);

    public static HistoryService History(IHistoryStore store, SettingsService settings, IClock clock) =>
        new(store, settings, clock, NullLogger<HistoryService>.Instance);
}

public static class Images
{
    /// <summary>Image whose pixels encode their coordinates.</summary>
    public static PixelBuffer Gradient(int width, int height, byte alpha = 255)
    {
        var image = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                image.SetPixel(x, y, ((uint)alpha << 24) | ((uint)(x * 7 % 256) << 16) | ((uint)(y * 13 % 256) << 8) | (uint)((x + y) % 256));
            }
        }

        return image;
    }

    public static PixelBuffer Solid(int width, int height, uint argb)
    {
        var image = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                image.SetPixel(x, y, argb);
            }
        }

        return image;
    }
}
