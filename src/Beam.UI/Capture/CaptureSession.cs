using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Beam.Core.Annotations;
using Beam.Core.Capture;
using Beam.Core.Cloud;
using Beam.Core.Export;
using Beam.Core.Geometry;
using Beam.Core.History;
using Beam.Core.Imaging;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Infrastructure.Native;
using Beam.UI.Rendering;
using Beam.UI.Resources;
using Beam.UI.Services;
using Beam.UI.ViewModels;
using Beam.UI.Views;
using Microsoft.Extensions.Logging;

namespace Beam.UI.Capture;

/// <summary>Dependencies of a capture session (bundled to keep construction readable).</summary>
internal sealed record CaptureServices(
    SettingsService Settings,
    ExportService Export,
    CloudShareService Cloud,
    IShareService Share,
    INotificationService Notifications,
    IUiElementLocator Elements,
    IDisplayLayout Displays,
    IDialogService Dialogs,
    IFileLauncher Launcher,
    ShareHost ShareHost,
    ILogger<CaptureSession> Logger);

/// <summary>
/// One capture: the frozen snapshot, one overlay window per monitor, the shared editor and the toolbars.
/// Copy and Save keep the overlay open (EXP-02); Share closes it before the share sheet opens.
/// </summary>
internal sealed class CaptureSession : ICaptureCommands, IDisposable
{
    private const double ToolbarGap = 8;
    private static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan ElementDebounce = TimeSpan.FromMilliseconds(60);

    private readonly DesktopSnapshot _snapshot;
    private readonly CaptureServices _services;
    private readonly ICaptureHost _host;
    private readonly List<OverlayWindow> _windows = [];
    private readonly AnnotationToolbar _annotationToolbar;
    private readonly ActionToolbar _actionToolbar;
    private readonly ModeToolbar _modeToolbar;
    private readonly bool _isReEdit;
    private CancellationTokenSource? _elementLookup;
    private IntPoint _lastHoverScreen = new(int.MinValue, int.MinValue);
    private bool _watermarkOn;
    private bool _closed;
    private bool _busy;

    public CaptureSession(DesktopSnapshot snapshot, CaptureMode mode, CaptureServices services, ICaptureHost host, bool isReEdit, bool sourceIsOpaque)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(services);
        _snapshot = snapshot;
        _services = services;
        _host = host;
        _isReEdit = isReEdit;
        SourceIsOpaque = sourceIsOpaque;
        SourceBitmap = BitmapConversions.ToBitmap(snapshot.Image, sourceIsOpaque);

        var cursor = WindowInterop.GetCursorPosition();
        var prefs = services.Settings.Current.Editor;
        var color = ArgbColor.TryParse(prefs.LastColor, out var c) ? c : Palette.Red;
        var scale = isReEdit ? 1 : snapshot.MonitorAtScreenPoint(cursor)?.Scale ?? snapshot.Monitors.FirstOrDefault(m => m.IsPrimary)?.Scale ?? 1;
        Editor = new CaptureEditor(snapshot.ImageBounds, mode, prefs.LastTool, color, prefs.LastThickness, scale);
        Effects = new EffectCache(snapshot.Image, scale);
        Toolbar = new ToolbarViewModel(Editor, this, services.Share.IsSupported);
        _annotationToolbar = new AnnotationToolbar { DataContext = Toolbar };
        _actionToolbar = new ActionToolbar { DataContext = Toolbar };
        _modeToolbar = new ModeToolbar { DataContext = Toolbar };

