using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Beam.UI.Views;

/// <summary>Small themed confirmation/alert dialog used for CAP-06 discard confirmation and errors.</summary>
internal sealed class MessageDialog : Window
{
    private bool _result;

    public MessageDialog(string title, string message, string confirmText, string? cancelText)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Icon = null;

        var confirm = new Button { Content = confirmText, IsDefault = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
        confirm.Classes.Add("accent");
        confirm.Click += (_, _) => Finish(true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { confirm } };
        if (cancelText is not null)
        {
            var cancel = new Button { Content = cancelText, IsCancel = true, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => Finish(false);
            buttons.Children.Add(cancel);
        }

        Content = new StackPanel
        {
            Margin = new Thickness(24, 20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                buttons,
            },
        };
        Opened += (_, _) => confirm.Focus();
    }

    public bool Result => _result;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.Escape)
        {
            Finish(false);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void Finish(bool result)
    {
        _result = result;
        Close(result);
    }
}
