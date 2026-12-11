using System.Globalization;

namespace Beam.Core.History;

/// <summary>Remote copy of a history entry (EXP-05).</summary>
public sealed record CloudLink
{
    public required string Provider { get; init; }
    public required string Url { get; init; }

    /// <summary>Provider-specific object reference used for deletion (never a secret).</summary>
    public required string ObjectKey { get; init; }

    public DateTimeOffset UploadedAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

/// <summary>One completed screenshot (HIS-01, HIS-08): a distinct exported, flattened image.</summary>
public sealed record HistoryEntry
{
    public required string Id { get; init; }

    /// <summary>File name inside the history folder.</summary>
    public required string FileName { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public long SizeBytes { get; init; }
    public string ContentHash { get; init; } = string.Empty;
    public bool CopiedToClipboard { get; init; }

    /// <summary>Explicit export outside the history folder. Never removed by history cleanup (HIS-02).</summary>
    public string? SavedPath { get; init; }

    public CloudLink? Cloud { get; init; }
}

public sealed record HistoryIndex
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public List<HistoryEntry> Entries { get; init; } = [];
}

/// <summary>Age and count limits (HIS-02): entries older than the max age go first, then the oldest beyond the count.</summary>
public static class HistoryRetentionPolicy
{
    public static IReadOnlyList<HistoryEntry> SelectForRemoval(IEnumerable<HistoryEntry> entries, DateTimeOffset now, TimeSpan maxAge, int maxCount)
    {
        var ordered = entries.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id, StringComparer.Ordinal).ToList();
        var remove = new List<HistoryEntry>();
        var kept = 0;
        foreach (var e in ordered)
        {
            if (now - e.CreatedAt > maxAge || kept >= Math.Max(0, maxCount))
            {
                remove.Add(e);
            }
            else
            {
                kept++;
            }
        }

        return remove;
    }
}

/// <summary>Timestamped file names (HIS-06): Screenshot_2026-12-10_094215.png, with _2, _3 … on collision.</summary>
public static class ScreenshotFileNamer
{
    public static string BaseName(DateTime localTime) =>
        "Screenshot_" + localTime.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);

    public static string Create(DateTime localTime, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        var baseName = BaseName(localTime);
        var name = baseName + ".png";
        for (var i = 2; exists(name); i++)
        {
            name = $"{baseName}_{i.ToString(CultureInfo.InvariantCulture)}.png";
        }

        return name;
    }
}

public interface IHistoryStore
{
    event EventHandler? Changed;

    string HistoryDirectory { get; }

    Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken cancellationToken = default);

    /// <summary>Store PNG bytes and add an entry. The entry's FileName is assigned by the store.</summary>
    Task<HistoryEntry> AddAsync(byte[] png, HistoryEntry entry, CancellationToken cancellationToken = default);

    Task UpdateAsync(HistoryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Remove the entry and its internal PNG copy. Explicit exports (SavedPath) are untouched.</summary>
    Task RemoveAsync(string id, CancellationToken cancellationToken = default);

    string GetImagePath(HistoryEntry entry);

    /// <summary>Apply the retention policy; returns the number of removed entries.</summary>
    Task<int> CleanupAsync(DateTimeOffset now, TimeSpan maxAge, int maxCount, CancellationToken cancellationToken = default);
}
