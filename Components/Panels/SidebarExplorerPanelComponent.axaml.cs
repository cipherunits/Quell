using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using Quell.ViewModels;

namespace Quell.Components;

public partial class SidebarExplorerPanelComponent : UserControl
{
    private Point? _dbDragStartPoint;
    private PointerPressedEventArgs? _dbDragStartArgs;
    private DatabaseConnectionTreeNode? _dragCandidateDbNode;

    public SidebarExplorerPanelComponent()
    {
        InitializeComponent();

        AddHandler(ContextRequestedEvent, OnExplorerContextRequested, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnExplorerPointerPressed, RoutingStrategies.Tunnel);

        AddHandler(DragDrop.DragOverEvent, OnExplorerDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnExplorerDragLeave);
        AddHandler(DragDrop.DropEvent, OnExplorerDrop);
    }

    private void OnExplorerContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Source is Visual visual && HandleContextMenuRequest(visual))
        {
            e.Handled = true;
        }
    }

    private void OnExplorerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed &&
            e.Source is Visual visual &&
            HandleContextMenuRequest(visual))
        {
            e.Handled = true;
        }
    }

    private void OnTableNodePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        try
        {
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsLeftButtonPressed && e.ClickCount == 1 && (sender as Control)?.DataContext is TableTreeNode tableNode)
            {
                if (DataContext is SidebarViewModel vm)
                {
                    if (tableNode.IsProcedure)
                    {
                        _ = vm.OpenProcedureNodeAsync(tableNode);
                    }
                    else
                    {
                        _ = vm.SelectTableNode(tableNode);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SidebarExplorerPanelComponent] OnTableNodePointerPressed error: {ex.Message}");
        }
    }

    private void OnTableNodeDoubleTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            if ((sender as Control)?.DataContext is TableTreeNode tableNode && DataContext is SidebarViewModel vm)
            {
                e.Handled = true;
                if (tableNode.IsProcedure)
                {
                    _ = vm.OpenProcedureNodeAsync(tableNode);
                }
                else
                {
                    _ = vm.ExecuteTableLast100Async(tableNode);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SidebarExplorerPanelComponent] OnTableNodeDoubleTapped error: {ex.Message}");
        }
    }

    private void OnTableMetadataGroupPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        try
        {
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsLeftButtonPressed &&
                (sender as Control)?.DataContext is TableMetadataGroupNode groupNode &&
                DataContext is SidebarViewModel vm)
            {
                e.Handled = true;
                _ = vm.OpenTableMetadataGroupAsync(groupNode);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SidebarExplorerPanelComponent] OnTableMetadataGroupPointerPressed error: {ex.Message}");
        }
    }

    private void OnDatabaseNodePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if ((sender as Control)?.DataContext is DatabaseConnectionTreeNode dbNode && dbNode.Record.Id > 0)
        {
            _dbDragStartPoint = e.GetPosition(this);
            _dbDragStartArgs = e;
            _dragCandidateDbNode = dbNode;
        }
    }

    private async void OnDatabaseNodePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragCandidateDbNode == null || _dbDragStartPoint == null || _dbDragStartArgs == null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _dragCandidateDbNode = null;
            _dbDragStartPoint = null;
            _dbDragStartArgs = null;
            return;
        }

        var pos = e.GetPosition(this);
        var delta = pos - _dbDragStartPoint.Value;
        if (Math.Abs(delta.X) < 6 && Math.Abs(delta.Y) < 6) return;

        var dragged = _dragCandidateDbNode;
        var triggerArgs = _dbDragStartArgs;
        _dragCandidateDbNode = null;
        _dbDragStartPoint = null;
        _dbDragStartArgs = null;

        try
        {
            var data = new DataTransfer();
            var dtItem = new DataTransferItem();
            dtItem.SetText($"db:{dragged.Record.Id}");
            data.Add(dtItem);
            await DragDrop.DoDragDropAsync(triggerArgs, data, DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SidebarExplorerPanelComponent] Database DragDrop error: {ex.Message}");
        }
    }

    private void OnExplorerDragOver(object? sender, DragEventArgs e)
    {
        string? payload = e.DataTransfer.TryGetText();
        if (!string.IsNullOrEmpty(payload) && payload.StartsWith("db:", StringComparison.Ordinal))
        {
            var folderBorder = (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true);
            if (folderBorder?.DataContext is ConnectionFolderTreeNode connFolder)
            {
                connFolder.IsDragOver = true;
            }
            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void OnExplorerDragLeave(object? sender, DragEventArgs e)
    {
        var border = (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true);
        if (border?.DataContext is ConnectionFolderTreeNode connFolder)
        {
            connFolder.IsDragOver = false;
        }
    }

    private async void OnExplorerDrop(object? sender, DragEventArgs e)
    {
        string? payload = e.DataTransfer.TryGetText();
        if (!string.IsNullOrEmpty(payload) && payload.StartsWith("db:", StringComparison.Ordinal))
        {
            var border = (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true);
            string targetFolder = string.Empty;
            if (border?.DataContext is ConnectionFolderTreeNode connFolder)
            {
                connFolder.IsDragOver = false;
                targetFolder = connFolder.Name;
            }

            if (int.TryParse(payload.Substring(3), out int connId) && DataContext is SidebarViewModel vm)
            {
                await vm.MoveConnectionToFolderAsync(connId, targetFolder);
                e.Handled = true;
            }
        }
    }

    private bool HandleContextMenuRequest(Visual? visual)
    {
        if (visual == null) return false;

        var tvi = visual.FindAncestorOfType<TreeViewItem>(includeSelf: true);
        var itemContext = tvi?.DataContext ?? (visual as Control)?.DataContext;

        if (itemContext is DatabaseConnectionTreeNode dbNode)
        {
            var target = (Control?)tvi ?? visual as Control ?? this;
            ShowDatabaseContextMenu(target, dbNode);
            return true;
        }

        if (itemContext is TableTreeNode tableNode)
        {
            var target = (Control?)tvi ?? visual as Control ?? this;
            ShowTableContextMenu(target, tableNode);
            return true;
        }

        return false;
    }

    private static void ShowDatabaseContextMenu(Control targetControl, DatabaseConnectionTreeNode dbNode)
    {
        var menu = new ContextMenu();

        if (!dbNode.IsConnected)
        {
            var connectItem = new MenuItem
            {
                Header = "Connect",
                Icon = new FASymbolIcon { Symbol = FASymbol.Play, FontSize = 12, Foreground = Brush.Parse("#4F6FFF") }
            };
            connectItem.Click += async (_, _) => await dbNode.ConnectAsync();
            menu.Items.Add(connectItem);
        }
        else
        {
            var disconnectItem = new MenuItem
            {
                Header = "Disconnect",
                Icon = new FASymbolIcon { Symbol = FASymbol.Dismiss, FontSize = 12, Foreground = Brush.Parse("#F2677A") }
            };
            disconnectItem.Click += async (_, _) => await dbNode.DisconnectAsync();
            menu.Items.Add(disconnectItem);
        }

        menu.Items.Add(new Separator());

        var editItem = new MenuItem
        {
            Header = "Edit Connection…",
            Icon = new FASymbolIcon { Symbol = FASymbol.Settings, FontSize = 12, Foreground = Brush.Parse("#8A93A3") }
        };
        editItem.Click += (_, _) => dbNode.Edit();
        menu.Items.Add(editItem);

        var usersItem = new MenuItem
        {
            Header = "Users & Permissions…",
            Icon = new FASymbolIcon { Symbol = FASymbol.People, FontSize = 12, Foreground = Brush.Parse("#4F6FFF") }
        };
        usersItem.Click += async (_, _) => await dbNode.ManageUsersAsync();
        menu.Items.Add(usersItem);

        if (dbNode.IsConnected)
        {
            var refreshItem = new MenuItem
            {
                Header = "Refresh Tables",
                InputGesture = new KeyGesture(Key.F5),
                Icon = new FASymbolIcon { Symbol = FASymbol.Refresh, FontSize = 12, Foreground = Brush.Parse("#8A93A3") }
            };
            refreshItem.Click += async (_, _) => await dbNode.RefreshAsync();
            menu.Items.Add(refreshItem);
        }

        menu.Items.Add(new Separator());

        var deleteItem = new MenuItem
        {
            Header = "Delete Connection",
            Icon = new FASymbolIcon { Symbol = FASymbol.Delete, FontSize = 12, Foreground = Brush.Parse("#F2677A") }
        };
        deleteItem.Click += async (_, _) => await dbNode.DeleteAsync();
        menu.Items.Add(deleteItem);

        targetControl.ContextMenu = menu;
        menu.Open(targetControl);
    }

    private static void ShowTableContextMenu(Control targetControl, TableTreeNode tableNode)
    {
        var menu = new ContextMenu();

        var selectTop100Item = new MenuItem
        {
            Header = "Select top 100 rows",
            InputGesture = new KeyGesture(Key.Return),
            Icon = new FASymbolIcon { Symbol = FASymbol.Play, FontSize = 12, Foreground = Brush.Parse("#4F6FFF") }
        };
        selectTop100Item.Click += async (_, _) => await tableNode.ExecuteTop100Async();
        menu.Items.Add(selectTop100Item);

        var openDataItem = new MenuItem { Header = "Open table data" };
        openDataItem.Click += async (_, _) => await tableNode.OpenTableDataAsync();
        menu.Items.Add(openDataItem);

        var viewStructureItem = new MenuItem { Header = "View structure" };
        viewStructureItem.Click += async (_, _) => await tableNode.ViewStructureAsync();
        menu.Items.Add(viewStructureItem);

        var showDiagramItem = new MenuItem { Header = "Show in schema diagram" };
        showDiagramItem.Click += async (_, _) => await tableNode.ShowInDiagramAsync();
        menu.Items.Add(showDiagramItem);

        menu.Items.Add(new Separator());

        var scriptMenu = new MenuItem { Header = "Generate script" };
        var genSelect = new MenuItem { Header = "SELECT Script" };
        genSelect.Click += async (_, _) => await tableNode.GenerateScriptAsync("SELECT");
        var genDdl = new MenuItem { Header = "CREATE TABLE (DDL)" };
        genDdl.Click += async (_, _) => await tableNode.GenerateScriptAsync("DDL");
        var genInsert = new MenuItem { Header = "INSERT Template" };
        genInsert.Click += async (_, _) => await tableNode.GenerateScriptAsync("INSERT");
        var genUpdate = new MenuItem { Header = "UPDATE Template" };
        genUpdate.Click += async (_, _) => await tableNode.GenerateScriptAsync("UPDATE");
        var genDelete = new MenuItem { Header = "DELETE Template" };
        genDelete.Click += async (_, _) => await tableNode.GenerateScriptAsync("DELETE");
        scriptMenu.Items.Add(genSelect);
        scriptMenu.Items.Add(genDdl);
        scriptMenu.Items.Add(genInsert);
        scriptMenu.Items.Add(genUpdate);
        scriptMenu.Items.Add(genDelete);
        menu.Items.Add(scriptMenu);

        var copyNameItem = new MenuItem
        {
            Header = "Copy name",
            InputGesture = new KeyGesture(Key.C, KeyModifiers.Control),
            Icon = new FASymbolIcon { Symbol = FASymbol.Copy, FontSize = 12, Foreground = Brush.Parse("#8A93A3") }
        };
        copyNameItem.Click += async (_, _) => await tableNode.CopyTableNameAsync();
        menu.Items.Add(copyNameItem);

        var copyQualItem = new MenuItem { Header = "Copy qualified name" };
        copyQualItem.Click += async (_, _) => await tableNode.CopyQualifiedNameAsync();
        menu.Items.Add(copyQualItem);

        menu.Items.Add(new Separator());

        var refreshItem = new MenuItem
        {
            Header = "Refresh",
            InputGesture = new KeyGesture(Key.F5)
        };
        refreshItem.Click += async (_, _) => await tableNode.DatabaseNode.RefreshAsync();
        menu.Items.Add(refreshItem);

        if (tableNode.IsTable)
        {
            var truncateItem = new MenuItem
            {
                Header = "Truncate table…",
                Foreground = Brush.Parse("#F2677A")
            };
            truncateItem.Click += async (_, _) => await tableNode.TruncateTableAsync();
            menu.Items.Add(truncateItem);
        }

        targetControl.ContextMenu = menu;
        menu.Open(targetControl);
    }
}