        Editor.Changed += OnEditorChanged;
        Editor.PreferencesChanged += OnPreferencesChanged;
        CreateWindows(cursor);
    }

    public Guid Id { get; } = Guid.NewGuid();

    public CaptureEditor Editor { get; }

    public Bitmap SourceBitmap { get; }

    public bool SourceIsOpaque { get; }

    public EffectCache Effects { get; }

    public ToolbarViewModel Toolbar { get; }

    public bool IsBusy => _busy;

    public bool IsClosed => _closed;

    public WatermarkSpec? ActiveWatermark =>
        _watermarkOn ? WatermarkSpec.FromSettings(_services.Settings.Current.Watermark, Editor.ImageScale) : null;

    /// <summary>Window currently hosting the toolbars, used as owner for dialogs.</summary>
    public Window? ActiveWindow => AnchorWindow();

    public void Show()
    {
        foreach (var window in _windows)
        {
            window.Show();
        }

        Activate();
        PositionToolbars();
        if (Editor.Phase == EditorPhase.Selecting)
        {
            UpdateHover(_snapshot.ScreenToImage(WindowInterop.GetCursorPosition()).ToPointD());
        }
    }

    /// <summary>Bring the overlay under the cursor to the foreground so it receives keyboard input.</summary>
    public void Activate()
    {
        var cursor = WindowInterop.GetCursorPosition();
        var target = _windows.FirstOrDefault(w => w.ScreenBounds.Contains(cursor)) ?? _windows.FirstOrDefault();
        if (target is null)
        {
            return;
        }

        target.Activate();
        WindowInterop.BringToForeground(target.Handle);
        target.Surface.Focus();
    }

    /// <summary>Select the monitor under the cursor (monitor hotkey) so the user can annotate immediately.</summary>
    public void PreselectMonitorUnderCursor()
    {
        if (_snapshot.MonitorAtScreenPoint(WindowInterop.GetCursorPosition()) is { } monitor)
        {
            Editor.SelectRegion(CaptureRegion.Rectangle(_snapshot.ScreenToImage(monitor.Bounds)));
        }
    }

    /// <summary>Re-edit (HIS-05): the whole image starts selected.</summary>
    public void SelectAll() => Editor.SelectRegion(CaptureRegion.Rectangle(_snapshot.ImageBounds));

    public void UpdateHover(PointD image)
    {
        if (Editor.Phase != EditorPhase.Selecting || _closed)
        {
            return;
        }

        var screen = new IntPoint((int)Math.Floor(image.X) + _snapshot.VirtualBounds.X, (int)Math.Floor(image.Y) + _snapshot.VirtualBounds.Y);
        if (screen == _lastHoverScreen)
        {
            return;
        }

        _lastHoverScreen = screen;
        switch (Editor.Mode)
        {
            case CaptureMode.Window:
                Editor.SetHoverCandidate(_snapshot.WindowAtScreenPoint(screen) is { } w ? _snapshot.ScreenToImage(w.Bounds) : null);
                break;
            case CaptureMode.Monitor:
                Editor.SetHoverCandidate(_snapshot.MonitorAtScreenPoint(screen) is { } m ? _snapshot.ScreenToImage(m.Bounds) : null);
                break;
            case CaptureMode.Element:
                var window = _snapshot.WindowAtScreenPoint(screen);
                if (window is null)
                {
                    Editor.SetHoverCandidate(null);
                    break;
                }

                if (Editor.HoverCandidate is not { } current || !current.Contains(_snapshot.ScreenToImage(screen)))
                {
                    // Immediate fallback to the window while UI Automation resolves the element (CAP-08).
                    Editor.SetHoverCandidate(_snapshot.ScreenToImage(window.Bounds));
                }

                _ = LookupElementAsync(screen, window);
                break;
            default:
                Editor.SetHoverCandidate(null);
                break;
        }
    }

    public void OnViewportChanged(OverlaySurface surface)
    {
        if (_windows.Any(w => w.Surface == surface))
        {
            PositionToolbars();
        }
    }

    public bool HandleKey(OverlayWindow window, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (e.Key == Key.Escape)
        {
            if (Editor.Escape() == EscapeResult.CancelCapture)
            {
                Cancel();
            }

            return true;
        }

        if (_busy || alt)
        {
            return false;
        }

        if (Editor.Phase == EditorPhase.Selecting)
        {
            if (e.Key == Key.Enter && Editor.HoverCandidate is { } candidate)
            {
                Editor.SelectRegion(CaptureRegion.Rectangle(candidate));
                return true;
            }

            return false;
        }

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.C:
                    _ = CopyAsync();
                    return true;
                case Key.S:
                    _ = SaveAsync();
                    return true;
                case Key.E:
                    _ = ShareAsync();
                    return true;
                case Key.U:
                    _ = UploadAsync();
                    return true;
                case Key.H:
                    OpenHistory();
                    return true;
                case Key.Z when shift:
                case Key.Y:
                    Redo();
                    return true;
                case Key.Z:
                    Undo();
                    return true;
                case Key.OemPlus or Key.Add:
                    window.Surface.ZoomBy(1.25);
                    return true;
                case Key.OemMinus or Key.Subtract:
                    window.Surface.ZoomBy(1 / 1.25);
                    return true;
                case Key.D0 or Key.NumPad0:
                    window.Surface.ResetZoom();
                    return true;
                default:
                    return false;
            }
        }

        switch (e.Key)
        {
            case Key.Delete or Key.Back:
                return Editor.DeleteSelected();
            case Key.V:
                SelectTool(ToolKind.Select);
                return true;
            case Key.A:
                SelectTool(ToolKind.Arrow);
                return true;
            case Key.R:
                SelectTool(ToolKind.Rectangle);
                return true;
            case Key.L:
                SelectTool(ToolKind.Line);
                return true;
            case Key.B:
                SelectTool(ToolKind.Blur);
                return true;
            case Key.P:
                SelectTool(ToolKind.Pixelate);
                return true;
            case Key.X:
                SelectTool(ToolKind.Redact);
                return true;
            case Key.C:
                SelectTool(ToolKind.Crop);
                return true;
            case Key.W:
                ToggleWatermark();
                return true;
            case >= Key.D1 and <= Key.D6:
                SelectColor(Palette.All[e.Key - Key.D1]);
                return true;
            case >= Key.NumPad1 and <= Key.NumPad6:
                SelectColor(Palette.All[e.Key - Key.NumPad1]);
                return true;
            case Key.OemOpenBrackets:
                SelectThickness((StrokeThickness)Math.Max(0, (int)Editor.Thickness - 1));
                return true;
            case Key.OemCloseBrackets:
                SelectThickness((StrokeThickness)Math.Min((int)StrokeThickness.Thick, (int)Editor.Thickness + 1));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Right-click menu (UX-02) with the same actions as the toolbars.</summary>
    public void ShowContextMenu(OverlaySurface surface)
    {
        if (_closed || Editor.IsInteracting)
        {
            return;
        }

        var items = new List<Control>();
        if (Editor.Phase == EditorPhase.Selecting)
        {
            foreach (var mode in Toolbar.Modes)
            {
                items.Add(MenuItem(mode.ToolTip, () => SelectMode(mode.Mode), mode.IsActive));
            }

            items.Add(new Separator());
            foreach (var delay in Toolbar.Delays)
            {
                items.Add(MenuItem(delay.ToolTip, () => StartDelayed(delay.Seconds)));
            }
        }
        else
        {
            items.Add(MenuItem(Toolbar.CopyToolTip, () => _ = CopyAsync()));
            items.Add(MenuItem(Toolbar.SaveToolTip, () => _ = SaveAsync()));
            if (Toolbar.IsShareSupported)
            {
                items.Add(MenuItem(Toolbar.ShareToolTip, () => _ = ShareAsync()));
            }

            items.Add(MenuItem(Toolbar.UploadToolTip, () => _ = UploadAsync()));
            items.Add(new Separator());
            items.Add(MenuItem(Toolbar.UndoToolTip, Undo, enabled: Editor.CanUndo));
            items.Add(MenuItem(Toolbar.RedoToolTip, Redo, enabled: Editor.CanRedo));
            items.Add(MenuItem(Strings.DeleteAnnotation, () => Editor.DeleteSelected(), enabled: Editor.SelectedAnnotation is not null));
            items.Add(new Separator());
            items.Add(MenuItem(Strings.ZoomIn, () => surface.ZoomBy(1.25)));
            items.Add(MenuItem(Strings.ZoomOut, () => surface.ZoomBy(1 / 1.25)));
            items.Add(MenuItem(Strings.ZoomReset, surface.ResetZoom));
            items.Add(new Separator());
            items.Add(MenuItem(Toolbar.HistoryToolTip, OpenHistory));
        }

        items.Add(new Separator());
        items.Add(MenuItem(Toolbar.CloseToolTip, Cancel));
        var menu = new ContextMenu { ItemsSource = items, Placement = PlacementMode.Pointer };
        menu.Open(surface);
    }

    public void SelectTool(ToolKind tool)
    {
        Editor.SetTool(tool);
        Toolbar.Refresh();
    }

    public void SelectColor(ArgbColor color)
    {
        Editor.SetColor(color);
        Toolbar.Refresh();
    }

    public void SelectThickness(StrokeThickness thickness)
    {
        Editor.SetThickness(thickness);
        Toolbar.Refresh();
    }

    public void SelectMode(CaptureMode mode)
    {
        if (Editor.Phase != EditorPhase.Selecting)
        {
            return;
        }

        Editor.Mode = mode;
        _lastHoverScreen = new IntPoint(int.MinValue, int.MinValue);
        Editor.SetHoverCandidate(null);
        UpdateHover(_snapshot.ScreenToImage(WindowInterop.GetCursorPosition()).ToPointD());
        Toolbar.Refresh();
        InvalidateAll();
    }

    public void Undo() => Editor.Undo();

    public void Redo() => Editor.Redo();

    public void ToggleWatermark()
    {
        if (Editor.Phase != EditorPhase.Editing)
        {
            return;
        }

        if (!_watermarkOn && string.IsNullOrWhiteSpace(_services.Settings.Current.Watermark.Text))
        {
            Toast(Strings.WatermarkNotConfigured);
            return;
        }

        _watermarkOn = !_watermarkOn;
        Toolbar.IsWatermarkOn = _watermarkOn;
        InvalidateAll();
    }

    public async Task CopyAsync()
    {
        await RunExportAsync(async image =>
        {
            try
            {
                // History is recorded in the background; the returned task logs its own failures.
                _ = await _services.Export.CopyAsync(image, Id);
            }
            catch (ClipboardUnavailableException ex)
            {
                _services.Logger.LogWarning(ex, "Clipboard unavailable");
                Toast(Strings.CopyFailed);
                _services.Notifications.Show(NotificationKind.Error, Strings.CopyFailedTitle, Strings.CopyFailed);
                return;
            }

            Toast(Strings.CopiedToClipboard);
            _services.Notifications.Show(NotificationKind.Success, Strings.CopiedTitle, Strings.CopiedToClipboard);
        });
    }

    public async Task SaveAsync()
    {
        await RunExportAsync(async image =>
        {
            try
            {
                var result = await _services.Export.SaveAsync(image, Id);
                var message = string.Format(CultureInfo.CurrentCulture, Strings.SavedTo, result.FilePath);
                Toast(message);
                _services.Notifications.Show(NotificationKind.Success, Strings.SavedTitle, message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _services.Logger.LogError(ex, "Saving failed");
                var message = string.Format(CultureInfo.CurrentCulture, Strings.SaveFailed, _services.Export.SaveFolder);
                Toast(message);
                _services.Notifications.Show(NotificationKind.Error, Strings.SaveFailedTitle, message);
            }
        });
    }

    public async Task ShareAsync()
    {
        if (!_services.Share.IsSupported)
        {
            return;
        }

        await RunExportAsync(async image =>
        {
            string path;
            try
            {
                path = await _services.Export.PrepareShareFileAsync(image, Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _services.Logger.LogError(ex, "Preparing the share file failed");
                Toast(Strings.ShareFailed);
                return;
            }

            var anchor = ShareAnchor();
            Close();
            if (!await _services.ShareHost.ShareAsync(path, anchor))
            {
                _services.Notifications.Show(NotificationKind.Error, Strings.ShareFailedTitle, Strings.ShareFailed);
            }
        });
    }

    public async Task UploadAsync()
    {
        if (Editor.Phase != EditorPhase.Editing || _busy || _closed)
        {
            return;
        }

        if (!_services.Cloud.IsConfigured)
        {
            if (await _services.Dialogs.ConfirmAsync(Strings.CloudNotConfiguredTitle, Strings.CloudNotConfiguredMessage, Strings.OpenSettings, Strings.Cancel, ActiveWindow))
            {
                Close();
                _host.ShowSettings(SettingsSection.Cloud);
            }

            return;
        }

        await RunExportAsync(async image =>
        {
            using var preview = BitmapConversions.ToBitmap(image);
            var entry = await _services.Dialogs.ConfirmUploadAsync(
                preview,
                _services.Cloud.CurrentPolicy,
                token => _services.Cloud.UploadNewAsync(image, Id, token),
                ActiveWindow);
            if (entry?.Cloud is { } link)
            {
                Toast(Strings.LinkCopied);
                _services.Notifications.Show(NotificationKind.Success, Strings.UploadSucceededTitle, string.Format(CultureInfo.CurrentCulture, Strings.UploadSucceeded, link.Url));
            }
        });
    }

    public void OpenHistory() => _host.ShowHistory();

    public void StartDelayed(int seconds)
    {
        var mode = Editor.Mode;
        Close();
        _host.StartCapture(new CaptureRequest(mode, seconds));
    }

    public void Cancel() => Close();

    public void Dispose() => Close();

    public void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _elementLookup?.Cancel();
        Editor.Changed -= OnEditorChanged;
        Editor.PreferencesChanged -= OnPreferencesChanged;
        DetachToolbars();
        foreach (var window in _windows)
        {
            window.Close();
        }

        _windows.Clear();
        _host.OnSessionClosed(this);

        // Let any queued render pass finish before releasing the large frozen bitmap.
        Dispatcher.UIThread.Post(SourceBitmap.Dispose, DispatcherPriority.Background);
    }

    private void CreateWindows(IntPoint cursor)
    {
        if (_isReEdit)
        {
            var monitors = _services.Displays.GetMonitors();
            var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(cursor)) ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? (monitors.Count > 0 ? monitors[0] : null);
            var bounds = monitor?.Bounds ?? new IntRect(0, 0, _snapshot.Image.Width, _snapshot.Image.Height);
            var scale = monitor?.Scale ?? 1;
            Editor.ImageScale = 1;
            var viewport = new OverlayViewport(default, _snapshot.ImageBounds, new PixelSize(bounds.Width, bounds.Height), scale);
            _windows.Add(new OverlayWindow(this, bounds, viewport, scale, new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20))));
            return;
        }

        foreach (var monitor in _snapshot.Monitors)
        {
            var content = _snapshot.ScreenToImage(monitor.Bounds).Intersect(_snapshot.ImageBounds);
            if (content.IsEmpty)
            {
                continue;
            }

            var viewport = new OverlayViewport(content.TopLeft.ToPointD(), content, new PixelSize(monitor.Bounds.Width, monitor.Bounds.Height), monitor.Scale);
            _windows.Add(new OverlayWindow(this, monitor.Bounds, viewport, monitor.Scale, Brushes.Black));
        }
    }

    private void OnEditorChanged(object? sender, EventArgs e)
    {
        if (_closed)
        {
            return;
        }

        if (!_isReEdit && Editor.Phase == EditorPhase.Editing && _snapshot.MonitorAtScreenPoint(ScreenCenterOfRegion()) is { } monitor)
        {
            // Stroke widths follow the DPI of the monitor the selection lives on.
            Editor.ImageScale = monitor.Scale;
        }

        Effects.Retain(Editor.Annotations);
        Toolbar.Refresh();
        InvalidateAll();
        PositionToolbars();
    }

    private void OnPreferencesChanged(object? sender, EventArgs e)
    {
        var tool = Editor.Tool == ToolKind.Crop ? ToolKind.Select : Editor.Tool;
        var prefs = new EditorPreferences { LastTool = tool, LastColor = Editor.Color.ToHex(), LastThickness = Editor.Thickness };
        _services.Settings.Update(s => s with { Editor = prefs });
    }

    private async Task LookupElementAsync(IntPoint screen, WindowInfo window)
    {
        // Superseded lookups are only cancelled: UIA work may still observe their token after the await returns.
        _elementLookup?.Cancel();
        var cts = _elementLookup = new CancellationTokenSource();
        try
        {
            await Task.Delay(ElementDebounce, cts.Token);
            var bounds = await _services.Elements.FindElementBoundsAsync(screen, window, cts.Token);
            if (!cts.IsCancellationRequested && !_closed && Editor.Phase == EditorPhase.Selecting && Editor.Mode == CaptureMode.Element && bounds is { } b)
            {
                Editor.SetHoverCandidate(_snapshot.ScreenToImage(b));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunExportAsync(Func<PixelBuffer, Task> action)
    {
        if (Editor.Phase != EditorPhase.Editing || _busy || _closed || Editor.IsInteracting)
        {
            return;
        }

        _busy = true;
        Toolbar.IsBusy = true;
        try
        {
            PixelBuffer image;
            try
            {
                image = ImageFlattener.Flatten(_snapshot.Image, SourceBitmap, SourceIsOpaque, Editor.State!, ActiveWatermark, Effects);
            }
            catch (InvalidOperationException ex)
            {
                _services.Logger.LogWarning(ex, "Nothing to export");
                return;
            }

            await action(image);
        }
        catch (Exception ex)
        {
            _services.Logger.LogError(ex, "Export action failed");
            Toast(Strings.ActionFailed);
        }
        finally
        {
            _busy = false;
            Toolbar.IsBusy = false;
        }
    }

    private void Toast(string message)
    {
        if (!_closed && AnchorWindow() is { } window)
        {
            window.ShowToast(message, ToastDuration);
        }
    }

    private IntPoint ScreenCenterOfRegion()
    {
        var bounds = Editor.Region?.Bounds ?? _snapshot.ImageBounds;
        var center = _snapshot.ImageToScreen(bounds);
        return new IntPoint(center.X + (center.Width / 2), center.Y + (center.Height / 2));
    }

    /// <summary>The window that hosts the toolbars: the one containing the region center, else the largest overlap.</summary>
    private OverlayWindow? AnchorWindow()
    {
        if (_windows.Count <= 1)
        {
            return _windows.FirstOrDefault();
        }

        if (Editor.Phase == EditorPhase.Selecting || Editor.Region is null)
        {
            var cursor = WindowInterop.GetCursorPosition();
            return _windows.FirstOrDefault(w => w.ScreenBounds.Contains(cursor)) ?? _windows[0];
        }

        var center = ScreenCenterOfRegion();
        var containing = _windows.FirstOrDefault(w => w.ScreenBounds.Contains(center));
        if (containing is not null)
        {
            return containing;
        }

        var region = _snapshot.ImageToScreen(Editor.Region.Bounds);
        return _windows.MaxBy(w => w.ScreenBounds.Intersect(region).Area);
    }

    private void PositionToolbars()
    {
        if (_closed || _windows.Count == 0)
        {
            return;
        }

        var anchor = AnchorWindow()!;
        if (Editor.Phase == EditorPhase.Selecting)
        {
            Detach(_annotationToolbar);
            Detach(_actionToolbar);
            if (_isReEdit)
            {
                return;
            }

            Attach(_modeToolbar, anchor);
            _modeToolbar.IsVisible = !Editor.IsInteracting;
            var size = Measure(_modeToolbar);
            Canvas.SetLeft(_modeToolbar, Math.Max(0, (anchor.ClientSize.Width - size.Width) / 2));
            Canvas.SetTop(_modeToolbar, 16);
            return;
        }

        Detach(_modeToolbar);
        Attach(_annotationToolbar, anchor);
        Attach(_actionToolbar, anchor);
        var hidden = Editor.DraftSelection is not null;
        _annotationToolbar.IsVisible = !hidden;
        _actionToolbar.IsVisible = !hidden;
        if (hidden || Editor.Region is not { } region)
        {
            return;
        }

        var selection = anchor.Viewport.ToLogical(region.Bounds.ToRectD());
        var sel = new RectD(selection.X, selection.Y, selection.Width, selection.Height);
        var screen = new RectD(0, 0, anchor.ClientSize.Width, anchor.ClientSize.Height);
        var vSize = Measure(_annotationToolbar);
        var hSize = Measure(_actionToolbar);
        var vertical = ToolbarLayout.PlaceVertical(sel, new SizeD(vSize.Width, vSize.Height), screen, ToolbarGap);
        var horizontal = ToolbarLayout.PlaceHorizontal(sel, new SizeD(hSize.Width, hSize.Height), screen, ToolbarGap, vertical);
        Canvas.SetLeft(_annotationToolbar, vertical.X);
        Canvas.SetTop(_annotationToolbar, vertical.Y);
        Canvas.SetLeft(_actionToolbar, horizontal.X);
        Canvas.SetTop(_actionToolbar, horizontal.Y);
    }

    private static Size Measure(Control control)
    {
        control.Measure(Size.Infinity);
        return control.DesiredSize;
    }

    private static void Attach(Control toolbar, OverlayWindow window)
    {
        if (toolbar.Parent == window.ToolbarLayer)
        {
            return;
        }

        Detach(toolbar);
        window.ToolbarLayer.Children.Add(toolbar);
    }

    private static void Detach(Control toolbar)
    {
        if (toolbar.Parent is Panel panel)
        {
            panel.Children.Remove(toolbar);
        }
    }

    private void DetachToolbars()
    {
        Detach(_annotationToolbar);
        Detach(_actionToolbar);
        Detach(_modeToolbar);
    }

    private void InvalidateAll()
    {
        foreach (var window in _windows)
        {
            window.Surface.InvalidateVisual();
        }
    }

    private PixelPoint ShareAnchor()
    {
        var window = AnchorWindow();
        return window is null ? default : new PixelPoint(window.ScreenBounds.X + (window.ScreenBounds.Width / 2), window.ScreenBounds.Y + (window.ScreenBounds.Height / 2));
    }

    private static MenuItem MenuItem(string header, Action action, bool isChecked = false, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        if (isChecked)
        {
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = true;
        }

        item.Click += (_, _) => action();
        return item;
    }
}
