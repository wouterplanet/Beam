using System.Globalization;
using Avalonia.Media.Imaging;
using Beam.Core.History;
using Beam.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Beam.UI.ViewModels;

/// <summary>Performs the actions of history items; implemented by <see cref="HistoryViewModel"/>.</summary>
internal interface IHistoryItemHost
{
    /// <summary>Start loading the thumbnail of an item that became visible.</summary>
    void RequestThumbnail(HistoryItemViewModel item);

    Task CopyImageAsync(HistoryItemViewModel item);

    Task ReEditAsync(HistoryItemViewModel item);

    Task OpenLocationAsync(HistoryItemViewModel item);

    Task UploadOrCopyLinkAsync(HistoryItemViewModel item);

    Task DeleteRemoteAsync(HistoryItemViewModel item);

    Task DeleteAsync(HistoryItemViewModel item);
}

/// <summary>One screenshot in the history window (HIS-03, HIS-04).</summary>
internal sealed partial class HistoryItemViewModel : ObservableObject
{
    private readonly IHistoryItemHost _host;
    private Bitmap? _thumbnail;
    private bool _thumbnailRequested;
    private DateTimeOffset _now;

    public HistoryItemViewModel(HistoryEntry entry, DateTimeOffset now, IHistoryItemHost host)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Entry = entry;
        _now = now;
        _host = host;
    }

    public HistoryEntry Entry { get; private set; }

    public string Id => Entry.Id;

    public string FileName => Entry.FileName;

    public string TimeText => Entry.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    public string DetailsText => string.Format(CultureInfo.CurrentCulture, HistoryStrings.DetailsFormat, Entry.Width, Entry.Height, FormatSize(Entry.SizeBytes));

    public string AccessibleName => string.Format(CultureInfo.CurrentCulture, HistoryStrings.ItemName, TimeText, DetailsText);

    public bool IsSaved => !string.IsNullOrEmpty(Entry.SavedPath);

    public string? SavedPath => Entry.SavedPath;

    public bool IsUploaded => Entry.Cloud is not null;

    public bool IsLinkExpired => Entry.Cloud?.ExpiresAt is { } expires && expires <= _now;

    /// <summary>The link can be copied (uploaded and not expired).</summary>
    public bool HasLiveLink => IsUploaded && !IsLinkExpired;

    public string? LinkUrl => Entry.Cloud?.Url;

    public string? ExpiryText => Entry.Cloud switch
    {
        null => null,
        { ExpiresAt: { } expires } when expires <= _now => string.Format(CultureInfo.CurrentCulture, HistoryStrings.LinkExpired, FormatDate(expires)),
        { ExpiresAt: { } expires } => string.Format(CultureInfo.CurrentCulture, HistoryStrings.LinkExpires, FormatDate(expires)),
        { } link => string.Format(CultureInfo.CurrentCulture, HistoryStrings.LinkUploaded, FormatDate(link.UploadedAt)),
    };

    public string UploadButtonText => HasLiveLink ? HistoryStrings.CopyLink : HistoryStrings.Upload;

    public string UploadButtonToolTip => HasLiveLink ? HistoryStrings.CopyLinkToolTip : HistoryStrings.UploadToolTip;

    /// <summary>The thumbnail; reading it the first time asks the host to load it (only visible items are realized).</summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (_thumbnail is null && !_thumbnailRequested)
            {
                _thumbnailRequested = true;
                _host.RequestThumbnail(this);
            }

            return _thumbnail;
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyImageCommand), nameof(ReEditCommand), nameof(OpenLocationCommand), nameof(UploadOrCopyLinkCommand), nameof(DeleteRemoteCommand), nameof(DeleteCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorText { get; set; }

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    internal static string FormatSize(long bytes) => bytes < 1024 * 1024
        ? string.Format(CultureInfo.CurrentCulture, HistoryStrings.SizeKilobytes, Math.Max(1, Math.Round(bytes / 1024.0)))
        : string.Format(CultureInfo.CurrentCulture, HistoryStrings.SizeMegabytes, bytes / (1024.0 * 1024.0));

    /// <summary>Show a newer version of the entry (for example after uploading or deleting the remote copy).</summary>
    internal void Update(HistoryEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var changed = entry != Entry || now != _now;
        Entry = entry;
        _now = now;
        if (!changed)
        {
            return;
        }

        OnPropertyChanged(string.Empty);
        DeleteRemoteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Set the loaded thumbnail. The caller owns the bitmap and disposes it after clearing it here.</summary>
    internal void SetThumbnail(Bitmap? bitmap)
    {
        if (ReferenceEquals(_thumbnail, bitmap))
        {
            return;
        }

        _thumbnail = bitmap;
        if (bitmap is null)
        {
            // Allow a reload when the item becomes visible again.
            _thumbnailRequested = false;
        }

        OnPropertyChanged(nameof(Thumbnail));
    }

    /// <summary>Forget a pending request that did not produce a thumbnail (for example cancelled at close).</summary>
    internal void ResetThumbnailRequest() => _thumbnailRequested = _thumbnail is not null;

    private static string FormatDate(DateTimeOffset value) => value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private bool CanRun() => !IsBusy;

    private bool CanDeleteRemote() => !IsBusy && IsUploaded;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task CopyImageAsync() => _host.CopyImageAsync(this);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ReEditAsync() => _host.ReEditAsync(this);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task OpenLocationAsync() => _host.OpenLocationAsync(this);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task UploadOrCopyLinkAsync() => _host.UploadOrCopyLinkAsync(this);

    [RelayCommand(CanExecute = nameof(CanDeleteRemote))]
    private Task DeleteRemoteAsync() => _host.DeleteRemoteAsync(this);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task DeleteAsync() => _host.DeleteAsync(this);
}
