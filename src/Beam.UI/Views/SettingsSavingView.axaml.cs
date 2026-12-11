using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Beam.UI.Resources;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

/// <summary>Saving settings page. Code-behind hosts the platform folder picker and forwards history limit editing.</summary>
internal sealed partial class SettingsSavingView : UserControl
{
    public SettingsSavingView()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<NumericUpDown>("HistoryLimit") is { } limit)
        {
            limit.PropertyChanged += OnHistoryLimitPropertyChanged;
            limit.LostFocus += OnHistoryLimitLostFocus;
        }
    }

    private void OnHistoryLimitPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        // Only text typed by the user is validated; the control rewrites its text from the value when editing ends.
        if (e.Property == NumericUpDown.TextProperty && sender is NumericUpDown { IsKeyboardFocusWithin: true } && DataContext is SettingsSavingViewModel vm)
        {
            vm.ValidateHistoryMaxCountInput(e.NewValue as string);
        }
    }

    private void OnHistoryLimitLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is NumericUpDown { IsKeyboardFocusWithin: false } && DataContext is SettingsSavingViewModel vm)
        {
            vm.CommitHistoryMaxCount();
        }
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsSavingViewModel vm || TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            return;
        }

        var storage = topLevel.StorageProvider;
        if (!storage.CanPickFolder)
        {
            return;
        }

        try
        {
            var start = await storage.TryGetFolderFromPathAsync(vm.EffectiveSaveFolder);
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = SettingsStrings.BrowseTitle,
                AllowMultiple = false,
                SuggestedStartLocation = start,
            });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { Length: > 0 } path)
            {
                vm.SetPickedFolder(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            vm.ActionError = SettingsStrings.BrowseFailed;
        }
    }
}
