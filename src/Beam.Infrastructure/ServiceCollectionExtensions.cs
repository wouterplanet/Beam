using Beam.Core.Cloud;
using Beam.Core.Diagnostics;
using Beam.Core.Export;
using Beam.Core.History;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Core.Updates;
using Beam.Infrastructure.Capture;
using Beam.Infrastructure.Clipboard;
using Beam.Infrastructure.Cloud;
using Beam.Infrastructure.Diagnostics;
using Beam.Infrastructure.Hotkeys;
using Beam.Infrastructure.Maintenance;
using Beam.Infrastructure.Notifications;
using Beam.Infrastructure.Security;
using Beam.Infrastructure.Sharing;
using Beam.Infrastructure.Shell;
using Beam.Infrastructure.Storage;
using Beam.Infrastructure.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace Beam.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Register Windows implementations of the Core platform contracts plus Core services.</summary>
    public static IServiceCollection AddBeamInfrastructure(this IServiceCollection services, AppPaths paths)
    {
        services.AddSingleton(paths);
        services.AddSingleton<IAppPaths>(paths);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton(_ => CloudProviderFactory.CreateHttpClient());

        services.AddSingleton<ISettingsStore, JsonSettingsStore>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<IHistoryStore, JsonHistoryStore>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<ExportService>();

        services.AddSingleton<IScreenCaptureService, GdiScreenCaptureService>();
        services.AddSingleton<IDisplayLayout, Win32DisplayLayout>();
        services.AddSingleton<IUiElementLocator, UiaElementLocator>();
        services.AddSingleton<IClipboardService, Win32ClipboardService>();
        services.AddSingleton<IHotkeyService, Win32HotkeyService>();
        services.AddSingleton<INotificationService, ToastNotificationService>();
        services.AddSingleton<IShareService, WindowsShareService>();
        services.AddSingleton<IFileLauncher, ShellFileLauncher>();
        services.AddSingleton<IStartupRegistration>(_ => new RunKeyStartupRegistration());
        services.AddSingleton<IDesktopShortcutService>(_ => new DesktopShortcutService());
        services.AddSingleton<ICredentialStore>(_ => new WindowsCredentialStore());

        services.AddSingleton<ICloudProviderFactory, CloudProviderFactory>();
        services.AddSingleton<CloudShareService>();
        services.AddSingleton<IUpdateChecker, GitHubUpdateChecker>();
        services.AddSingleton<ICrashReportStore, FileCrashReportStore>();
        services.AddSingleton<ICrashReportSubmitter, HttpCrashReportSubmitter>();
        services.AddSingleton<UninstallCleaner>();
        return services;
    }
}
