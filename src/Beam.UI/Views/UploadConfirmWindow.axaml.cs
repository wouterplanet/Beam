using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

internal sealed partial class UploadConfirmWindow : Window
{
    public UploadConfirmWindow()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public UploadConfirmWindow(UploadConfirmViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
        viewModel.CloseRequested += (_, _) => Close();
        Closing += (_, _) =>
        {
            // Closing the window while uploading cancels the request.
            if (viewModel.IsUploading)
            {
                viewModel.CancelCommand.Execute(null);
            }
        };
    }
}
