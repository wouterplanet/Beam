using Avalonia;
using Avalonia.Headless;
using Beam.UI.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace Beam.UI.Tests;

/// <summary>Headless Avalonia with the real Skia renderer, so rendering and export tests use production drawing.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
