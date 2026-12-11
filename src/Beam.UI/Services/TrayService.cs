using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Beam.Core.Capture;
using Beam.Core.Settings;
using Beam.UI.Resources;

namespace Beam.UI.Services;

/// <summary>Always-present tray icon (CAP-05) with capture, history, settings, about and exit.</summary>
internal sealed class TrayService : IDisposable
{
    private readonly ICaptureLauncher _launcher;
    private readonly IWindowManager _windows;
    private readonly SettingsService _settings;
    private TrayIcon? _icon;

    public TrayService(ICaptureLauncher launcher, IWindowManager windows, SettingsService settings)
    {
        _launcher = launcher;
        _windows = windows;
        _settings = settings;
    }

    public event EventHandler? ExitRequested;

    public void Show(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        using var stream = AssetLoader.Open(new Uri("avares://Beam/Assets/beam.ico"));
        _icon = new TrayIcon
        {
            Icon = new WindowIcon(stream),
            ToolTipText = Strings.TrayToolTip,
            Menu = BuildMenu(),
            IsVisible = true,
        };
        _icon.Clicked += (_, _) => _launcher.StartCapture(new CaptureRequest(_settings.Current.DefaultCaptureMode));
        TrayIcon.SetIcons(app, [_icon]);
        _settings.Changed += OnSettingsChanged;
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        if (_icon is not null)
        {
            _icon.IsVisible = false;
            _icon.Dispose();
            _icon = null;
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Hotkeys != e.Current.Hotkeys && _icon is not null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_icon is not null)
                {
                    _icon.Menu = BuildMenu();
                }
            });
        }
    }

    private NativeMenu BuildMenu()
    {
        var hotkeys = _settings.Current.Hotkeys;
        var menu = new NativeMenu();
        menu.Add(Item(WithGesture(Strings.TrayCaptureRegion, hotkeys.CaptureRegion), () => Capture(CaptureMode.Region)));
        menu.Add(Item(WithGesture(Strings.TrayCaptureWindow, hotkeys.CaptureWindow), () => Capture(CaptureMode.Window)));
        menu.Add(Item(WithGesture(Strings.TrayCaptureMonitor, hotkeys.CaptureMonitor), () => _launcher.StartCapture(new CaptureRequest(CaptureMode.Monitor, PreselectMonitor: true))));
        menu.Add(Item(WithGesture(Strings.TrayCaptureFreeform, hotkeys.CaptureFreeform), () => Capture(CaptureMode.Freeform)));
        menu.Add(Item(WithGesture(Strings.TrayCaptureElement, hotkeys.CaptureElement), () => Capture(CaptureMode.Element)));

        var delayed = new NativeMenu();
        foreach (var seconds in CaptureDelays.AllowedSeconds.Where(s => s > 0))
        {
            delayed.Add(Item(string.Format(CultureInfo.CurrentCulture, Strings.DelayToolTip, seconds), () => _launcher.StartCapture(new CaptureRequest(_settings.Current.DefaultCaptureMode, seconds))));
        }

        menu.Add(new NativeMenuItem(Strings.TrayDelayedCapture) { Menu = delayed });
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item(Strings.TrayHistory, _windows.ShowHistory));
        menu.Add(Item(Strings.TraySettings, () => _windows.ShowSettings()));
        menu.Add(Item(Strings.TrayAbout, _windows.ShowAbout));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item(Strings.TrayExit, () => ExitRequested?.Invoke(this, EventArgs.Empty)));
        return menu;
    }

    private void Capture(CaptureMode mode) => _launcher.StartCapture(new CaptureRequest(mode));

    private static string WithGesture(string text, string? gesture) =>
        string.IsNullOrWhiteSpace(gesture) ? text : text + "\t" + gesture;

    private static NativeMenuItem Item(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        return item;
    }
}
