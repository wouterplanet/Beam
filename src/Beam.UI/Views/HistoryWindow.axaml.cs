using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beam.UI.ViewModels;

namespace Beam.UI.Views;

/// <summary>History window (HIS-03..HIS-05). Code-behind only wires the dialog owner, the initial load and keyboard focus.</summary>
internal sealed partial class HistoryWindow : Window
{
    public HistoryWindow()
    {
        AvaloniaXamlLoader.Load(this);
        if (EntryList is { } entries)
        {
            entries.SelectionChanged += OnEntriesSelectionChanged;
        }
    }

    public HistoryWindow(HistoryViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        viewModel.DialogOwner = this;
        DataContext = viewModel;
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is HistoryViewModel vm)
        {
            await vm.LoadAsync();
            if (vm.SelectedItem is null && vm.Items.Count > 0)
            {
                vm.SelectedItem = vm.Items[0];
            }

            // The list's keyboard shortcuts (Delete, Ctrl+C, Enter) need focus inside the list.
            FocusSelectedEntry();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is HistoryViewModel vm)
        {
            vm.DialogOwner = null;
        }

        base.OnClosed(e);
    }

    private ListBox? EntryList => this.FindControl<ListBox>("Entries");

    private void OnEntriesSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list || list.SelectedItem is null)
        {
            return;
        }

        // Deleting an entry removes the focused row; move focus to the newly selected row so the keyboard keeps working.
        var focused = FocusManager?.GetFocusedElement() as Visual;
        var focusLost = focused is null || ReferenceEquals(focused, this) || !focused.IsEffectivelyVisible || focused.GetVisualRoot() is null;
        var selectedRow = list.ContainerFromItem(list.SelectedItem);
        var focusOnOtherRow = !focusLost && list.IsVisualAncestorOf(focused!)
            && (selectedRow is null || !(ReferenceEquals(selectedRow, focused) || selectedRow.IsVisualAncestorOf(focused!)));
        if (focusLost || focusOnOtherRow)
        {
            FocusSelectedEntry();
        }
    }

    private void FocusSelectedEntry() => Dispatcher.UIThread.Post(
        () =>
        {
            if (EntryList is not { } list)
            {
                return;
            }

            if (list.SelectedItem is { } selected)
            {
                list.ScrollIntoView(selected);
                if (list.ContainerFromItem(selected) is { } row && row.Focus())
                {
                    return;
                }
            }

            list.Focus();
        },
        DispatcherPriority.Loaded);
}
