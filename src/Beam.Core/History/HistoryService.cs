using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Beam.Core.History;

public sealed class HistoryCleanupEventArgs(int removedCount) : EventArgs
{
    public int RemovedCount { get; } = removedCount;
}

/// <summary>
/// Records completed screenshots (HIS-01, HIS-08): one entry per distinct exported image within a capture
/// session; repeated identical exports update the existing entry. Applies retention after each addition.
/// </summary>
public sealed class HistoryService : IDisposable
{
    private readonly IHistoryStore _store;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private readonly ILogger<HistoryService> _logger;
    private readonly Dictionary<(Guid Session, string Hash), string> _sessionEntries = [];
    private readonly SemaphoreSlim _lock = new(1, 1);

    public HistoryService(IHistoryStore store, SettingsService settings, IClock clock, ILogger<HistoryService> logger)
    {
        _store = store;
        _settings = settings;
        _clock = clock;
        _logger = logger;
    }

    public event EventHandler<HistoryCleanupEventArgs>? CleanedUp;

    public IHistoryStore Store => _store;

    public void Dispose() => _lock.Dispose();

    public async Task<HistoryEntry> RecordAsync(Guid sessionId, PixelBuffer image, byte[] png, Func<HistoryEntry, HistoryEntry> apply, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(png);
        ArgumentNullException.ThrowIfNull(apply);
        var hash = image.ComputeContentHash();
        HistoryEntry result;
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var entries = await _store.GetEntriesAsync(cancellationToken);
            if (_sessionEntries.TryGetValue((sessionId, hash), out var id) && entries.FirstOrDefault(e => e.Id == id) is { } existing)
            {
                result = apply(existing);
                await _store.UpdateAsync(result, cancellationToken);
                return result;
            }

            var entry = apply(new HistoryEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                FileName = string.Empty,
                CreatedAt = _clock.Now,
                Width = image.Width,
                Height = image.Height,
                SizeBytes = png.LongLength,
                ContentHash = hash,
            });
            result = await _store.AddAsync(png, entry, cancellationToken);
            _sessionEntries[(sessionId, hash)] = result.Id;
        }
        finally
        {
            _lock.Release();
        }

        await CleanupAsync(cancellationToken);
        return result;
    }

    public async Task UpdateAsync(HistoryEntry entry, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await _store.UpdateAsync(entry, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<int> CleanupAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var removed = await _store.CleanupAsync(_clock.Now, TimeSpan.FromDays(BeamSettings.HistoryRetentionDays), _settings.Current.HistoryMaxCount, cancellationToken);
            if (removed > 0)
            {
                _logger.LogInformation("History cleanup removed {Count} entries", removed);
                CleanedUp?.Invoke(this, new HistoryCleanupEventArgs(removed));
            }

            return removed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "History cleanup failed");
            return 0;
        }
    }
}
