using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Beam.UI.Views;

internal sealed partial class SettingsHotkeysView : UserControl
{
    public SettingsHotkeysView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
