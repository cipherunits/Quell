using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Quell.ViewModels;

namespace Quell.Components;

public partial class ImpactPreviewComponent : UserControl
{
    private ImpactPreviewViewModel? _viewModel;

    public ImpactPreviewComponent()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.ColumnsChanged -= OnColumnsChanged;
        }

        _viewModel = DataContext as ImpactPreviewViewModel;
        if (_viewModel != null)
        {
            _viewModel.ColumnsChanged += OnColumnsChanged;
            if (_viewModel.ActiveColumns.Count > 0)
            {
                OnColumnsChanged(_viewModel.ActiveColumns);
            }
        }
    }

    private void OnColumnsChanged(IReadOnlyList<string> columns)
    {
        void ApplyColumns()
        {
            DiffDataGrid.SetCurrentValue(DataGrid.ItemsSourceProperty, null);
            try
            {
                while (DiffDataGrid.Columns.Count > 2)
                {
                    DiffDataGrid.Columns.RemoveAt(DiffDataGrid.Columns.Count - 1);
                }

                foreach (var colName in columns)
                {
                    var col = new DataGridTextColumn
                    {
                        Header = colName.ToUpperInvariant(),
                        Tag = colName,
                        Binding = new Binding($"[{colName}]"),
                        CanUserResize = true,
                        CanUserSort = false
                    };
                    col.CellStyleClasses.Add("diff-normal");
                    DiffDataGrid.Columns.Add(col);
                }
            }
            finally
            {
                DiffDataGrid.SetCurrentValue(DataGrid.ItemsSourceProperty, _viewModel?.DiffRows);
            }
        }

        if (Dispatcher.UIThread.CheckAccess()) ApplyColumns();
        else Dispatcher.UIThread.Post(ApplyColumns);
    }

    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is not ImpactDiffDisplayRow diffRow) return;

        Dispatcher.UIThread.Post(() =>
        {
            var cells = e.Row.GetVisualDescendants().OfType<DataGridCell>().ToList();
            int colIdx = 0;
            foreach (var cell in cells)
            {
                cell.Classes.Remove("diff-normal");
                cell.Classes.Remove("diff-changed");
                cell.Classes.Remove("diff-deleted");
                cell.Classes.Remove("diff-added");

                if (colIdx < 2)
                {
                    if (!cell.Classes.Contains("diff-gutter")) cell.Classes.Add("diff-gutter");
                }
                else if (_viewModel != null && colIdx - 2 < _viewModel.ActiveColumns.Count)
                {
                    string colName = _viewModel.ActiveColumns[colIdx - 2];
                    if (diffRow.IsDeleted)
                    {
                        cell.Classes.Add("diff-deleted");
                    }
                    else if (diffRow.IsAdded)
                    {
                        cell.Classes.Add("diff-added");
                    }
                    else if (diffRow.IsColumnChanged(colName))
                    {
                        cell.Classes.Add("diff-changed");
                    }
                    else
                    {
                        cell.Classes.Add("diff-normal");
                    }
                }
                colIdx++;
            }
        }, DispatcherPriority.Loaded);
    }
}
