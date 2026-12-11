using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.UI.Resources;
using Beam.UI.Services;
using Beam.UI.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>HIS-03..HIS-05: the history list and its per-entry actions.</summary>
public sealed class HistoryViewModelTests
{
    [AvaloniaFact]
    public async Task Entries_are_listed_newest_first()
    {
        await using var host = new HistoryTestHost();
        host.Seed("old", minutesAgo: 60);
        host.Seed("new", minutesAgo: 1);
        host.Seed("mid", minutesAgo: 30);
        var vm = host.CreateViewModel();

        await vm.LoadAsync();

        Assert.Equal(new[] { "new", "mid", "old" }, vm.Items.Select(i => i.Id));
        Assert.True(vm.HasLoaded);
        Assert.False(vm.IsLoading);
        Assert.False(vm.IsEmpty);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, HistoryStrings.CountFormat, 3), vm.CountText);
        var item = vm.Items[0];
        Assert.False(item.IsSaved);
        Assert.False(item.IsUploaded);
        Assert.Null(item.ExpiryText);
        Assert.Equal(HistoryStrings.Upload, item.UploadButtonText);
        Assert.False(item.DeleteRemoteCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task An_empty_history_shows_the_empty_state()
    {
        await using var host = new HistoryTestHost();
        var vm = host.CreateViewModel();
        Assert.False(vm.IsEmpty);

        await vm.LoadAsync();

        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Items);
        Assert.False(vm.CopySelectedCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task A_load_failure_is_shown_and_refresh_recovers()
    {
        await using var host = new HistoryTestHost();
        host.Store.LoadError = new IOException("The index is locked.");
        var vm = host.CreateViewModel();

        await vm.LoadAsync();

        Assert.Equal(HistoryStrings.LoadFailed, vm.LoadError);
        Assert.True(vm.HasLoadError);
        Assert.False(vm.IsEmpty);

        host.Store.LoadError = null;
        host.Seed("a", minutesAgo: 1);
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Null(vm.LoadError);
        Assert.Single(vm.Items);
    }

    [AvaloniaFact]
    public async Task Store_changes_refresh_the_list()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 5);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();

        var entry = new HistoryEntry { Id = "b", FileName = "b.png", CreatedAt = host.Clock.Now, Width = 4, Height = 3 };
        await host.Store.AddAsync(HistoryTestImages.CreatePng(4, 3), entry);

        await SettingsTestWait.UntilAsync(() => vm.Items.Count == 2 && !vm.IsLoading);
        Assert.Equal("b", vm.Items[0].Id);
    }

    [AvaloniaFact]
    public async Task Delete_requires_confirmation_and_selects_the_next_entry()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 1);
        host.Seed("b", minutesAgo: 2);
        host.Seed("c", minutesAgo: 3);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        vm.SelectedItem = vm.Items[1];

        host.Dialogs.ConfirmResult = false;
        await vm.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.Items.Count);
        Assert.Empty(host.Store.Removed);
        Assert.Equal(HistoryStrings.DeleteTitle, Assert.Single(host.Dialogs.Confirmations).Title);

        host.Dialogs.ConfirmResult = true;
        await vm.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "b" }, host.Store.Removed);
        Assert.Equal(new[] { "a", "c" }, vm.Items.Select(i => i.Id));
        Assert.Equal("c", vm.SelectedItem?.Id);
        Assert.Equal(HistoryStrings.StatusDeleted, vm.StatusMessage);
        await SettingsTestWait.UntilAsync(() => !vm.IsLoading);
        Assert.Equal(new[] { "a", "c" }, vm.Items.Select(i => i.Id));
    }

    [AvaloniaFact]
    public async Task Copy_image_puts_the_saved_png_on_the_clipboard()
    {
        await using var host = new HistoryTestHost();
        var entry = host.Seed("a", minutesAgo: 1, width: 4, height: 3);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];

        await item.CopyImageCommand.ExecuteAsync(null);

        Assert.Same(item, vm.SelectedItem);
        Assert.Equal(4, host.Clipboard.Image?.Width);
        Assert.Equal(3, host.Clipboard.Image?.Height);
        Assert.Equal(await File.ReadAllBytesAsync(host.Store.GetImagePath(entry)), host.Clipboard.Png);
        Assert.Equal(HistoryStrings.StatusImageCopied, vm.StatusMessage);
        Assert.Contains(host.Notifications.Shown, n => n.Kind == NotificationKind.Success);
        Assert.False(item.IsBusy);
        Assert.Null(item.ErrorText);
    }

    [AvaloniaFact]
    public async Task Copy_failures_are_shown_on_the_entry()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 1);
        var missing = host.Seed("missing", minutesAgo: 2);
        var logger = new SettingsRecordingLogger<HistoryViewModel>();
        var vm = host.CreateViewModel(logger);
        await vm.LoadAsync();
        File.Delete(host.Store.GetImagePath(missing));

        host.Clipboard.Unavailable = true;
        await vm.Items[0].CopyImageCommand.ExecuteAsync(null);
        Assert.Equal(Strings.CopyFailed, vm.Items[0].ErrorText);
        Assert.True(vm.Items[0].HasError);

        host.Clipboard.Unavailable = false;
        await vm.Items[1].CopyImageCommand.ExecuteAsync(null);
        Assert.Equal(HistoryStrings.ErrorFileMissing, vm.Items[1].ErrorText);
        Assert.Equal(HistoryStrings.StatusFileMissing, vm.StatusMessage);
        Assert.Contains(logger.Lines, l => l.Contains("missing", StringComparison.Ordinal) && l.Contains("no longer exists", StringComparison.Ordinal));
        Assert.False(vm.Items[1].IsBusy);
        Assert.Null(host.Clipboard.Image);
    }

    [AvaloniaFact]
    public async Task Refresh_drops_entries_whose_file_was_deleted_outside_Beam()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 1);
        var gone = host.Seed("gone", minutesAgo: 2);
        host.Seed("never-written", minutesAgo: 3, writeFile: false);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        Assert.Equal(new[] { "a", "gone" }, vm.Items.Select(i => i.Id));

        File.Delete(host.Store.GetImagePath(gone));
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("a", Assert.Single(vm.Items).Id);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, HistoryStrings.CountFormat, 1), vm.CountText);
        Assert.Empty(host.Store.Removed);
    }

    [AvaloniaFact]
    public async Task Actions_on_an_entry_whose_file_vanished_explain_why_they_failed()
    {
        await using var host = new HistoryTestHost();
        host.CloudFactory.Provider = new SettingsFakeCloudProvider();
        var entry = host.Seed("a", minutesAgo: 1);
        var logger = new SettingsRecordingLogger<HistoryViewModel>();
        var vm = host.CreateViewModel(logger);
        await vm.LoadAsync();
        var item = vm.Items[0];
        File.Delete(host.Store.GetImagePath(entry));

        await item.ReEditCommand.ExecuteAsync(null);
        Assert.Empty(host.Launcher.ReEdited);
        Assert.Equal(HistoryStrings.StatusFileMissing, vm.StatusMessage);
        Assert.Equal(HistoryStrings.ErrorFileMissing, item.ErrorText);

        vm.StatusMessage = null;
        await item.UploadOrCopyLinkCommand.ExecuteAsync(null);
        Assert.Equal(0, host.Dialogs.UploadDialogs);
        Assert.Equal(HistoryStrings.StatusFileMissing, vm.StatusMessage);

        vm.StatusMessage = null;
        await item.OpenLocationCommand.ExecuteAsync(null);
        Assert.Empty(host.Files.Selected);
        Assert.Equal(HistoryStrings.StatusFileMissing, vm.StatusMessage);
        Assert.Equal(3, logger.Lines.Count(l => l.Contains("no longer exists", StringComparison.Ordinal)));
    }

    [AvaloniaFact]
    public async Task Open_location_prefers_the_saved_copy_and_falls_back_to_the_history_copy()
    {
        await using var host = new HistoryTestHost();
        var savedFile = Path.Combine(host.Directory, "saved-copy.png");
        await File.WriteAllBytesAsync(savedFile, HistoryTestImages.CreatePng(2, 2));
        host.Seed("saved", minutesAgo: 1, savedPath: savedFile);
        var moved = host.Seed("moved", minutesAgo: 2, savedPath: Path.Combine(host.Directory, "gone.png"));
        var missing = host.Seed("missing", minutesAgo: 3);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        File.Delete(host.Store.GetImagePath(missing));

        Assert.True(vm.Items[0].IsSaved);
        await vm.Items[0].OpenLocationCommand.ExecuteAsync(null);
        await vm.Items[1].OpenLocationCommand.ExecuteAsync(null);
        await vm.Items[2].OpenLocationCommand.ExecuteAsync(null);

        Assert.Equal(new[] { savedFile, host.Store.GetImagePath(moved) }, host.Files.Selected);
        Assert.Equal(HistoryStrings.ErrorFileMissing, vm.Items[2].ErrorText);
    }

    [AvaloniaFact]
    public async Task Re_edit_keeps_the_entry_busy_until_the_editor_has_opened()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 1);
        host.Launcher.ReEditGate = new TaskCompletionSource();
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];
        vm.SelectedItem = item;

        var reEdit = vm.ReEditSelectedCommand.ExecuteAsync(null);

        Assert.True(item.IsBusy);
        Assert.False(item.CopyImageCommand.CanExecute(null));
        Assert.False(item.DeleteCommand.CanExecute(null));
        Assert.False(vm.DeleteSelectedCommand.CanExecute(null));
        Assert.False(vm.CopySelectedCommand.CanExecute(null));

        host.Launcher.ReEditGate.SetResult();
        await reEdit;

        Assert.False(item.IsBusy);
        Assert.True(vm.DeleteSelectedCommand.CanExecute(null));
        Assert.Equal("a", Assert.Single(host.Launcher.ReEdited).Id);
    }

    [AvaloniaFact]
    public async Task A_live_link_is_copied_without_uploading_again()
    {
        await using var host = new HistoryTestHost();
        var link = host.Link(TimeSpan.FromDays(3));
        host.Seed("a", minutesAgo: 1, cloud: link);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];

        Assert.True(item.HasLiveLink);
        Assert.Equal(HistoryStrings.CopyLink, item.UploadButtonText);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, HistoryStrings.LinkExpires, link.ExpiresAt!.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
            item.ExpiryText);

        await item.UploadOrCopyLinkCommand.ExecuteAsync(null);

        Assert.Equal(link.Url, host.Clipboard.Text);
        Assert.Equal(0, host.Dialogs.UploadDialogs);
        Assert.Equal(Strings.LinkCopied, vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task An_expired_link_offers_a_new_upload()
    {
        await using var host = new HistoryTestHost();
        var link = host.Link(TimeSpan.FromDays(-1));
        host.Seed("a", minutesAgo: 1, cloud: link);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];

        Assert.True(item.IsUploaded);
        Assert.True(item.IsLinkExpired);
        Assert.False(item.HasLiveLink);
        Assert.Equal(HistoryStrings.Upload, item.UploadButtonText);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, HistoryStrings.LinkExpired, link.ExpiresAt!.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
            item.ExpiryText);
        Assert.True(item.DeleteRemoteCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Uploading_without_cloud_configuration_offers_to_open_settings()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 1);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();

        host.Dialogs.ConfirmResult = false;
        await vm.Items[0].UploadOrCopyLinkCommand.ExecuteAsync(null);
        Assert.Empty(host.Windows.SettingsShown);

        host.Dialogs.ConfirmResult = true;
        await vm.Items[0].UploadOrCopyLinkCommand.ExecuteAsync(null);

        Assert.Equal(new[] { SettingsSection.Cloud }, host.Windows.SettingsShown);
        Assert.All(host.Dialogs.Confirmations, c => Assert.Equal(Strings.CloudNotConfiguredTitle, c.Title));
        Assert.Equal(0, host.Dialogs.UploadDialogs);
    }

    [AvaloniaFact]
    public async Task Uploading_an_entry_requires_the_preview_confirmation_and_copies_the_link()
    {
        await using var host = new HistoryTestHost();
        var provider = new SettingsFakeCloudProvider { ExpiresAt = host.Clock.Now.AddDays(7) };
        host.CloudFactory.Provider = provider;
        host.ImageFactory = _ => HistoryTestImages.CreateBitmap(8, 5);
        var entry = host.Seed("a", minutesAgo: 1, width: 4, height: 3);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];

        host.Dialogs.RunUpload = false;
        await item.UploadOrCopyLinkCommand.ExecuteAsync(null);
        Assert.Empty(provider.Uploads);
        Assert.False(item.IsUploaded);

        host.Dialogs.RunUpload = true;
        await item.UploadOrCopyLinkCommand.ExecuteAsync(null);

        Assert.Equal(2, host.Dialogs.UploadDialogs);
        Assert.Equal(provider.LinkPolicy, host.Dialogs.LastUploadPolicy);
        Assert.Equal(new Avalonia.PixelSize(8, 5), host.Dialogs.LastPreviewSize);
        var request = host.ImageRequests.Last();
        Assert.Equal(host.Store.GetImagePath(entry), request.Path);
        Assert.True(request.MaxWidth > HistoryViewModel.ThumbnailMaxWidth);

        var uploaded = PngCodec.Decode(Assert.Single(provider.Uploads));
        Assert.Equal(4, uploaded.Width);
        Assert.Equal(3, uploaded.Height);
        Assert.Equal(provider.Url, host.Clipboard.Text);
        Assert.True(item.HasLiveLink);
        Assert.Equal(provider.Url, item.LinkUrl);
        Assert.Equal(HistoryStrings.CopyLink, item.UploadButtonText);
        Assert.Equal(provider.Url, host.Store.Find("a")?.Cloud?.Url);
        Assert.Contains(host.Notifications.Shown, n => n.Title == Strings.UploadSucceededTitle);
    }

    [AvaloniaFact]
    public async Task Deleting_the_remote_copy_requires_confirmation_and_keeps_the_local_entry()
    {
        await using var host = new HistoryTestHost();
        var provider = new SettingsFakeCloudProvider();
        host.CloudFactory.Provider = provider;
        host.Seed("a", minutesAgo: 1, cloud: host.Link(TimeSpan.FromDays(3)));
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];

        host.Dialogs.ConfirmResult = false;
        await item.DeleteRemoteCommand.ExecuteAsync(null);
        Assert.Empty(provider.Deleted);
        Assert.True(item.IsUploaded);

        host.Dialogs.ConfirmResult = true;
        await item.DeleteRemoteCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "i/existing.png" }, provider.Deleted);
        Assert.False(item.IsUploaded);
        Assert.False(item.DeleteRemoteCommand.CanExecute(null));
        Assert.Null(host.Store.Find("a")?.Cloud);
        Assert.NotNull(host.Store.Find("a"));
        Assert.Equal(HistoryStrings.StatusRemoteDeleted, vm.StatusMessage);
        Assert.All(host.Dialogs.Confirmations, c => Assert.Equal(HistoryStrings.DeleteRemoteTitle, c.Title));
    }

    [AvaloniaFact]
    public async Task Remote_delete_errors_are_explained_on_the_entry()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 1, cloud: host.Link(TimeSpan.FromDays(3)));
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];

        await item.DeleteRemoteCommand.ExecuteAsync(null);
        Assert.Equal(Strings.CloudNotConfiguredMessage, item.ErrorText);

        host.CloudFactory.Provider = new SettingsFakeCloudProvider { DeleteError = new CloudException(CloudErrorKind.Unauthorized, "401") };
        await item.DeleteRemoteCommand.ExecuteAsync(null);

        Assert.Equal(Strings.UploadErrorUnauthorized, item.ErrorText);
        Assert.True(item.IsUploaded);
        Assert.False(item.IsBusy);
    }

    [AvaloniaFact]
    public async Task Thumbnails_load_once_and_are_released_when_the_entry_is_deleted()
    {
        await using var host = new HistoryTestHost();
        host.ImageFactory = _ => HistoryTestImages.CreateBitmap();
        host.Seed("a", minutesAgo: 1);
        host.Seed("b", minutesAgo: 2);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();
        var item = vm.Items[0];

        _ = item.Thumbnail;
        await vm.WhenThumbnailsLoadedAsync();

        Assert.NotNull(item.Thumbnail);
        Assert.NotNull(item.Thumbnail);
        var request = Assert.Single(host.ImageRequests);
        Assert.Equal(HistoryViewModel.ThumbnailMaxWidth, request.MaxWidth);
        Assert.Equal(HistoryViewModel.ThumbnailMaxHeight, request.MaxHeight);
        Assert.Equal(1, vm.CachedThumbnailCount);

        await item.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(0, vm.CachedThumbnailCount);
        Assert.Null(item.Thumbnail);
    }

    [AvaloniaFact]
    public async Task Unreadable_images_only_lose_their_thumbnail()
    {
        await using var host = new HistoryTestHost();
        host.ImageFactory = _ => throw new InvalidDataException("Not a PNG.");
        host.Seed("a", minutesAgo: 1);
        var vm = host.CreateViewModel();
        await vm.LoadAsync();

        _ = vm.Items[0].Thumbnail;
        await vm.WhenThumbnailsLoadedAsync();

        Assert.Null(vm.Items[0].Thumbnail);
        Assert.Equal(0, vm.CachedThumbnailCount);
        Assert.Null(vm.Items[0].ErrorText);
    }

    [AvaloniaFact]
    public async Task The_default_decoder_downscales_thumbnails_off_the_ui_thread()
    {
        await using var host = new HistoryTestHost();
        host.Seed("big", minutesAgo: 1, width: 480, height: 300);
        using var vm = new HistoryViewModel(host.Store, host.Cloud, host.Clipboard, host.Launcher, host.Dialogs, host.Files, host.Notifications, host.Windows, host.Clock, NullLogger<HistoryViewModel>.Instance);
        await vm.LoadAsync();

        _ = vm.Items[0].Thumbnail;
        await vm.WhenThumbnailsLoadedAsync();

        var thumbnail = vm.Items[0].Thumbnail;
        Assert.NotNull(thumbnail);
        Assert.Equal(HistoryViewModel.ThumbnailMaxWidth, thumbnail.PixelSize.Width);
        Assert.Equal(HistoryViewModel.ThumbnailMaxHeight, thumbnail.PixelSize.Height);

        vm.Dispose();
        Assert.Null(vm.Items[0].Thumbnail);
    }

    [AvaloniaFact]
    public async Task Dispose_stops_listening_to_the_store()
    {
        await using var host = new HistoryTestHost();
        var baseline = host.Store.Subscribers;
        var vm = host.CreateViewModel();
        Assert.Equal(baseline + 1, host.Store.Subscribers);

        vm.Dispose();

        Assert.Equal(baseline, host.Store.Subscribers);
    }

    [Theory]
    [InlineData(100, 50, 100)]
    [InlineData(480, 300, 240)]
    [InlineData(2000, 100, 240)]
    [InlineData(100, 1000, 15)]
    [InlineData(0, 0, 240)]
    public void Target_width_fits_the_box_without_upscaling(int width, int height, int expected) =>
        Assert.Equal(expected, HistoryViewModel.TargetWidth(width, height, 240, 150));

    [AvaloniaFact]
    public void Thumbnail_cache_disposes_the_least_recently_used_bitmaps()
    {
        var host = new HistoryCacheTestItemHost();
        using var cache = new HistoryThumbnailCache(2);
        var items = Enumerable.Range(0, 3).Select(i => new HistoryItemViewModel(new HistoryEntry { Id = "e" + i, FileName = "e" + i + ".png" }, DateTimeOffset.UnixEpoch, host)).ToList();

        foreach (var item in items)
        {
            cache.Add(item, HistoryTestImages.CreateBitmap());
        }

        Assert.Equal(2, cache.Count);
        Assert.Null(items[0].Thumbnail);
        Assert.NotNull(items[1].Thumbnail);
        Assert.NotNull(items[2].Thumbnail);
        Assert.Same(items[0], Assert.Single(host.Requested));

        cache.Dispose();

        Assert.Equal(0, cache.Count);
        Assert.Null(items[2].Thumbnail);
    }

    private sealed class HistoryCacheTestItemHost : IHistoryItemHost
    {
        public List<HistoryItemViewModel> Requested { get; } = [];

        public void RequestThumbnail(HistoryItemViewModel item) => Requested.Add(item);

        public Task CopyImageAsync(HistoryItemViewModel item) => Task.CompletedTask;

        public Task ReEditAsync(HistoryItemViewModel item) => Task.CompletedTask;

        public Task OpenLocationAsync(HistoryItemViewModel item) => Task.CompletedTask;

        public Task UploadOrCopyLinkAsync(HistoryItemViewModel item) => Task.CompletedTask;

        public Task DeleteRemoteAsync(HistoryItemViewModel item) => Task.CompletedTask;

        public Task DeleteAsync(HistoryItemViewModel item) => Task.CompletedTask;
    }
}
