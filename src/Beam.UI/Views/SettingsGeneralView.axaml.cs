using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Beam.UI.Views;

internal sealed partial class SettingsGeneralView : UserControl
{
    public SettingsGeneralView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
