using Avalonia.Controls;
using Beam.UI.Services;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

internal sealed class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        DataContext = viewModel;
    }

    public void ShowSection(SettingsSection section)
    {
        _ = section;
    }
}
