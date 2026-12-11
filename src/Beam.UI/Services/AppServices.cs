using Beam.Infrastructure;
using Beam.Infrastructure.Storage;
using Beam.UI.Capture;
using Beam.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Services;

/// <summary>Composition root (TEC-01): Core and Infrastructure services plus UI services and view models.</summary>
internal static class AppServices
{
    public static ServiceProvider Build(AppPaths paths, ILoggerProvider fileLogger)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(fileLogger).SetMinimumLevel(LogLevel.Information));
        services.AddBeamInfrastructure(paths);

        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<WindowManager>();
        services.AddSingleton<IWindowManager>(sp => sp.GetRequiredService<WindowManager>());
        services.AddSingleton<ShareHost>();
        services.AddSingleton(sp => new CaptureServices(
            sp.GetRequiredService<Core.Settings.SettingsService>(),
            sp.GetRequiredService<Core.Export.ExportService>(),
            sp.GetRequiredService<Core.Cloud.CloudShareService>(),
            sp.GetRequiredService<Core.Platform.IShareService>(),
            sp.GetRequiredService<Core.Platform.INotificationService>(),
            sp.GetRequiredService<Core.Platform.IUiElementLocator>(),
            sp.GetRequiredService<Core.Platform.IDisplayLayout>(),
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<Core.Platform.IFileLauncher>(),
            sp.GetRequiredService<ShareHost>(),
            sp.GetRequiredService<ILogger<CaptureSession>>()));
        services.AddSingleton<CaptureCoordinator>();
        services.AddSingleton<ICaptureLauncher>(sp => sp.GetRequiredService<CaptureCoordinator>());
        services.AddSingleton<HotkeyManager>();
        services.AddSingleton<TrayService>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<CrashHandler>();
        services.AddSingleton<SettingsApplier>();

        services.AddTransient<SettingsViewModel>();
        services.AddTransient<HistoryViewModel>();
        services.AddTransient<AboutViewModel>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
