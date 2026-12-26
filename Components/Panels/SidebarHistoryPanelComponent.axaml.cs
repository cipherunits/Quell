using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Quell.ViewModels;

namespace Quell.Components;

public partial class SidebarHistoryPanelComponent : UserControl
{
    public SidebarHistoryPanelComponent()
    {
        InitializeComponent();
    }

    private void OnHistoryEntryPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null)
            return;

        if ((sender as Control)?.DataContext is HistoryEntryViewModel entry && DataContext is SidebarViewModel vm)
        {
            vm.SelectHistoryEntry(entry);
        }
    }
}
