using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using Quell.Services;
using Quell.ViewModels;

namespace Quell.Components;

public partial class SidebarConnectionsPanelComponent : UserControl
{
    public SidebarConnectionsPanelComponent()
    {
        InitializeComponent();

        AddHandler(ContextRequestedEvent, OnConnectionsContextRequested, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnConnectionsPointerPressed, RoutingStrategies.Tunnel);
    }

    private void OnConnectionsContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Source is Visual visual && TryShowConnectionContextMenu(visual))
        {
            e.Handled = true;
        }
    }

    private void OnConnectionsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed &&
            e.Source is Visual visual &&
            TryShowConnectionContextMenu(visual))
        {
            e.Handled = true;
        }
    }

    private bool TryShowConnectionContextMenu(Visual visual)
    {
        var border = visual.FindAncestorOfType<Border>(includeSelf: true);
        if (border?.DataContext is ConnectionRecord connRecord)
        {
            ShowSavedConnectionContextMenu(border, connRecord);
            return true;
        }
        return false;
    }

    private void ShowSavedConnectionContextMenu(Control targetControl, ConnectionRecord record)
    {
        if (DataContext is not SidebarViewModel vm) return;

        var menu = new ContextMenu();

        if (!record.IsActive)
        {
            var connectItem = new MenuItem
            {
                Header = "Connect",
                Icon = new FASymbolIcon { Symbol = FASymbol.Play, FontSize = 12, Foreground = Brush.Parse("#4F6FFF") }
            };
            connectItem.Click += async (_, _) => await vm.ActivateConnection(record);
            menu.Items.Add(connectItem);
        }
        else
        {
            var disconnectItem = new MenuItem
            {
                Header = "Disconnect",
                Icon = new FASymbolIcon { Symbol = FASymbol.Dismiss, FontSize = 12, Foreground = Brush.Parse("#F2677A") }
            };
            disconnectItem.Click += async (_, _) => await vm.DisconnectSavedConnection(record);
            menu.Items.Add(disconnectItem);
        }

        menu.Items.Add(new Separator());

        var editItem = new MenuItem
        {
            Header = "Edit Connection…",
            Icon = new FASymbolIcon { Symbol = FASymbol.Settings, FontSize = 12, Foreground = Brush.Parse("#8A93A3") }
        };
        editItem.Click += (_, _) => vm.EditSavedConnection(record);
        menu.Items.Add(editItem);

        var usersItem = new MenuItem
        {
            Header = "Users & Permissions…",
            Icon = new FASymbolIcon { Symbol = FASymbol.People, FontSize = 12, Foreground = Brush.Parse("#4F6FFF") }
        };
        usersItem.Click += async (_, _) => await vm.ManageSavedConnectionUsersAsync(record);
        menu.Items.Add(usersItem);

        menu.Items.Add(new Separator());

        var deleteItem = new MenuItem
        {
            Header = "Delete Connection",
            Icon = new FASymbolIcon { Symbol = FASymbol.Delete, FontSize = 12, Foreground = Brush.Parse("#F2677A") }
        };
        deleteItem.Click += async (_, _) => await vm.DisconnectAndRemoveConnection(record);
        menu.Items.Add(deleteItem);

        targetControl.ContextMenu = menu;
        menu.Open(targetControl);
    }

    private void OnSavedConnectionDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ConnectionRecord record && DataContext is SidebarViewModel vm)
        {
            _ = vm.ActivateConnection(record);
        }
    }
}
