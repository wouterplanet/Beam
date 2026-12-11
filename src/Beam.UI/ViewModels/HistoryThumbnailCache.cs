using Avalonia.Media.Imaging;

namespace Beam.UI.ViewModels;

/// <summary>
/// Keeps the most recently loaded history thumbnails in memory and disposes older ones, so long histories do not
/// hold hundreds of decoded bitmaps. Evicted items reload their thumbnail when they are shown again.
/// Owned and used by <see cref="HistoryViewModel"/> on the UI thread.
/// </summary>
internal sealed class HistoryThumbnailCache : IDisposable
{
    private readonly int _capacity;
    private readonly LinkedList<HistoryItemViewModel> _order = new();
    private readonly Dictionary<string, (LinkedListNode<HistoryItemViewModel> Node, Bitmap Bitmap)> _entries = new(StringComparer.Ordinal);

    public HistoryThumbnailCache(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    public int Count => _entries.Count;

    /// <summary>Attach a thumbnail to an item, evicting the least recently used ones beyond capacity.</summary>
    public void Add(HistoryItemViewModel item, Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(bitmap);
        Evict(item.Id);
        var node = _order.AddFirst(item);
        _entries[item.Id] = (node, bitmap);
        item.SetThumbnail(bitmap);
        while (_entries.Count > _capacity && _order.Last is { } last)
        {
            Evict(last.Value.Id);
        }
    }

    /// <summary>Detach and dispose the thumbnail of an item (for example when it was deleted).</summary>
    public void Evict(string id)
    {
        if (!_entries.Remove(id, out var entry))
        {
            return;
        }

        _order.Remove(entry.Node);
        entry.Node.Value.SetThumbnail(null);
        entry.Bitmap.Dispose();
    }

    public void Dispose()
    {
        foreach (var id in _entries.Keys.ToList())
        {
            Evict(id);
        }
    }
}
