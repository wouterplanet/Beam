using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.UI.Resources;
using Beam.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Beam.UI.ViewModels;

/// <summary>What to decode for a thumbnail or preview: the file plus its known pixel size and the bounding box.</summary>
internal sealed record HistoryImageRequest(string Path, int Width, int Height, int MaxWidth, int MaxHeight);

/// <summary>
/// Compact history window (HIS-03..HIS-05): newest first, with copy, re-edit, open location, upload / copy link,
/// remote delete and local delete. Thumbnails are decoded off the UI thread and kept in a bounded cache.
/// </summary>
internal sealed partial class HistoryViewModel : ObservableObject, IHistoryItemHost, IDisposable
{
    public const int ThumbnailMaxWidth = 240;
    public const int ThumbnailMaxHeight = 150;
    private const int ThumbnailCacheSize = 120;
    private const int PreviewMaxWidth = 960;
    private const int PreviewMaxHeight = 540;

    private readonly IHistoryStore _store;
    private readonly CloudShareService _cloud;
    private readonly IClipboardService _clipboard;
    private readonly ICaptureLauncher _launcher;
    private readonly IDialogService _dialogs;
    private readonly IFileLauncher _files;
    private readonly INotificationService _notifications;
    private readonly IWindowManager _windows;
    private readonly IClock _clock;
    private readonly ILogger<HistoryViewModel> _logger;
    private readonly HistoryThumbnailCache _thumbnails = new(ThumbnailCacheSize);
    private readonly SemaphoreSlim _thumbnailGate = new(2, 2);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly HashSet<Task> _thumbnailLoads = [];
    private bool _loading;
    private bool _reloadRequested;
    private bool _disposed;

    public HistoryViewModel(
        IHistoryStore store,
        CloudShareService cloud,
        IClipboardService clipboard,
        ICaptureLauncher launcher,
        IDialogService dialogs,
        IFileLauncher files,
        INotificationService notifications,
        IWindowManager windows,
        IClock clock,
        ILogger<HistoryViewModel> logger)
    {
        _store = store;
        _cloud = cloud;
        _clipboard = clipboard;
        _launcher = launcher;
        _dialogs = dialogs;
        _files = files;
        _notifications = notifications;
        _windows = windows;
        _clock = clock;
        _logger = logger;
        ImageLoader = DecodeImageAsync;
        Dispatch = RunOnUiThread;
        Items.CollectionChanged += (_, _) => RaiseListStateChanged();
        _store.Changed += OnStoreChanged;
    }

