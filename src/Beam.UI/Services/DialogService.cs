using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.UI.Resources;
using Beam.UI.ViewModels;
using Beam.UI.Views;

namespace Beam.UI.Services;

/// <summary>
/// Modal dialogs. With an owner (an overlay or Beam window) dialogs are owned and therefore stay above the
/// topmost overlay; without one they are shown topmost and centered.
/// </summary>
internal sealed class DialogService : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText, Window? owner = null)
    {
        var dialog = new MessageDialog(title, message, confirmText, cancelText);
        await ShowAsync(dialog, owner);
        return dialog.Result;
    }

    public Task AlertAsync(string title, string message, Window? owner = null) =>
        ShowAsync(new MessageDialog(title, message, Strings.Ok, null), owner);

    public async Task<HistoryEntry?> ConfirmUploadAsync(Bitmap preview, CloudLinkPolicy? policy, Func<CancellationToken, Task<HistoryEntry>> upload, Window? owner = null)
    {
        var viewModel = new UploadConfirmViewModel(preview, policy, upload);
        await ShowAsync(new UploadConfirmWindow(viewModel), owner);
        return viewModel.Result;
    }

    private static Task ShowAsync(Window dialog, Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            return dialog.ShowDialog(owner);
        }

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Topmost = true;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Show();
        dialog.Activate();
        return closed.Task;
    }
}
