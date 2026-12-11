using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beam.UI.Resources;
using Beam.UI.Views;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>HIS-03 history window: initial load, keyboard shortcuts on the list and accessible names.</summary>
public sealed class HistoryWindowTests
{
    [AvaloniaFact]
    public async Task Opening_loads_the_history_and_selects_the_newest_entry()
    {
        await using var host = new HistoryTestHost();
        host.ImageFactory = _ => HistoryTestImages.CreateBitmap();
        host.Seed("a", minutesAgo: 1);
        host.Seed("b", minutesAgo: 2);
        var vm = host.CreateViewModel();
        var window = new HistoryWindow(vm);
        window.Show();
        try
        {
            await SettingsTestWait.UntilAsync(() => vm.HasLoaded && vm.SelectedItem is not null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Assert.Equal("a", vm.SelectedItem?.Id);
            Assert.Equal(HistoryStrings.WindowTitle, window.Title);
            await vm.WhenThumbnailsLoadedAsync();
            Assert.True(vm.CachedThumbnailCount > 0);
            Assert.NotNull(window.CaptureRenderedFrame());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Keyboard_shortcuts_copy_re_edit_and_delete_the_selected_entry()
    {
        await using var host = new HistoryTestHost();
        host.Seed("a", minutesAgo: 1);
        host.Seed("b", minutesAgo: 2);
        var vm = host.CreateViewModel();
        var window = new HistoryWindow(vm);
        window.Show();
        try
        {
            await SettingsTestWait.UntilAsync(() => vm.HasLoaded && vm.SelectedItem is not null);
            Dispatcher.UIThread.RunJobs();

            window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
            await SettingsTestWait.UntilAsync(() => host.Clipboard.Image is not null);

            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await SettingsTestWait.UntilAsync(() => host.Launcher.ReEdited.Count == 1);
            Assert.Equal("a", host.Launcher.ReEdited[0].Id);

            window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
            await SettingsTestWait.UntilAsync(() => vm.Items.Count == 1 && !vm.IsLoading);

            Assert.Equal(new[] { "a" }, host.Store.Removed);
            Assert.Equal("b", vm.SelectedItem?.Id);

            // Focus followed the selection to the remaining entry, so the shortcuts keep working.
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await SettingsTestWait.UntilAsync(() => host.Launcher.ReEdited.Count == 2);
            Assert.Equal("b", host.Launcher.ReEdited[1].Id);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Entries_and_thumbnails_have_accessible_names()
    {
        await using var host = new HistoryTestHost();
        host.ImageFactory = _ => HistoryTestImages.CreateBitmap();
        host.Seed("a", minutesAgo: 1, width: 800, height: 450);
        var vm = host.CreateViewModel();
        var window = new HistoryWindow(vm);
        window.Show();
        try
        {
            await SettingsTestWait.UntilAsync(() => vm.HasLoaded && vm.SelectedItem is not null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var entry = window.GetVisualDescendants().OfType<ListBoxItem>().Single();
            var name = ControlAutomationPeer.CreatePeerForElement(entry).GetName();
            Assert.Equal(vm.Items[0].AccessibleName, name);
            Assert.Contains(vm.Items[0].TimeText, name, StringComparison.Ordinal);
            Assert.Contains("800", name, StringComparison.Ordinal);
            var thumbnail = entry.GetVisualDescendants().OfType<Image>().Single();
            Assert.Equal(HistoryStrings.ThumbnailName, ControlAutomationPeer.CreatePeerForElement(thumbnail).GetName());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task An_empty_history_renders_the_empty_state()
    {
        await using var host = new HistoryTestHost();
        var vm = host.CreateViewModel();
        var window = new HistoryWindow(vm);
        window.Show();
        try
        {
            await SettingsTestWait.UntilAsync(() => vm.HasLoaded);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsEmpty);
            Assert.NotNull(window.CaptureRenderedFrame());
        }
        finally
        {
            window.Close();
        }
    }
}
