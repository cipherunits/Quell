using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Quell.ViewModels;

namespace Quell.Components;

public partial class SidebarSavedQueriesPanelComponent : UserControl
{
    private Point? _dragStartPoint;
    private PointerPressedEventArgs? _dragStartArgs;
    private SavedQueryItemViewModel? _dragCandidateItem;

    public SidebarSavedQueriesPanelComponent()
    {
        InitializeComponent();

        AddHandler(DragDrop.DragOverEvent, OnSavedQueryDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnSavedQueryDragLeave);
        AddHandler(DragDrop.DropEvent, OnSavedQueryDrop);
    }

    private void OnSavedFolderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            (sender as Control)?.DataContext is SavedQueryFolderViewModel folder)
        {
            folder.IsExpanded = !folder.IsExpanded;
        }
    }

    private void OnSavedQueryPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if ((sender as Control)?.DataContext is SavedQueryItemViewModel item)
        {
            if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null)
                return;

            if (DataContext is SidebarViewModel vm)
            {
                vm.SelectSavedQueryItem(item);
            }

            _dragStartPoint = e.GetPosition(this);
            _dragStartArgs = e;
            _dragCandidateItem = item;
        }
    }

    private async void OnSavedQueryPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragCandidateItem == null || _dragStartPoint == null || _dragStartArgs == null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _dragCandidateItem = null;
            _dragStartPoint = null;
            _dragStartArgs = null;
            return;
        }

        var pos = e.GetPosition(this);
        var delta = pos - _dragStartPoint.Value;
        if (Math.Abs(delta.X) < 6 && Math.Abs(delta.Y) < 6) return;

        var dragged = _dragCandidateItem;
        var triggerArgs = _dragStartArgs;
        _dragCandidateItem = null;
        _dragStartPoint = null;
        _dragStartArgs = null;

        try
        {
            var data = new DataTransfer();
            var dtItem = new DataTransferItem();
            dtItem.SetText(dragged.Id.ToString());
            data.Add(dtItem);
            await DragDrop.DoDragDropAsync(triggerArgs, data, DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SidebarSavedQueriesPanelComponent] DragDrop error: {ex.Message}");
        }
    }

    private void OnSavedQueryDragOver(object? sender, DragEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true)?.DataContext is SavedQueryFolderViewModel folder)
        {
            folder.IsDragOver = true;
            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void OnSavedQueryDragLeave(object? sender, DragEventArgs e)
    {
        var border = (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true);
        if (border?.DataContext is SavedQueryFolderViewModel folder)
        {
            folder.IsDragOver = false;
        }
    }

    private async void OnSavedQueryDrop(object? sender, DragEventArgs e)
    {
        string? payload = e.DataTransfer.TryGetText();
        var sqBorder = (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true);
        if (sqBorder?.DataContext is SavedQueryFolderViewModel folder)
        {
            folder.IsDragOver = false;
            if (int.TryParse(payload, out int queryId) && DataContext is SidebarViewModel vm)
            {
                await vm.MoveSavedQueryToFolderAsync(queryId, folder.Name);
                e.Handled = true;
            }
        }
    }

    private void OnSavedQueryDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is SavedQueryItemViewModel item && DataContext is SidebarViewModel vm)
        {
            vm.OpenSavedQueryInNewTab(item);
        }
    }

    private async void OnSavedQueryRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if ((sender as Control)?.DataContext is not SavedQueryItemViewModel item || DataContext is not SidebarViewModel vm)
            return;

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await vm.CommitRenameSavedQueryAsync(item);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            vm.CancelRenameSavedQuery(item);
        }
    }

    private async void OnSavedQueryRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is SavedQueryItemViewModel item &&
            item.IsRenaming &&
            DataContext is SidebarViewModel vm)
        {
            await vm.CommitRenameSavedQueryAsync(item);
        }
    }
}
