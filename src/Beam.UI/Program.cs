using Avalonia;
using Beam.Infrastructure.Ipc;
using Beam.Infrastructure.Logging;
using Beam.Infrastructure.Maintenance;
using Beam.Infrastructure.Native;
using Beam.Infrastructure.Security;
using Beam.Infrastructure.Shell;
using Beam.Infrastructure.Storage;
using Beam.UI.Services;
using Microsoft.Extensions.Logging;

namespace Beam.UI;

internal static class Program
{
    private static readonly TimeSpan ForwardTimeout = TimeSpan.FromSeconds(3);

    [STAThread]
    public static int Main(string[] args)
    {
        var commandLine = CommandLine.Parse(args);
        var paths = new AppPaths();
        using var fileLogger = new FileLoggerProvider(paths.LogsDirectory, LogLevel.Information);
        using var loggerFactory = LoggerFactory.Create(b => b.AddProvider(fileLogger).SetMinimumLevel(LogLevel.Information));
        var logger = loggerFactory.CreateLogger("Beam");

        if (commandLine.UninstallCleanup)
        {
            return RunUninstallCleanup(paths, loggerFactory);
        }

        // CAP-07: a second launch forwards its arguments to the running instance and exits.
        using var instance = new SingleInstanceCoordinator(loggerFactory.CreateLogger<SingleInstanceCoordinator>(), scope: paths.DataDirectory);
        if (!instance.TryBecomePrimary())
        {
            WindowInterop.AllowAnyProcessToSetForeground();
            var forwarded = args.Length > 0 ? args : ["--settings"];
            var sent = instance.SendToPrimaryAsync(forwarded, ForwardTimeout).GetAwaiter().GetResult();
            logger.LogInformation("Forwarded {Count} argument(s) to the running instance: {Sent}", forwarded.Length, sent);
            return sent ? 0 : 1;
        }

        if (commandLine.Action == StartupAction.Exit)
        {
            return 0;
        }

        logger.LogInformation("Beam {Version} starting ({Arch}, portable: {Portable})", AppInfo.Version, System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture, paths.IsPortable);
        using var runtime = new AppRuntime(paths, fileLogger, commandLine, instance);
        try
        {
            BuildAvaloniaApp(runtime).StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
            return 0;
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Beam terminated unexpectedly");
            runtime.RecordCrash(ex);
            return 2;
        }
    }

    /// <summary>Used by the Avalonia previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(null);

    private static AppBuilder BuildAvaloniaApp(AppRuntime? runtime) =>
        AppBuilder.Configure(() => new App { Runtime = runtime })
            .UsePlatformDetect()
            .LogToTrace();

    private static int RunUninstallCleanup(AppPaths paths, ILoggerFactory loggerFactory)
    {
        var cleaner = new UninstallCleaner(paths, new WindowsCredentialStore(), new DesktopShortcutService(), loggerFactory.CreateLogger<UninstallCleaner>());
        var result = cleaner.Run();
        return result.Errors.Count == 0 ? 0 : 3;
    }
}
