using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Quell.ViewModels;

namespace Quell.Components;

public partial class NavbarDatabaseSwitcherComponent : UserControl
{
    public NavbarDatabaseSwitcherComponent()
    {
        InitializeComponent();
    }

    private void OnDatabaseSwitcherFlyoutOpened(object? sender, EventArgs e)
    {
        var mainVm = TopLevel.GetTopLevel(this)?.DataContext as MainViewModel
            ?? (VisualRoot as Window)?.DataContext as MainViewModel
            ?? this.FindAncestorOfType<Quell.Views.MainView>()?.DataContext as MainViewModel;
        var panel = this.FindControl<Border>("DatabaseSwitcherFlyoutPanel");
        if (panel != null && mainVm != null)
        {
            panel.DataContext = mainVm;
            mainVm.SwitcherSearchFilter = string.Empty;
            _ = mainVm.RefreshServerDatabasesForSwitcherAsync();
        }
    }

    private void OnSwitcherItemClicked(object? sender, RoutedEventArgs e)
    {
        var btn = this.FindControl<Button>("DatabaseSwitcherButton");
        btn?.Flyout?.Hide();
    }
}
