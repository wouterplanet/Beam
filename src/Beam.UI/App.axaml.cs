using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Beam.UI.Services;

namespace Beam.UI;

public sealed partial class App : Application
{
    internal AppRuntime? Runtime { get; init; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Beam lives in the tray; closing windows never exits the app.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Runtime?.Start(this, desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
