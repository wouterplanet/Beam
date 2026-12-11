using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Beam.Core.Platform;
using Beam.Infrastructure.Native;
using Beam.UI.Resources;

namespace Beam.UI.Capture;

/// <summary>
/// Owner window for the Windows share sheet. The overlay closes before sharing, so the share sheet needs a
/// living HWND on the UI thread until the target app has read the file (EXP-01). The host is a 1×1 transparent
/// window that stays alive for a few minutes after the last share and is excluded from screen capture.
/// </summary>
internal sealed class ShareHost
{
    private static readonly TimeSpan KeepAlive = TimeSpan.FromMinutes(5);
    private readonly IShareService _share;
    private Window? _window;
    private DispatcherTimer? _closeTimer;

    public ShareHost(IShareService share)
    {
        _share = share;
    }

    public async Task<bool> ShareAsync(string filePath, PixelPoint anchor)
    {
        var window = EnsureWindow();
        window.Position = anchor;
        if (!window.IsVisible)
        {
            window.Show();
        }

        var handle = window.TryGetPlatformHandle()?.Handle ?? 0;
        WindowInterop.BringToForeground(handle);
        RestartCloseTimer();
        return await _share.ShareFileAsync(filePath, handle, Strings.ShareTitle);
    }

    private Window EnsureWindow()
    {
        if (_window is not null)
        {
            return _window;
        }

        var window = new Window
        {
            Width = 1,
            Height = 1,
            SystemDecorations = SystemDecorations.None,
            ShowInTaskbar = false,
            CanResize = false,
            Background = Brushes.Transparent,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            WindowStartupLocation = WindowStartupLocation.Manual,
            Title = Strings.ShareTitle,
        };
        window.Opened += (_, _) => WindowInterop.ExcludeFromCapture(window.TryGetPlatformHandle()?.Handle ?? 0);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };
        _window = window;
        return window;
    }

    private void RestartCloseTimer()
    {
        _closeTimer?.Stop();
        _closeTimer = new DispatcherTimer { Interval = KeepAlive };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer?.Stop();
            _window?.Close();
        };
        _closeTimer.Start();
    }
}
