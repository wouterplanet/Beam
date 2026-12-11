using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Beam.UI.Services;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

/// <summary>Settings window (UX-03). Code-behind only forwards keys while a shortcut is recorded.</summary>
internal sealed partial class SettingsWindow : Window
{
    private readonly HashSet<Key> _consumedKeys = [];

    public SettingsWindow()
    {
        AvaloniaXamlLoader.Load(this);
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnPreviewKeyUp, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => ViewModel?.Hotkeys.CancelRecording();
        Activated += async (_, _) =>
        {
            if (ViewModel is { } vm)
            {
                await vm.RefreshExternalStateAsync();
            }
        };
        if (this.FindControl<ListBox>("Navigation") is { } navigation)
        {
            navigation.SelectionChanged += (_, _) =>
            {
                if (this.FindControl<ScrollViewer>("PageScroller") is { } scroller)
                {
                    scroller.Offset = default(Vector);
                }
            };
        }
    }

    public SettingsWindow(SettingsViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        viewModel.DialogOwner = this;
        DataContext = viewModel;
    }

    private SettingsViewModel? ViewModel => DataContext as SettingsViewModel;

    public void ShowSection(SettingsSection section) => ViewModel?.Select(section);

    protected override void OnClosed(EventArgs e)
    {
        if (ViewModel is { } vm)
        {
            vm.Hotkeys.CancelRecording();
            vm.DialogOwner = null;
        }

        base.OnClosed(e);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is { Hotkeys.IsRecording: true } vm && vm.Hotkeys.HandleKey(e.Key, e.KeyModifiers))
        {
            _consumedKeys.Add(e.Key);
            e.Handled = true;
        }
    }

    private void OnPreviewKeyUp(object? sender, KeyEventArgs e)
    {
        if (ViewModel is { Hotkeys.IsRecording: true } vm && vm.Hotkeys.HandleKeyUp(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
        }

        // Swallow the release of keys used for recording so buttons do not react to it.
        if (_consumedKeys.Remove(e.Key))
        {
            e.Handled = true;
        }
    }
}
