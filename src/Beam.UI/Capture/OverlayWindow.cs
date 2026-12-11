using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Beam.Core.Geometry;
using Beam.Infrastructure.Native;

namespace Beam.UI.Capture;

/// <summary>
/// Borderless topmost window covering exactly one monitor (physical bounds) during a capture session.
/// Each monitor gets its own window so per-monitor DPI is handled natively by Avalonia (CAP-02).
/// </summary>
internal sealed class OverlayWindow : Window
{
    private readonly CaptureSession _session;
    private readonly IntRect _screenBounds;
    private readonly Border _toast;
    private readonly TextBlock _toastText;
    private DispatcherTimer? _toastTimer;

    public OverlayWindow(CaptureSession session, IntRect screenBounds, OverlayViewport viewport, double monitorScale, IBrush background)
    {
        _session = session;
        _screenBounds = screenBounds;
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        ShowActivated = true;
        Background = background;
        TransparencyLevelHint = [WindowTransparencyLevel.None];
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(screenBounds.X, screenBounds.Y);
        var scale = monitorScale > 0 ? monitorScale : 1;
        Width = screenBounds.Width / scale;
        Height = screenBounds.Height / scale;
        Title = "Beam capture";

        Surface = new OverlaySurface(session, viewport);
        ToolbarLayer = new Canvas { ClipToBounds = true };
        _toastText = new TextBlock { Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
        _toast = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 0x10, 0x1B, 0x40)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8),
            Child = _toastText,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 48),
            IsVisible = false,
            IsHitTestVisible = false,
        };
        Content = new Panel { Children = { Surface, ToolbarLayer, _toast } };

        // The native window already exists here; disable the DWM fade before the first Show.
        WindowInterop.DisableTransitions(Handle);
        Opened += OnOpened;
        ScalingChanged += (_, _) => OnScalingChanged();
    }

    public OverlaySurface Surface { get; }

    public Canvas ToolbarLayer { get; }

    public IntRect ScreenBounds => _screenBounds;

    public OverlayViewport Viewport => Surface.Viewport;

    public nint Handle => TryGetPlatformHandle()?.Handle ?? 0;

    /// <summary>Show a short status message inside the overlay (copy/save feedback while it stays open).</summary>
    public void ShowToast(string message, TimeSpan duration)
    {
        _toastText.Text = message;
        _toast.IsVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = duration };
        _toastTimer.Tick += (_, _) =>
        {
            _toast.IsVisible = false;
            _toastTimer?.Stop();
        };
        _toastTimer.Start();
    }

    public void HideToast() => _toast.IsVisible = false;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && _session.HandleKey(this, e))
        {
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _toastTimer?.Stop();
        base.OnClosed(e);
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        WindowInterop.SetTopmostBounds(Handle, _screenBounds, activate: false);
        OnScalingChanged();
    }

    private void OnScalingChanged()
    {
        Viewport.UpdateScaling(RenderScaling);
        Surface.InvalidateVisual();
        _session.OnViewportChanged(Surface);
    }
}
