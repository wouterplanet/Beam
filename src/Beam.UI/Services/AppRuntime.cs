using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using Beam.Core.History;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Infrastructure.Ipc;
using Beam.Infrastructure.Logging;
using Beam.Infrastructure.Shell;
using Beam.Infrastructure.Storage;
using Beam.UI.Capture;
using Beam.UI.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Services;

/// <summary>Application lifetime: builds the container, starts tray, hotkeys and IPC, and executes commands.</summary>
internal sealed class AppRuntime : IDisposable
{
    private static readonly TimeSpan CrashReviewDelay = TimeSpan.FromSeconds(10);
    private readonly AppPaths _paths;
    private readonly FileLoggerProvider _fileLogger;
    private readonly CommandLine _commandLine;
    private readonly SingleInstanceCoordinator _instance;
    private ServiceProvider? _provider;
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private ILogger<AppRuntime>? _logger;
    private bool _shuttingDown;

    public AppRuntime(AppPaths paths, FileLoggerProvider fileLogger, CommandLine commandLine, SingleInstanceCoordinator instance)
    {
        _paths = paths;
        _fileLogger = fileLogger;
        _commandLine = commandLine;
        _instance = instance;
    }

    public void Start(Application app, IClassicDesktopStyleApplicationLifetime desktop)
    {
        _desktop = desktop;
        var provider = _provider = AppServices.Build(_paths, _fileLogger);
        _logger = provider.GetRequiredService<ILogger<AppRuntime>>();

        var crash = provider.GetRequiredService<CrashHandler>();
        crash.Install();
        crash.RecoverableErrorOccurred += (_, _) => provider.GetRequiredService<CaptureCoordinator>().ActiveSession?.Close();

        RegisterAppIdentity();
        provider.GetRequiredService<SettingsApplier>().Start(app);

        var tray = provider.GetRequiredService<TrayService>();
        tray.Show(app);
        tray.ExitRequested += (_, _) => Shutdown();

        provider.GetRequiredService<HotkeyManager>().Start();

        _instance.CommandReceived += (_, e) => Dispatcher.UIThread.Post(() => Execute(CommandLine.Parse(e.Args), initial: false));
        _instance.StartListening();

        var history = provider.GetRequiredService<HistoryService>();
        var notifications = provider.GetRequiredService<INotificationService>();
        history.CleanedUp += (_, e) => notifications.Show(
            NotificationKind.Info,
            Strings.HistoryCleanupTitle,
            string.Format(CultureInfo.CurrentCulture, Strings.HistoryCleanupMessage, e.RemovedCount));
        _ = Task.Run(() => history.CleanupAsync());

        provider.GetRequiredService<UpdateService>().StartBackgroundChecks();
        DispatcherTimer.RunOnce(() => _ = crash.ReviewPendingAsync(), CrashReviewDelay);

        desktop.ShutdownRequested += (_, _) => DisposeServices();
        Execute(_commandLine, initial: true);
        _logger.LogInformation("Beam started");
    }

    public void RecordCrash(Exception exception)
    {
        try
        {
            _provider?.GetService<CrashHandler>()?.Record(exception);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose() => DisposeServices();

    private void Execute(CommandLine command, bool initial)
    {
        if (_provider is null || _shuttingDown)
        {
            return;
        }

        var windows = _provider.GetRequiredService<IWindowManager>();
        var launcher = _provider.GetRequiredService<ICaptureLauncher>();
        switch (command.Action)
        {
            case StartupAction.Capture:
                launcher.StartCapture(new CaptureRequest(command.Mode, command.DelaySeconds, PreselectMonitor: command.Mode == Core.Capture.CaptureMode.Monitor));
                break;
            case StartupAction.Settings:
                windows.ShowSettings(command.Section);
                break;
            case StartupAction.History:
                windows.ShowHistory();
                break;
            case StartupAction.About:
                windows.ShowAbout();
                break;
            case StartupAction.Exit:
                Shutdown();
                break;
            default:
                // A plain launch opens Settings as Beam's main window; --background (Windows startup) stays in the tray.
                if (!command.Background)
                {
                    windows.ShowSettings();
                }
                else if (initial)
                {
                    _logger?.LogInformation("Started in the background");
                }

                break;
        }
    }

    private void Shutdown()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        _provider?.GetService<CaptureCoordinator>()?.ActiveSession?.Close();
        _provider?.GetService<WindowManager>()?.CloseAll();
        if (_provider?.GetService<SettingsService>() is { } settings)
        {
            // Persist any debounced settings change before exit.
            settings.FlushAsync().Wait(TimeSpan.FromSeconds(2));
        }

        _desktop?.Shutdown();
    }

    private void RegisterAppIdentity()
    {
        try
        {
            // Toast notifications for unpackaged apps need a registered AppUserModelID with an icon file.
            var icon = Path.Combine(_paths.DataDirectory, Infrastructure.Maintenance.UninstallCleaner.NotificationIconFile);
            if (!File.Exists(icon))
            {
                Directory.CreateDirectory(_paths.DataDirectory);
                using var source = AssetLoader.Open(new Uri("avares://Beam/Assets/beam-mark.png"));
                using var target = File.Create(icon);
                source.CopyTo(target);
            }

            AppUserModel.Register(AppInfo.ProductName, icon);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _logger?.LogWarning(ex, "Registering the notification identity failed");
        }
    }

    private void DisposeServices()
    {
        var provider = _provider;
        _provider = null;
        if (provider is null)
        {
            return;
        }

        try
        {
            _logger?.LogInformation("Beam exiting");
            provider.GetService<TrayService>()?.Dispose();
            provider.Dispose();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or AggregateException)
        {
            _logger?.LogWarning(ex, "Disposing services failed");
        }
    }
}
