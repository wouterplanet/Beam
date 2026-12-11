using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Beam.UI.Resources;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

/// <summary>Saving settings page. Code-behind only hosts the platform folder picker.</summary>
internal sealed partial class SettingsSavingView : UserControl
{
    public SettingsSavingView()
    {
        AvaloniaXamlLoader.Load(this);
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
