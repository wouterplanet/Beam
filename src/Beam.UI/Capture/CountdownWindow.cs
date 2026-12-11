using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Beam.Core.Geometry;
using Beam.Infrastructure.Native;
using Beam.UI.Resources;

namespace Beam.UI.Capture;

/// <summary>
/// Non-activating countdown for delayed captures (CAP-03). It never takes focus so menus and hover states in the
/// target application survive, and it is excluded from screen capture.
/// </summary>
internal sealed class CountdownWindow : Window
{
    private readonly TextBlock _number;
    private readonly DispatcherTimer _timer;
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _remaining;

    public CountdownWindow(int seconds, IntRect monitorWorkArea, double scale)
    {
        _remaining = seconds;
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = Strings.CountdownTitle;

        _number = new TextBlock
        {
            FontSize = 44,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            Text = seconds.ToString(CultureInfo.CurrentCulture),
        };
        var cancel = new Button
        {
            Content = Strings.Cancel,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        };
        cancel.Click += (_, _) => Finish(false);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 0x10, 0x1B, 0x40)),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(24, 12),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = Strings.CountdownCaption, Foreground = Brushes.White, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Center },
                    _number,
                    cancel,
                },
            },
        };

        // Center on the monitor's work area once the size is known.
        var s = scale > 0 ? scale : 1;
        Position = new PixelPoint(monitorWorkArea.X + (monitorWorkArea.Width / 2) - (int)(80 * s), monitorWorkArea.Y + (monitorWorkArea.Height / 2) - (int)(70 * s));
        Opened += (_, _) =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? 0;
            WindowInterop.ExcludeFromCapture(handle);
            var size = new PixelSize((int)(Bounds.Width * s), (int)(Bounds.Height * s));
            Position = new PixelPoint(monitorWorkArea.X + ((monitorWorkArea.Width - size.Width) / 2), monitorWorkArea.Y + ((monitorWorkArea.Height - size.Height) / 2));
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;
    }

    /// <summary>Completes with true when the countdown elapsed and false when it was cancelled.</summary>
    public Task<bool> RunAsync()
    {
        Show();
        _timer.Start();
        return _completion.Task;
    }

    public void CancelCountdown() => Finish(false);

    private void OnTick(object? sender, EventArgs e)
    {
        _remaining--;
        if (_remaining <= 0)
        {
            Finish(true);
            return;
        }

        _number.Text = _remaining.ToString(CultureInfo.CurrentCulture);
    }

    private void Finish(bool elapsed)
    {
        _timer.Stop();
        if (_completion.TrySetResult(elapsed))
        {
            Close();
        }
    }
}
