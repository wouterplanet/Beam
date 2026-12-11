using Avalonia.Controls;
using Beam.Infrastructure.Native;
using Beam.UI.ViewModels;
using Beam.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Beam.UI.Services;

/// <summary>
/// Opens Beam's single-instance windows (settings, history, about). While a capture overlay is open the windows
/// are shown topmost so they stay usable above it (HIS-03 history from the overlay toolbar).
/// </summary>
internal sealed class WindowManager : IWindowManager
{
    private readonly IServiceProvider _services;
    private SettingsWindow? _settings;
    private HistoryWindow? _history;
    private AboutWindow? _about;
    private bool _overlayActive;

    public WindowManager(IServiceProvider services)
    {
        _services = services;
    }

    public bool OverlayActive
    {
        get => _overlayActive;
        set
        {
            _overlayActive = value;
            foreach (var window in OpenWindows())
            {
                window.Topmost = value;
            }
        }
    }

    public void ShowSettings(SettingsSection section = SettingsSection.General)
    {
        _settings ??= Track(new SettingsWindow(CreateViewModel<SettingsViewModel>()), () => _settings = null);
        _settings.ShowSection(section);
        Present(_settings);
    }

    public void ShowHistory()
    {
        _history ??= Track(new HistoryWindow(CreateViewModel<HistoryViewModel>()), () => _history = null);
        Present(_history);
    }

    public void ShowAbout()
    {
        _about ??= Track(new AboutWindow(CreateViewModel<AboutViewModel>()), () => _about = null);
        Present(_about);
    }

    public void CloseAll()
    {
        foreach (var window in OpenWindows().ToList())
        {
            window.Close();
        }
    }

    // Window view models are disposed by Track when their window closes. Resolving disposable transients from the
    // root provider would keep every instance alive until app shutdown, so they are created outside its tracking.
    private T CreateViewModel<T>()
        where T : class => ActivatorUtilities.CreateInstance<T>(_services);

    private static T Track<T>(T window, Action onClosed)
        where T : Window
    {
        window.Closed += (_, _) =>
        {
            onClosed();
            (window.DataContext as IDisposable)?.Dispose();
        };
        return window;
    }

    private IEnumerable<Window> OpenWindows()
    {
        if (_settings is not null)
        {
            yield return _settings;
        }

        if (_history is not null)
        {
            yield return _history;
        }

        if (_about is not null)
        {
            yield return _about;
        }
    }

    private void Present(Window window)
    {
        window.Topmost = _overlayActive;
        if (!window.IsVisible)
        {
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
        WindowInterop.BringToForeground(window.TryGetPlatformHandle()?.Handle ?? 0);
    }
}
