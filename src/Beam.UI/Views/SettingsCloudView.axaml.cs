using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Beam.UI.Views;

internal sealed partial class SettingsCloudView : UserControl
{
    public SettingsCloudView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
