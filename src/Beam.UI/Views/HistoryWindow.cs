using Avalonia.Controls;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

internal sealed class HistoryWindow : Window
{
    public HistoryWindow(HistoryViewModel viewModel)
    {
        DataContext = viewModel;
    }
}
