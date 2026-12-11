using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

internal sealed partial class AboutWindow : Window
{
    public AboutWindow()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public AboutWindow(AboutViewModel viewModel)
        : this()
    {
        DataContext = viewModel;
    }
}
