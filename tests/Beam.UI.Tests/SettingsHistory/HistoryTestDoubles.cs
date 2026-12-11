using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Settings;
using Beam.UI.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>History store keeping the index in memory and the PNG copies in a per-test folder.</summary>
internal sealed class HistoryMemoryStore(string directory) : IHistoryStore
{
    private readonly Lock _gate = new();
    private readonly List<HistoryEntry> _entries = [];
    private readonly List<string> _removed = [];
    private EventHandler? _changed;
    private int _subscribers;

    public event EventHandler? Changed
    {
        add
        {
            lock (_gate)
            {
                _changed += value;
                _subscribers++;
            }
        }

        remove
        {
            lock (_gate)
            {
                _changed -= value;
                _subscribers--;
            }
        }
    }

    public string HistoryDirectory { get; } = directory;

    public int Subscribers
    {
        get
        {
            lock (_gate)
            {
                return _subscribers;
            }
        }
    }

    /// <summary>When set, loading the index fails with this exception.</summary>
    public Exception? LoadError { get; set; }

    public IReadOnlyList<string> Removed
    {
        get
        {
            lock (_gate)
            {
                return [.. _removed];
            }
        }
    }

    public HistoryEntry? Find(string id)
    {
        lock (_gate)
        {
            return _entries.Find(e => e.Id == id);
        }
    }

    /// <summary>Add an entry without raising <see cref="Changed"/> (as if it existed before the window opened).</summary>
    public void Seed(HistoryEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    public void RaiseChanged()
    {
        EventHandler? handler;
        lock (_gate)
        {
            handler = _changed;
        }

        handler?.Invoke(this, EventArgs.Empty);
    }

    public Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        if (LoadError is { } error)
        {
            return Task.FromException<IReadOnlyList<HistoryEntry>>(error);
        }

        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<HistoryEntry>>([.. _entries]);
        }
    }

    public async Task<HistoryEntry> AddAsync(byte[] png, HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await File.WriteAllBytesAsync(GetImagePath(entry), png, cancellationToken);
        Seed(entry);
        RaiseChanged();
        return entry;
    }

    public Task UpdateAsync(HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            var index = _entries.FindIndex(e => e.Id == entry.Id);
            if (index >= 0)
            {
                _entries[index] = entry;
            }
        }

        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _entries.RemoveAll(e => e.Id == id);
            _removed.Add(id);
        }

        RaiseChanged();
        return Task.CompletedTask;
    }

    public string GetImagePath(HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Path.Combine(HistoryDirectory, entry.FileName);
    }

    public Task<int> CleanupAsync(DateTimeOffset now, TimeSpan maxAge, int maxCount, CancellationToken cancellationToken = default) => Task.FromResult(0);
}

/// <summary>A history view model wired to real history/cloud services over in-memory fakes and a per-test folder.</summary>
internal sealed class HistoryTestHost : IAsyncDisposable
{
    private readonly List<HistoryViewModel> _viewModels = [];

    public HistoryTestHost()
    {
        Directory = Path.Combine(AppContext.BaseDirectory, "SettingsHistoryTestData", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        Store = new HistoryMemoryStore(Directory);
        Settings = new SettingsService(new SettingsMemoryStore(new BeamSettings()), NullLogger<SettingsService>.Instance);
        History = new HistoryService(Store, Settings, Clock, NullLogger<HistoryService>.Instance);
        Cloud = new CloudShareService(CloudFactory, History, Clipboard, Settings, Clock);
    }

    public string Directory { get; }

    public HistoryMemoryStore Store { get; }

    public SettingsService Settings { get; }

    public HistoryService History { get; }

    public CloudShareService Cloud { get; }

    public SettingsFakeCloudProviderFactory CloudFactory { get; } = new();

    public SettingsFakeClipboard Clipboard { get; } = new();

    public SettingsFakeCaptureLauncher Launcher { get; } = new();

    public SettingsFakeDialogService Dialogs { get; } = new();

    public SettingsFakeFileLauncher Files { get; } = new();

    public SettingsFakeNotifications Notifications { get; } = new();

    public SettingsFakeWindowManager Windows { get; } = new();

    public SettingsFakeClock Clock { get; } = new();

    public List<HistoryImageRequest> ImageRequests { get; } = [];

    /// <summary>Creates the bitmap returned by the fake image loader; null means "no image".</summary>
    public Func<HistoryImageRequest, Bitmap?> ImageFactory { get; set; } = _ => null;

    public HistoryViewModel CreateViewModel(ILogger<HistoryViewModel>? logger = null)
    {
        var vm = new HistoryViewModel(Store, Cloud, Clipboard, Launcher, Dialogs, Files, Notifications, Windows, Clock, logger ?? NullLogger<HistoryViewModel>.Instance)
        {
            ImageLoader = (request, _) =>
            {
                ImageRequests.Add(request);
                return Task.FromResult(ImageFactory(request));
            },
        };
        _viewModels.Add(vm);
        return vm;
    }

    /// <summary>Seed an entry; by default its PNG copy exists in the history folder.</summary>
    public HistoryEntry Seed(string id, int minutesAgo, bool writeFile = true, CloudLink? cloud = null, string? savedPath = null, int width = 4, int height = 3)
    {
        var png = HistoryTestImages.CreatePng(width, height);
        var entry = new HistoryEntry
        {
            Id = id,
            FileName = id + ".png",
            CreatedAt = Clock.Now.AddMinutes(-minutesAgo),
            Width = width,
            Height = height,
            SizeBytes = png.Length,
            Cloud = cloud,
            SavedPath = savedPath,
        };
        if (writeFile)
        {
            File.WriteAllBytes(Store.GetImagePath(entry), png);
        }

        Store.Seed(entry);
        return entry;
    }

    public CloudLink Link(TimeSpan? expiresIn) => new()
    {
        Provider = "gateway",
        Url = "https://img.example.com/i/existing.png",
        ObjectKey = "i/existing.png",
        UploadedAt = Clock.Now.AddHours(-1),
        ExpiresAt = expiresIn is { } span ? Clock.Now + span : null,
    };

    public async ValueTask DisposeAsync()
    {
        foreach (var vm in _viewModels)
        {
            vm.Dispose();
        }

        await Settings.FlushAsync();
        History.Dispose();
        Settings.Dispose();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal static class HistoryTestImages
{
    public static byte[] CreatePng(int width, int height)
    {
        var image = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                image.SetPixel(x, y, 0xFF000000u | ((uint)(byte)(x * 37) << 16) | ((uint)(byte)(y * 53) << 8) | 0x80u);
            }
        }

        return PngCodec.Encode(image);
    }

    /// <summary>A small in-memory bitmap (requires the headless Avalonia platform).</summary>
    public static WriteableBitmap CreateBitmap(int width = 8, int height = 5) =>
        new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
}
