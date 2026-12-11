using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Beam.UI.Views;

internal sealed partial class SettingsWatermarkView : UserControl
{
    public SettingsWatermarkView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