    public ObservableCollection<HistoryItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopySelectedCommand), nameof(ReEditSelectedCommand), nameof(DeleteSelectedCommand))]
    public partial HistoryItemViewModel? SelectedItem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLoading))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(ShowLoading), nameof(CountText))]
    public partial bool HasLoaded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError), nameof(IsEmpty))]
    public partial string? LoadError { get; private set; }

    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);

    public bool HasLoadError => !string.IsNullOrEmpty(LoadError);

    public bool IsEmpty => HasLoaded && Items.Count == 0 && !HasLoadError;

    public bool ShowLoading => IsLoading && !HasLoaded;

    public string CountText => HasLoaded ? string.Format(CultureInfo.CurrentCulture, HistoryStrings.CountFormat, Items.Count) : string.Empty;

    /// <summary>Owner for dialogs; set by the window.</summary>
    public Window? DialogOwner { get; set; }

    /// <summary>Decodes a downscaled image off the UI thread (throws for missing or unreadable files). Replaceable in tests.</summary>
    internal Func<HistoryImageRequest, CancellationToken, Task<Bitmap?>> ImageLoader { get; set; }

    /// <summary>Runs an action on the UI thread; replaceable in tests.</summary>
    internal Action<Action> Dispatch { get; set; }

    internal int CachedThumbnailCount => _thumbnails.Count;

    /// <summary>Load (or reload) the history. Concurrent requests are coalesced into one extra reload.</summary>
    public async Task LoadAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (_loading)
        {
            _reloadRequested = true;
            return;
        }

        _loading = true;
        IsLoading = true;
        try
        {
            do
            {
                _reloadRequested = false;
                try
                {
                    // The store may read its index synchronously before its first await.
                    var token = _lifetime.Token;
                    var entries = await Task.Run(() => LoadExistingEntriesAsync(token), token);
                    if (_disposed)
                    {
                        return;
                    }

                    Sync(entries);
                    LoadError = null;
                }
                catch (OperationCanceledException) when (_disposed)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                {
                    _logger.LogWarning(ex, "Loading the history failed");
                    LoadError = HistoryStrings.LoadFailed;
                }

                HasLoaded = true;
            }
            while (_reloadRequested && !_disposed);
        }
        finally
        {
            _loading = false;
            if (!_disposed)
            {
                IsLoading = false;
                RaiseListStateChanged();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _store.Changed -= OnStoreChanged;
        _lifetime.Cancel();
        _thumbnails.Dispose();
        _lifetime.Dispose();
        _thumbnailGate.Dispose();
    }

    /// <summary>Waits for thumbnail loads that are in flight (used by tests).</summary>
    internal Task WhenThumbnailsLoadedAsync() => Task.WhenAll([.. _thumbnailLoads]);

    void IHistoryItemHost.RequestThumbnail(HistoryItemViewModel item)
    {
        if (_disposed)
        {
            return;
        }

        var task = LoadThumbnailAsync(item);
        if (!task.IsCompleted)
        {
            _thumbnailLoads.Add(task);
            _ = task.ContinueWith(t => Dispatch(() => _thumbnailLoads.Remove(t)), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    public Task CopyImageAsync(HistoryItemViewModel item) => RunAsync(item, async token =>
    {
        var path = _store.GetImagePath(item.Entry);
        var png = await File.ReadAllBytesAsync(path, token);
        var image = await Task.Run(() => PngCodec.Decode(png), token);
        await _clipboard.SetImageAsync(image, png, token);
        _notifications.Show(NotificationKind.Success, Strings.CopiedTitle, Strings.CopiedToClipboard);
        StatusMessage = HistoryStrings.StatusImageCopied;
    });

    public Task ReEditAsync(HistoryItemViewModel item) => RunAsync(item, async token =>
    {
        var path = _store.GetImagePath(item.Entry);
        if (!await Task.Run(() => File.Exists(path), token))
        {
            throw new FileNotFoundException(null, path);
        }

        await _launcher.ReEditAsync(item.Entry);
    });

    public Task OpenLocationAsync(HistoryItemViewModel item) => RunAsync(item, async token =>
    {
        var savedPath = item.SavedPath;
        var historyPath = _store.GetImagePath(item.Entry);
        var path = await Task.Run(() => !string.IsNullOrEmpty(savedPath) && File.Exists(savedPath) ? savedPath : File.Exists(historyPath) ? historyPath : null, token);
        if (path is null)
        {
            throw new FileNotFoundException(null, historyPath);
        }

        _files.OpenFolderAndSelect(path);
    });

    public Task UploadOrCopyLinkAsync(HistoryItemViewModel item) => RunAsync(item, async token =>
    {
        if (item.HasLiveLink && item.LinkUrl is { } url)
        {
            await _clipboard.SetTextAsync(url, token);
            _notifications.Show(NotificationKind.Success, Strings.CopiedTitle, Strings.LinkCopied);
            StatusMessage = Strings.LinkCopied;
            return;
        }

        var policy = _cloud.CurrentPolicy;
        if (policy is null)
        {
            if (await _dialogs.ConfirmAsync(Strings.CloudNotConfiguredTitle, Strings.CloudNotConfiguredMessage, Strings.OpenSettings, Strings.Cancel, DialogOwner))
            {
                _windows.ShowSettings(SettingsSection.Cloud);
            }

            return;
        }

        var entry = item.Entry;
        using var preview = await ImageLoader(CreateRequest(entry, PreviewMaxWidth, PreviewMaxHeight), token)
            ?? throw new FileNotFoundException(null, _store.GetImagePath(entry));
        var updated = await _dialogs.ConfirmUploadAsync(
            preview,
            policy,
            uploadToken => Task.Run(() => _cloud.UploadExistingAsync(entry, uploadToken), uploadToken),
            DialogOwner);
        if (updated?.Cloud is { } link && !_disposed)
        {
            item.Update(updated, _clock.Now);
            _notifications.Show(NotificationKind.Success, Strings.UploadSucceededTitle, string.Format(CultureInfo.CurrentCulture, Strings.UploadSucceeded, link.Url));
            StatusMessage = Strings.LinkCopied;
        }
    });

    public Task DeleteRemoteAsync(HistoryItemViewModel item) => RunAsync(item, async token =>
    {
        if (!item.IsUploaded)
        {
            return;
        }

        var message = string.Format(CultureInfo.CurrentCulture, HistoryStrings.DeleteRemoteMessage, item.TimeText);
        if (!await _dialogs.ConfirmAsync(HistoryStrings.DeleteRemoteTitle, message, HistoryStrings.DeleteRemoteConfirm, Strings.Cancel, DialogOwner))
        {
            return;
        }

        var entry = item.Entry;
        var updated = await Task.Run(() => _cloud.DeleteRemoteAsync(entry, token), token);
        if (!_disposed)
        {
            item.Update(updated, _clock.Now);
            StatusMessage = HistoryStrings.StatusRemoteDeleted;
        }
    });

    public Task DeleteAsync(HistoryItemViewModel item) => RunAsync(item, async token =>
    {
        var message = string.Format(CultureInfo.CurrentCulture, item.IsUploaded ? HistoryStrings.DeleteMessageUploaded : HistoryStrings.DeleteMessage, item.TimeText);
        if (!await _dialogs.ConfirmAsync(HistoryStrings.DeleteTitle, message, HistoryStrings.DeleteConfirm, Strings.Cancel, DialogOwner))
        {
            return;
        }

        var id = item.Id;
        await Task.Run(() => _store.RemoveAsync(id, token), token);
        if (_disposed)
        {
            return;
        }

        var index = Items.IndexOf(item);
        if (index >= 0)
        {
            var wasSelected = ReferenceEquals(SelectedItem, item);
            Items.RemoveAt(index);
            if (wasSelected)
            {
                SelectedItem = Items.Count == 0 ? null : Items[Math.Min(index, Items.Count - 1)];
            }
        }

        _thumbnails.Evict(id);
        StatusMessage = HistoryStrings.StatusDeleted;
    });

    /// <summary>Width to decode at so the image fits the box without upscaling.</summary>
    internal static int TargetWidth(int width, int height, int maxWidth, int maxHeight)
    {
        if (width <= 0 || height <= 0)
        {
            return maxWidth;
        }

        var scale = Math.Min(1.0, Math.Min((double)maxWidth / width, (double)maxHeight / height));
        return Math.Max(1, (int)Math.Round(width * scale));
    }

    private static void RunOnUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }

    private static Task<Bitmap?> DecodeImageAsync(HistoryImageRequest request, CancellationToken cancellationToken) => Task.Run<Bitmap?>(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new FileStream(request.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        var target = TargetWidth(request.Width, request.Height, request.MaxWidth, request.MaxHeight);
        return request.Width > 0 && target >= request.Width
            ? new Bitmap(stream)
            : Bitmap.DecodeToWidth(stream, target, BitmapInterpolationMode.MediumQuality);
    }, cancellationToken);

    private HistoryImageRequest CreateRequest(HistoryEntry entry, int maxWidth, int maxHeight) =>
        new(_store.GetImagePath(entry), entry.Width, entry.Height, maxWidth, maxHeight);

    /// <summary>
    /// Read the entries and leave out those whose image file was removed outside Beam, so Refresh reflects the
    /// folder; the store drops such entries from its index when Beam next starts.
    /// </summary>
    private async Task<IReadOnlyList<HistoryEntry>> LoadExistingEntriesAsync(CancellationToken cancellationToken)
    {
        var entries = await _store.GetEntriesAsync(cancellationToken);
        var existing = entries.Where(ImageExists).ToList();
        if (existing.Count != entries.Count)
        {
            _logger.LogWarning("{Count} history entries are not shown because their image files no longer exist", entries.Count - existing.Count);
        }

        return existing;
    }

    private bool ImageExists(HistoryEntry entry)
    {
        try
        {
            return File.Exists(_store.GetImagePath(entry));
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasIdleSelection))]
    private Task CopySelectedAsync() => SelectedItem is { } item ? CopyImageAsync(item) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasIdleSelection))]
    private Task ReEditSelectedAsync() => SelectedItem is { } item ? ReEditAsync(item) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasIdleSelection))]
    private Task DeleteSelectedAsync() => SelectedItem is { } item ? DeleteAsync(item) : Task.CompletedTask;

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    private bool HasIdleSelection() => SelectedItem is { IsBusy: false };

    private async Task LoadThumbnailAsync(HistoryItemViewModel item)
    {
        var token = _lifetime.Token;
        Bitmap? bitmap = null;
        var acquired = false;
        try
        {
            await _thumbnailGate.WaitAsync(token);
            acquired = true;
            bitmap = await ImageLoader(CreateRequest(item.Entry, ThumbnailMaxWidth, ThumbnailMaxHeight), token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            // A missing or unreadable file only loses its thumbnail; the entry stays usable.
            _logger.LogDebug(ex, "Loading the thumbnail of history entry {Id} failed", item.Id);
        }
        finally
        {
            if (acquired && !_disposed)
            {
                _thumbnailGate.Release();
            }
        }

        if (bitmap is null)
        {
            return;
        }

        if (_disposed || !Items.Contains(item))
        {
            bitmap.Dispose();
            if (!_disposed)
            {
                item.ResetThumbnailRequest();
            }

            return;
        }

        _thumbnails.Add(item, bitmap);
    }

    private async Task RunAsync(HistoryItemViewModel item, Func<CancellationToken, Task> action)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsBusy || _disposed)
        {
            return;
        }

        SelectedItem = item;
        item.IsBusy = true;
        item.ErrorText = null;
        StatusMessage = null;
        RefreshSelectionCommands();
        try
        {
            await action(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ClipboardUnavailableException)
        {
            item.ErrorText = Strings.CopyFailed;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _logger.LogWarning("The image file of history entry {Id} no longer exists", item.Id);
            item.ErrorText = HistoryStrings.ErrorFileMissing;
            StatusMessage = HistoryStrings.StatusFileMissing;
        }
        catch (CloudException ex)
        {
            _logger.LogWarning("History cloud action failed: {Kind}", ex.Kind);
            item.ErrorText = ex.Kind == CloudErrorKind.NotConfigured ? Strings.CloudNotConfiguredMessage : UploadConfirmViewModel.DescribeError(ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or InvalidOperationException or HttpRequestException)
        {
            _logger.LogWarning(ex, "History action on entry {Id} failed", item.Id);
            item.ErrorText = Strings.ActionFailed;
        }
        finally
        {
            if (!_disposed)
            {
                item.IsBusy = false;
                RefreshSelectionCommands();
            }
        }
    }

    private void Sync(IReadOnlyList<HistoryEntry> entries)
    {
        var now = _clock.Now;
        var ordered = entries
            .DistinctBy(e => e.Id, StringComparer.Ordinal)
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id, StringComparer.Ordinal)
            .ToList();
        var existing = Items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var keep = new HashSet<string>(ordered.Select(e => e.Id), StringComparer.Ordinal);

        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Items[i].Id))
            {
                var removed = Items[i];
                Items.RemoveAt(i);
                _thumbnails.Evict(removed.Id);
                if (ReferenceEquals(SelectedItem, removed))
                {
                    SelectedItem = null;
                }
            }
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            var entry = ordered[index];
            if (existing.TryGetValue(entry.Id, out var item))
            {
                item.Update(entry, now);
                var current = Items.IndexOf(item);
                if (current != index)
                {
                    Items.Move(current, index);
                }
            }
            else
            {
                Items.Insert(index, new HistoryItemViewModel(entry, now, this));
            }
        }
    }

    private void RefreshSelectionCommands()
    {
        CopySelectedCommand.NotifyCanExecuteChanged();
        ReEditSelectedCommand.NotifyCanExecuteChanged();
        DeleteSelectedCommand.NotifyCanExecuteChanged();
    }

    private void RaiseListStateChanged()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Dispatch(() =>
    {
        if (!_disposed)
        {
            _ = LoadAsync();
        }
    });
}
