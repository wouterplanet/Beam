using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Beam.Core.History;
using Beam.Core.Platform;
using Beam.UI.Services;
using Beam.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>The tray app reopens its windows for hours; closed windows must not keep their view models alive.</summary>
public sealed class WindowManagerTests
{
    [AvaloniaFact]
    public async Task Disposable_window_view_models_are_not_resolved_from_the_root_provider()
    {
        // The root provider keeps every disposable transient it creates until shutdown, so resolving the
        // window view model from it would retain each closed History window's view model.
        await using var host = new HistoryTestHost();
        var services = new ServiceCollection();
        services.AddSingleton<IHistoryStore>(host.Store);
        services.AddSingleton(host.Cloud);
        services.AddSingleton<IClipboardService>(host.Clipboard);
        services.AddSingleton<ICaptureLauncher>(host.Launcher);
        services.AddSingleton<IDialogService>(host.Dialogs);
        services.AddSingleton<IFileLauncher>(host.Files);
        services.AddSingleton<INotificationService>(host.Notifications);
        services.AddSingleton<IClock>(host.Clock);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IWindowManager>(host.Windows);
        services.AddTransient<HistoryViewModel>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var recording = new RecordingServiceProvider(provider);
        var windows = new WindowManager(recording);

        windows.ShowHistory();
        windows.CloseAll();
        Dispatcher.UIThread.RunJobs();
        windows.ShowHistory();
        windows.CloseAll();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(typeof(IHistoryStore), recording.Requested);
        Assert.DoesNotContain(typeof(HistoryViewModel), recording.Requested);
    }

    private sealed class RecordingServiceProvider(IServiceProvider inner) : IServiceProvider
    {
        public List<Type> Requested { get; } = [];

        public object? GetService(Type serviceType)
        {
            Requested.Add(serviceType);
            return inner.GetService(serviceType);
        }
    }
}
