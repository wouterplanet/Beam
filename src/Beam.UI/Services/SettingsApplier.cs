using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Services;

/// <summary>Applies settings with system side effects: theme (UX-02) and Windows startup (CAP-05).</summary>
internal sealed class SettingsApplier : IDisposable
{
    private readonly SettingsService _settings;
    private readonly IStartupRegistration _startup;
    private readonly ILogger<SettingsApplier> _logger;
    private Application? _app;

    public SettingsApplier(SettingsService settings, IStartupRegistration startup, ILogger<SettingsApplier> logger)
    {
        _settings = settings;
        _startup = startup;
        _logger = logger;
    }

    public static ThemeVariant ToVariant(ThemePreference theme) => theme switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    public void Start(Application app)
    {
        _app = app;
        app.RequestedThemeVariant = ToVariant(_settings.Current.Theme);
        SyncStartup(_settings.Current.StartWithWindows);
        _settings.Changed += OnChanged;
    }

    public void Dispose() => _settings.Changed -= OnChanged;

    private void OnChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Theme != e.Current.Theme)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_app is not null)
                {
                    _app.RequestedThemeVariant = ToVariant(e.Current.Theme);
                }
            });
        }

        if (e.Previous.StartWithWindows != e.Current.StartWithWindows)
        {
            SyncStartup(e.Current.StartWithWindows);
        }
    }

    private void SyncStartup(bool enabled)
    {
        try
        {
            // Also repairs the Run value when a portable Beam.exe was moved.
            if (_startup.IsEnabled != enabled)
            {
                _startup.SetEnabled(enabled);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            _logger.LogWarning(ex, "Updating Windows startup registration failed");
        }
    }
}
