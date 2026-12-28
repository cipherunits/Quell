using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.Services.DemoData;
using Quell.Services.TimeMachine;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Quell.ViewModels;

public sealed record PasteCellSlot(QueryResultRow Row, string ColumnName, int MatrixRow, int MatrixCol);

public partial class QueryResultRow : ObservableObject
{
    [ObservableProperty]
    private int _rowIndex;

    [ObservableProperty]
    private int _id;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _role = string.Empty;

    [ObservableProperty]
    private string _course = string.Empty;

    [ObservableProperty]
    private string _status = "Active";

    [ObservableProperty]
    private string _createdAt = string.Empty;

    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> OriginalValues { get; } = new(StringComparer.OrdinalIgnoreCase);

#pragma warning disable MVVMTK0034
    public void SetRawValue(string key, string value)
    {
        Values[key] = value;
        switch (key.ToUpperInvariant())
        {
            case "ID":
                if (int.TryParse(value, out int idVal)) _id = idVal;
                break;
            case "NAME":
                _name = value;
                break;
            case "EMAIL":
                _email = value;
                break;
            case "ROLE":
                _role = value;
                break;
            case "COURSE":
                _course = value;
                break;
            case "STATUS":
                _status = value;
                break;
            case "CREATED AT" or "CREATEDAT":
                _createdAt = value;
                break;
        }
    }
#pragma warning restore MVVMTK0034

    public string this[string key]
    {
        get
        {
            if (Values.TryGetValue(key, out var val))
                return val;

            return key.ToUpperInvariant() switch
            {
                "ROW #" or "ROWINDEX" => RowIndex.ToString(),
                "ID" => Id.ToString(),
                "NAME" => Name,
                "EMAIL" => Email,
                "ROLE" => Role,
                "COURSE" => Course,
                "STATUS" => Status,
                "CREATED AT" or "CREATEDAT" => CreatedAt,
                _ => string.Empty
            };
        }
        set
        {
            Values[key] = value;
            OnPropertyChanged("Item[]");
            switch (key.ToUpperInvariant())
            {
                case "ID":
                    if (int.TryParse(value, out int idVal)) Id = idVal;
                    break;
                case "NAME":
                    Name = value;
                    break;
                case "EMAIL":
                    Email = value;
                    break;
                case "ROLE":
                    Role = value;
                    break;
                case "COURSE":
                    Course = value;
                    break;
                case "STATUS":
                    Status = value;
                    break;
                case "CREATED AT" or "CREATEDAT":
                    CreatedAt = value;
                    break;
            }
        }
    }
}

public partial class QueryResultTableViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _searchFilter = string.Empty;

    [ObservableProperty]
    private string _lastExecutedQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteractWithTable))]
    private bool _isRefreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowNoFilterMatchesState))]
    [NotifyPropertyChangedFor(nameof(CanInteractWithTable))]
    private bool _isLoading;

    [ObservableProperty]
    private string _loadingMessage = "Loading table data...";

    [ObservableProperty]
    private string _loadingElapsedText = "0.0 s";

    public Action? CancelQueryCallback { get; set; }

    [RelayCommand]
    private void CancelQuery()
    {
        LoadingMessage = "Cancelling query...";
        CancelQueryCallback?.Invoke();
    }

    public bool CanInteractWithTable => !IsLoading && !IsRefreshing;

    public Func<Task>? RefreshCallback { get; set; }

    public Func<bool>? CheckConnectionCallback { get; set; }

    private bool HasLiveConnection => IsConnectedToDatabase || (CheckConnectionCallback?.Invoke() ?? false);

    private readonly List<QueryResultRow> _allRows = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowNoFilterMatchesState))]
    [NotifyPropertyChangedFor(nameof(PaginationStatusText))]
    private int _totalRows;

    public string PaginationStatusText
    {
        get
        {
            if (TotalRows == 0) return "0 rows";
            if (!string.IsNullOrWhiteSpace(SearchFilter) && Rows.Count != TotalRows)
            {
                return $"{Rows.Count:N0} of {TotalRows:N0} rows (filtered)";
            }
            return $"{TotalRows:N0} rows";
        }
    }

    [ObservableProperty]
    private string _executionTime = string.Empty;

    [ObservableProperty]
    private string _targetDatabaseName = "(No Connection)";

    [ObservableProperty]
    private string _currentTableName = string.Empty;

    [ObservableProperty]
    private DatabaseType _currentDatabaseType = DatabaseType.MSSQL;

    [ObservableProperty]
    private bool _isConnectedToDatabase;

    [ObservableProperty]
    private string _primaryKeyColumnName = string.Empty;

    [ObservableProperty]
    private bool _hasPrimaryKey;

    public bool HasRows => Rows != null && Rows.Count > 0;
    public bool ShowEmptyState => TotalRows == 0 && !HasRows && !IsLoading;
    public bool ShowNoFilterMatchesState => TotalRows > 0 && !HasRows && !IsLoading;

    public string EmptyStateTitle => _lastColumns != null && _lastColumns.Count > 0
        ? "Query Returned 0 Rows"
        : "No Query Results";

    public string EmptyStateSubtitle
    {
        get
        {
            if (_lastColumns == null || _lastColumns.Count == 0)
            {
                return "Execute a query (F5) or select a table from Object Explorer to view data.";
            }

            string colsPreview = string.Join(", ", _lastColumns.Take(8));
            if (_lastColumns.Count > 8)
            {
                colsPreview += $", +{_lastColumns.Count - 8} more";
            }

            return !string.IsNullOrWhiteSpace(ExecutionTime)
                ? $"Columns: {colsPreview} · {ExecutionTime}"
                : $"Columns: {colsPreview}";
        }
    }

    [RelayCommand]
    public void ClearSearchFilter()
    {
        SearchFilter = string.Empty;
    }

    partial void OnTotalRowsChanged(int value)
    {
        OnPropertyChanged(nameof(IsFormulaBarVisible));
    }

    partial void OnSearchFilterChanged(string value)
    {
        ApplyFilter(value);
    }

    public void ApplyFilter(string? filter)
    {
        if (_allRows.Count == 0 && Rows.Count > 0)
        {
            _allRows.AddRange(Rows);
        }

        TotalRows = _allRows.Count;

        if (string.IsNullOrWhiteSpace(filter))
        {
            if (Rows.Count != _allRows.Count)
            {
                Rows.ReplaceAll(_allRows);
            }
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(ShowNoFilterMatchesState));
            OnPropertyChanged(nameof(PaginationStatusText));
            return;
        }

        string term = filter.Trim();
        var filtered = _allRows.Where(r => MatchesFilter(r, term)).ToList();

        Rows.ReplaceAll(filtered);
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowNoFilterMatchesState));
        OnPropertyChanged(nameof(PaginationStatusText));
    }

    private static bool MatchesFilter(QueryResultRow row, string term)
    {
        if (row.Values.Count > 0)
        {
            foreach (var val in row.Values.Values)
            {
                if (val != null && val.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        return (row.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) == true) ||
               (row.Email?.Contains(term, StringComparison.OrdinalIgnoreCase) == true) ||
               (row.Role?.Contains(term, StringComparison.OrdinalIgnoreCase) == true) ||
               (row.Course?.Contains(term, StringComparison.OrdinalIgnoreCase) == true) ||
               (row.Status?.Contains(term, StringComparison.OrdinalIgnoreCase) == true) ||
               (row.CreatedAt?.Contains(term, StringComparison.OrdinalIgnoreCase) == true) ||
               row.Id.ToString().Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    public HashSet<string> PrimaryKeyColumns { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsColumnPrimaryKey(string? columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName)) return false;
        return PrimaryKeyColumns.Contains(columnName);
    }

    public Dictionary<string, ForeignKeyRelation> ForeignKeyRelations { get; } = new(StringComparer.OrdinalIgnoreCase);

    public TableSchemaDetail? CurrentTableSchema { get; private set; }

    public Dictionary<string, ColumnMetadata> ColumnMetadataMap { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Func<string, string, string?, string?, Task>? NavigateToForeignKeyCallback { get; set; }

    public bool IsColumnForeignKey(string? columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName)) return false;
        return ForeignKeyRelations.ContainsKey(columnName);
    }

    public ForeignKeyRelation? GetForeignKeyRelation(string? columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName)) return null;
        return ForeignKeyRelations.TryGetValue(columnName, out var rel) ? rel : null;
    }

    public ColumnMetadata? GetColumnMetadata(string? columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName)) return null;
        return ColumnMetadataMap.TryGetValue(columnName, out var col) ? col : null;
    }

    public string? GetColumnDataType(string? columnName)
        => GetColumnMetadata(columnName)?.FormattedDataType;

    public bool IsColumnNullable(string? columnName)
        => GetColumnMetadata(columnName)?.IsNullable ?? true;

    public bool IsColumnIdentity(string? columnName)
        => GetColumnMetadata(columnName)?.IsIdentity ?? false;

    public string GetColumnHeaderTooltip(string columnName)
    {
        var meta = GetColumnMetadata(columnName);
        var fk = GetForeignKeyRelation(columnName);
        bool isPk = IsColumnPrimaryKey(columnName);

        var parts = new List<string>();
        if (meta != null)
        {
            parts.Add($"{meta.Name}: {meta.FormattedDataType}");
            parts.Add(meta.IsNullable ? "NULL" : "NOT NULL");
            if (meta.IsIdentity) parts.Add("IDENTITY");
            if (meta.IsUnique && !isPk) parts.Add("UNIQUE");
            if (!string.IsNullOrWhiteSpace(meta.DefaultValue)) parts.Add($"DEFAULT {meta.DefaultValue}");
        }
        else
        {
            parts.Add(columnName);
        }

        if (isPk) parts.Add("Primary Key");
        if (fk != null) parts.Add($"FK -> {fk.TargetTable}({fk.TargetColumn})");
        if (!string.IsNullOrWhiteSpace(meta?.Description)) parts.Add(meta.Description);

        return string.Join(" • ", parts);
    }

    public void ClearMetadata()
    {
        PrimaryKeyColumns.Clear();
        PrimaryKeyColumnName = string.Empty;
        HasPrimaryKey = false;
        ForeignKeyRelations.Clear();
        ColumnMetadataMap.Clear();
        CurrentTableSchema = null;
    }

    public void SetForeignKeyRelations(IEnumerable<ForeignKeyRelation> fks)
    {
        ApplyForeignKeyRelations(fks);

        if (_lastColumns != null)
        {
            ColumnsChanged?.Invoke(_lastColumns);
        }
    }

    public void SetTableMetadata(IEnumerable<string> pks, IEnumerable<ForeignKeyRelation> fks)
    {
        ApplyPrimaryKeys(pks);
        ApplyForeignKeyRelations(fks);

        if (_lastColumns != null)
        {
            ColumnsChanged?.Invoke(_lastColumns);
        }
    }

    /// <summary>
    /// Applies full table schema metadata from DatabaseMetadataService and refreshes columns if already bound.
    /// </summary>
    public void SetTableSchema(TableSchemaDetail? schema)
    {
        PrepareTableSchema(schema);

        if (_lastColumns != null)
        {
            ColumnsChanged?.Invoke(_lastColumns);
        }
    }

    /// <summary>
    /// Applies PK/FK metadata silently before SetResults runs so DataGrid columns are only built once.
    /// </summary>
    public void PrepareTableMetadata(IEnumerable<string> pks, IEnumerable<ForeignKeyRelation> fks)
    {
        ApplyPrimaryKeys(pks);
        ApplyForeignKeyRelations(fks);
    }

    /// <summary>
    /// Applies full table schema metadata silently before SetResults runs so DataGrid columns are only built once.
    /// </summary>
    public void PrepareTableSchema(TableSchemaDetail? schema)
    {
        CurrentTableSchema = schema;
        ColumnMetadataMap.Clear();

        if (schema == null)
        {
            PrimaryKeyColumns.Clear();
            PrimaryKeyColumnName = string.Empty;
            HasPrimaryKey = false;
            ForeignKeyRelations.Clear();
            return;
        }

        foreach (var col in schema.Columns)
        {
            if (!string.IsNullOrWhiteSpace(col.Name) && !ColumnMetadataMap.ContainsKey(col.Name))
            {
                ColumnMetadataMap[col.Name] = col;
            }
        }

        ApplyPrimaryKeys(schema.PrimaryKeyColumns);
        ApplyForeignKeyRelations(schema.ForeignKeys);
    }

    /// <summary>
    /// Loads and applies table metadata directly via DatabaseMetadataService.
    /// </summary>
    public async Task<TableSchemaDetail?> LoadTableMetadataAsync(
        string tableName,
        string? sessionKey = null,
        bool forceRefresh = false)
    {
        if (string.IsNullOrWhiteSpace(tableName)) return null;
        var schema = await DatabaseMetadataService.Instance
            .GetTableSchemaAsync(tableName, sessionKey, forceRefresh)
            .ConfigureAwait(false);
        if (schema != null)
        {
            SetTableSchema(schema);
        }
        return schema;
    }

    private void ApplyForeignKeyRelations(IEnumerable<ForeignKeyRelation> fks)
    {
        ForeignKeyRelations.Clear();
        foreach (var fk in fks)
        {
            if (!string.IsNullOrWhiteSpace(fk.ColumnName))
            {
                ForeignKeyRelations[fk.ColumnName] = fk;
            }
        }
    }

    public record TableNavigationState(
        string TableName,
        string ExecutedQuery,
        IReadOnlyList<string> Columns,
        List<QueryResultRow> Rows,
        string ExecutionTime,
        string SourceDescription,
        Dictionary<string, ForeignKeyRelation> FkRelations,
        HashSet<string> PrimaryKeys,
        TableSchemaDetail? Schema = null,
        string SearchFilter = "");

    private readonly Stack<TableNavigationState> _navigationHistory = new();

    [ObservableProperty]
    private bool _canNavigateBack;

    [ObservableProperty]
    private string _navigateBackText = string.Empty;

    [ObservableProperty]
    private string _navigationBreadcrumbText = string.Empty;

    public ForeignKeyInspectorModalViewModel ForeignKeyInspectorModal { get; } = new();

    public void PushNavigationState(string sourceDescription)
    {
        var sourceRows = _allRows.Count > 0 ? _allRows : Rows.ToList();
        if (sourceRows.Count > 0 && !string.IsNullOrEmpty(CurrentTableName))
        {
            var rowsCopy = new List<QueryResultRow>(sourceRows);
            var fksCopy = new Dictionary<string, ForeignKeyRelation>(ForeignKeyRelations, StringComparer.OrdinalIgnoreCase);
            var pksCopy = new HashSet<string>(PrimaryKeyColumns, StringComparer.OrdinalIgnoreCase);

            var state = new TableNavigationState(
                CurrentTableName,
                LastExecutedQuery,
                LastColumns != null ? new List<string>(LastColumns) : new List<string>(),
                rowsCopy,
                ExecutionTime,
                sourceDescription,
                fksCopy,
                pksCopy,
                CurrentTableSchema,
                SearchFilter);

            _navigationHistory.Push(state);
            CanNavigateBack = true;
            NavigateBackText = $"Back to {CurrentTableName}";
            NavigationBreadcrumbText = sourceDescription;
        }
    }

    [RelayCommand]
    public void NavigateBack()
    {
        if (_navigationHistory.Count > 0)
        {
            var prev = _navigationHistory.Pop();
            CurrentTableName = prev.TableName;
            LastExecutedQuery = prev.ExecutedQuery;
            if (prev.Schema != null)
            {
                PrepareTableSchema(prev.Schema);
            }
            else
            {
                CurrentTableSchema = null;
                ColumnMetadataMap.Clear();
                PrepareTableMetadata(prev.PrimaryKeys, prev.FkRelations.Values);
            }
            SearchFilter = prev.SearchFilter;
            SetResults(prev.Columns, prev.Rows, prev.ExecutionTime);

            LastQueryMessage = $"Returned to {prev.TableName} ({prev.Rows.Count} rows)";
            HasLastQueryMessage = true;

            CanNavigateBack = _navigationHistory.Count > 0;
            if (CanNavigateBack)
            {
                var top = _navigationHistory.Peek();
                NavigateBackText = $"Back to {top.TableName}";
                NavigationBreadcrumbText = top.SourceDescription;
            }
            else
            {
                NavigateBackText = string.Empty;
                NavigationBreadcrumbText = string.Empty;
            }
        }
    }

    public async Task InspectForeignKeyAsync(string columnName, string? cellValue)
    {
        if (string.IsNullOrWhiteSpace(cellValue) || cellValue.Equals("NULL", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var rel = GetForeignKeyRelation(columnName);
        if (rel == null) return;

        await ForeignKeyInspectorModal.OpenAsync(
            sourceTable: CurrentTableName,
            sourceColumn: columnName,
            sourceValue: cellValue,
            targetTable: rel.TargetTable,
            targetColumn: rel.TargetColumn,
            dbType: CurrentDatabaseType,
            constraintName: rel.ConstraintName);
    }

    public async Task NavigateToForeignKeyAsync(string columnName, string? cellValue)
    {
        if (string.IsNullOrWhiteSpace(cellValue) || cellValue.Equals("NULL", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var rel = GetForeignKeyRelation(columnName);
        if (rel == null) return;

        if (NavigateToForeignKeyCallback != null)
        {
            await NavigateToForeignKeyCallback.Invoke(rel.TargetTable, rel.TargetColumn, cellValue, columnName);
        }
    }

    public void SetPrimaryKeys(IEnumerable<string> pks)
    {
        ApplyPrimaryKeys(pks);

        if (_lastColumns != null)
        {
            ColumnsChanged?.Invoke(_lastColumns);
        }
    }

    private void ApplyPrimaryKeys(IEnumerable<string> pks)
    {
        PrimaryKeyColumns.Clear();
        foreach (var pk in pks)
        {
            if (!string.IsNullOrWhiteSpace(pk))
            {
                PrimaryKeyColumns.Add(pk);
            }
        }
        if (PrimaryKeyColumns.Count > 0)
        {
            PrimaryKeyColumnName = string.Join(", ", PrimaryKeyColumns);
            HasPrimaryKey = true;
        }
        else
        {
            PrimaryKeyColumnName = string.Empty;
            HasPrimaryKey = false;
        }
    }

    private IReadOnlyList<string>? _lastColumns;
    public IReadOnlyList<string>? LastColumns => _lastColumns;

    [ObservableProperty]
    private string _lastQueryMessage = string.Empty;

    [ObservableProperty]
    private bool _hasLastQueryMessage;

    [ObservableProperty]
    private int _currentPage = 1;

    [ObservableProperty]
    private int _totalPages = 1;

    [ObservableProperty]
    private QueryResultRow? _selectedRow;

    [ObservableProperty]
    private string _selectionStatus = "Click a cell to select it · drag or Shift-click for a range";

    [ObservableProperty]
    private string _uiModel = "ExcelClassic";

    [ObservableProperty]
    private bool _showFormulaBar = true;

    [ObservableProperty]
    private bool _showExcelColumnLetters = true;

    [ObservableProperty]
    private bool _showColumnDataTypes;

    [ObservableProperty]
    private bool _showExcelStatusStats = true;

    [ObservableProperty]
    private string _stripingMode = "Rows";

    [ObservableProperty]
    private string _gridLinesMode = "All";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveCell))]
    private string _activeCellReference = "—";

    [ObservableProperty]
    private string _activeCellColumnName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveCellDataType))]
    private string _activeCellDataType = string.Empty;

    [ObservableProperty]
    private string _activeCellFormulaText = string.Empty;

    [ObservableProperty]
    private bool _activeCellIsNull;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExcelStats))]
    private string _excelStatsText = string.Empty;

    public bool HasActiveCell => !string.IsNullOrEmpty(ActiveCellReference) && ActiveCellReference != "—";
    public bool HasActiveCellDataType => !string.IsNullOrEmpty(ActiveCellDataType);
    public bool HasExcelStats => ShowExcelStatusStats && !string.IsNullOrEmpty(ExcelStatsText);
    public bool IsFormulaBarVisible => ShowFormulaBar && HasRows;

    public Action? CopyActiveCellCallback { get; set; }
    public Action? EditActiveCellCallback { get; set; }

    [RelayCommand]
    private void CopyActiveCellFromFormulaBar() => CopyActiveCellCallback?.Invoke();

    [RelayCommand]
    private void EditActiveCellFromFormulaBar() => EditActiveCellCallback?.Invoke();

    public static string ToExcelColumnName(int oneBasedColumn)
    {
        if (oneBasedColumn <= 0) return "?";
        var chars = new Stack<char>();
        int n = oneBasedColumn;
        while (n > 0)
        {
            n--;
            chars.Push((char)('A' + (n % 26)));
            n /= 26;
        }
        return new string(chars.ToArray());
    }

    public void UpdateActiveCellInfo(string cellRef, string columnName, string? value, string? statsText)
    {
        ActiveCellReference = cellRef;
        ActiveCellColumnName = columnName;
        ActiveCellDataType = GetColumnDataType(columnName) ?? string.Empty;
        ActiveCellIsNull = value == null || value.Equals("NULL", StringComparison.OrdinalIgnoreCase);
        ActiveCellFormulaText = value ?? string.Empty;
        ExcelStatsText = statsText ?? string.Empty;
        OnPropertyChanged(nameof(IsFormulaBarVisible));
    }

    public void ClearActiveCellInfo()
    {
        ActiveCellReference = "—";
        ActiveCellColumnName = string.Empty;
        ActiveCellDataType = string.Empty;
        ActiveCellFormulaText = string.Empty;
        ActiveCellIsNull = false;
        ExcelStatsText = string.Empty;
        OnPropertyChanged(nameof(IsFormulaBarVisible));
    }

    public void ApplyTableCustomization(TableCustomizationRecord custom)
    {
        bool rebuildColumns =
            ShowExcelColumnLetters != custom.ShowExcelColumnLetters ||
            ShowColumnDataTypes != custom.ShowColumnDataTypes ||
            !string.Equals(StripingMode, custom.StripingMode, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(UiModel, custom.UiModel, StringComparison.OrdinalIgnoreCase);

        UiModel = custom.UiModel;
        ShowFormulaBar = custom.ShowFormulaBar;
        ShowExcelColumnLetters = custom.ShowExcelColumnLetters;
        ShowColumnDataTypes = custom.ShowColumnDataTypes;
        ShowExcelStatusStats = custom.ShowExcelStatusStats;
        StripingMode = custom.StripingMode;
        GridLinesMode = custom.GridLinesMode;

        OnPropertyChanged(nameof(IsFormulaBarVisible));
        OnPropertyChanged(nameof(HasExcelStats));

        if (rebuildColumns && _lastColumns != null && _lastColumns.Count > 0)
        {
            ColumnsChanged?.Invoke(_lastColumns);
        }
    }

    public Func<string?>? CopySelection { get; set; }

    public Func<string?>? CopyFocusedRow { get; set; }

    public EditCellModalViewModel EditCellModal { get; } = new();

    public Action<string, string, string?, Action>? RequestConfirmation { get; set; }

    public Func<string, Task<bool>>? ExecuteQueryCallback { get; set; }

    public Func<string, Task<(bool Success, string? ErrorMessage)>>? ExecuteQueryDetailedCallback { get; set; }

    public Action<string>? InsertQueryToEditorCallback { get; set; }

    public Func<IReadOnlyList<QueryResultRow>>? GetSelectedRowsCallback { get; set; }

    public Func<IReadOnlyList<string>>? GetSelectedColumnsCallback { get; set; }

    public Func<Task<string?>>? GetClipboardTextCallback { get; set; }

    public Func<int, int, IReadOnlyList<PasteCellSlot>>? ResolvePasteTargetsCallback { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UndoButtonTooltip))]
    private bool _canUndoLastDbEdit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UndoButtonTooltip))]
    private string _lastUndoDescription = string.Empty;

    [ObservableProperty]
    private bool _isUndoingDbEdit;

    public string UndoButtonTooltip => CanUndoLastDbEdit && !string.IsNullOrWhiteSpace(LastUndoDescription)
        ? $"Undo Last DB Edit: {LastUndoDescription}"
        : "No committed grid edit or delete to undo for this database";

    private sealed record DemoUndoEntry(
        string SummaryText,
        GridMutationType OperationType,
        List<(QueryResultRow Row, string ColumnName, string OldValue)>? CellEdits = null,
        List<(QueryResultRow Row, int OriginalIndex)>? DeletedRows = null);

    private readonly Stack<DemoUndoEntry> _demoUndoStack = new();

    public Func<GridMutationType, string, DatabaseType, string, string, int, string, Task>? RecordGridMutationCallback { get; set; }
    public Func<Task<GridMutationAuditRecord?>>? GetLatestUndoMutationCallback { get; set; }
    public Func<GridMutationAuditRecord, Task<(bool Success, string Message)>>? ExecuteUndoMutationCallback { get; set; }
    public Func<string, IReadOnlyList<string>, Task<bool>>? CheckIdentityColumnCallback { get; set; }

    public event Action? ResultsUpdating;
    public event Action<IReadOnlyList<string>>? ColumnsChanged;
    public event Action? ResultsUpdated;

    public BulkObservableCollection<QueryResultRow> Rows { get; } = new();

    public QueryResultTableViewModel()
    {
        EditCellModal.OnUpdatedCallback = msg =>
        {
            LastQueryMessage = msg;
            HasLastQueryMessage = true;
        };

        EditCellModal.OnLocalMutationCommittedCallback = (opType, summary, changes) =>
        {
            if (!HasLiveConnection && changes.Count > 0)
            {
                _demoUndoStack.Push(new DemoUndoEntry(
                    summary,
                    opType,
                    CellEdits: changes.Select(c => (c.Row, c.ColumnName, c.OldValue)).ToList()));
                _ = RefreshUndoStateAsync();
            }
        };

        ApplyTableCustomization(ThemeService.Instance.CurrentTableCustomization);
        ThemeService.Instance.TableCustomizationChanged += (_, custom) =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ApplyTableCustomization(custom));
        };
    }

    public void SetResults(IReadOnlyList<string> columns, IReadOnlyList<QueryResultRow> newRows, string execTime)
    {
        void Apply()
        {
            try
            {
                IsLoading = false;
                _lastColumns = columns;
                _allRows.Clear();
                _allRows.AddRange(newRows);

                foreach (var r in newRows)
                {
                    foreach (var kvp in r.Values)
                    {
                        r.OriginalValues[kvp.Key] = kvp.Value;
                    }
                }

                SelectedRow = null;

                var matchingPks = PrimaryKeyColumns
                    .Where(pk => columns.Contains(pk, StringComparer.OrdinalIgnoreCase))
                    .ToList();
                if (matchingPks.Count > 0)
                {
                    HasPrimaryKey = true;
                    PrimaryKeyColumnName = string.Join(", ", matchingPks);
                }
                else
                {
                    PrimaryKeyColumns.Clear();
                    HasPrimaryKey = false;
                    PrimaryKeyColumnName = string.Empty;
                }

                ResultsUpdating?.Invoke();
                try
                {
                    // Notify column changes while DataGrid ItemsSource is detached so Avalonia 12
                    // purges recycled rows cleanly and never leaves cell-count mismatches.
                    ColumnsChanged?.Invoke(columns);

                    // Populate new rows
                    Rows.ReplaceAll(newRows);
                    TotalRows = _allRows.Count;

                    if (!string.IsNullOrWhiteSpace(SearchFilter))
                    {
                        ApplyFilter(SearchFilter);
                    }
                    ExecutionTime = execTime;
                }
                finally
                {
                    ResultsUpdated?.Invoke();
                }

                OnPropertyChanged(nameof(HasRows));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(ShowNoFilterMatchesState));
                OnPropertyChanged(nameof(EmptyStateTitle));
                OnPropertyChanged(nameof(EmptyStateSubtitle));
                OnPropertyChanged(nameof(PaginationStatusText));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[QueryResultTableViewModel] Apply results error: {ex.Message}");
            }
        }

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Apply();
        }
        else if (ColumnsChanged == null || Avalonia.Application.Current?.ApplicationLifetime == null)
        {
            // Headless verification or background unit run with no active UI message pump
            Apply();
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
        }
    }

    public void OpenEditCell(QueryResultRow? row, string? columnName = null)
    {
        if (!HasRows) return;

        var selectedRows = GetSelectedRowsCallback?.Invoke();
        var selectedCols = GetSelectedColumnsCallback?.Invoke();

        if (selectedRows != null && selectedRows.Count > 1)
        {
            var cols = !string.IsNullOrWhiteSpace(columnName) && columnName != "ROW #"
                ? new[] { columnName }
                : (selectedCols != null && selectedCols.Count > 0 ? selectedCols : Array.Empty<string>());
            if (cols.Count == 0) return;

            EditCellModal.OpenBatch(selectedRows, cols, CurrentTableName, CurrentDatabaseType, PrimaryKeyColumns);
            return;
        }

        var targetRow = row ?? selectedRows?.FirstOrDefault() ?? SelectedRow ?? Rows.FirstOrDefault();
        if (targetRow == null) return;

        string? col = !string.IsNullOrWhiteSpace(columnName) && columnName != "ROW #"
            ? columnName
            : selectedCols?.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(col) || col == "ROW #") return;

        EditCellModal.Open(targetRow, col, CurrentTableName, CurrentDatabaseType, PrimaryKeyColumns);
    }

    [RelayCommand]
    public void OpenEditSelectedCell()
    {
        if (!HasRows) return;

        var selectedRows = GetSelectedRowsCallback?.Invoke();
        var selectedCols = GetSelectedColumnsCallback?.Invoke();

        if (selectedRows != null && selectedRows.Count > 1)
        {
            if (selectedCols == null || selectedCols.Count == 0) return;
            EditCellModal.OpenBatch(selectedRows, selectedCols, CurrentTableName, CurrentDatabaseType, PrimaryKeyColumns);
            return;
        }

        var row = selectedRows?.FirstOrDefault() ?? SelectedRow ?? Rows.FirstOrDefault();
        string? col = selectedCols?.FirstOrDefault();
        if (row == null || string.IsNullOrWhiteSpace(col) || col == "ROW #") return;

        OpenEditCell(row, col);
    }

    [RelayCommand]
    public void GenerateUpdateQuery()
    {
        OpenEditSelectedCell();
    }

    [RelayCommand]
    public void DeleteSelectedRow()
    {
        var selectedRows = GetSelectedRowsCallback?.Invoke();
        if (selectedRows != null && selectedRows.Count > 1)
        {
            DeleteRows(selectedRows);
            return;
        }

        DeleteRow(selectedRows?.FirstOrDefault() ?? SelectedRow ?? Rows.FirstOrDefault());
    }

    [RelayCommand]
    public void DeleteSelectedColumn()
    {
        var selectedCols = GetSelectedColumnsCallback?.Invoke();
        if (selectedCols != null && selectedCols.Count > 0)
        {
            DeleteColumns(selectedCols);
        }
    }

    [RelayCommand]
    public void GenerateDeleteQuery()
    {
        var selectedRows = GetSelectedRowsCallback?.Invoke();
        if (selectedRows != null && selectedRows.Count > 1)
        {
            string batchQuery = BuildBatchDeleteQuery(selectedRows);
            InsertQueryToEditorCallback?.Invoke(batchQuery);
            LastQueryMessage = $"Generated DELETE query for {selectedRows.Count} rows in SQL editor";
            HasLastQueryMessage = true;
            return;
        }

        var targetRow = selectedRows?.FirstOrDefault() ?? SelectedRow ?? Rows.FirstOrDefault();
        if (targetRow == null) return;

        string query = BuildDeleteQuery(targetRow);
        InsertQueryToEditorCallback?.Invoke(query);
        LastQueryMessage = "Generated DELETE query in SQL editor";
        HasLastQueryMessage = true;
    }

    public void DeleteRows(IReadOnlyList<QueryResultRow> rows)
    {
        if (rows == null || rows.Count == 0) return;

        if (rows.Count == 1)
        {
            DeleteRow(rows[0]);
            return;
        }

        string query = BuildBatchDeleteQuery(rows);

        if (RequestConfirmation != null)
        {
            RequestConfirmation(
                "Delete Rows Confirmation",
                $"Are you sure you want to permanently delete {rows.Count} rows from table '{CurrentTableName}'? This will execute a DELETE statement against the database.",
                query,
                () => _ = ExecuteBatchDeleteAsync(rows, query)
            );
        }
        else
        {
            _ = ExecuteBatchDeleteAsync(rows, query);
        }
    }

    public async Task<bool> ExecuteBatchDeleteAsync(IReadOnlyList<QueryResultRow> rows, string query)
    {
        bool hasIdentity = false;
        if (HasLiveConnection && CheckIdentityColumnCallback != null && !string.IsNullOrWhiteSpace(CurrentTableName) && PrimaryKeyColumns.Count > 0)
        {
            hasIdentity = await CheckIdentityColumnCallback.Invoke(CurrentTableName, PrimaryKeyColumns.ToList());
        }

        string inverseSql = InverseSqlGenerator.BuildInverseForDelete(
            CurrentTableName,
            rows,
            _lastColumns,
            CurrentDatabaseType,
            hasIdentity);

        bool success = true;
        if (ExecuteQueryCallback != null)
        {
            success = await ExecuteQueryCallback(query);
        }

        if (success)
        {
            var deletedWithIdx = rows
                .Select(r => (Row: r, OriginalIndex: Rows.IndexOf(r)))
                .OrderBy(x => x.OriginalIndex)
                .ToList();

            var rowSet = new HashSet<QueryResultRow>(rows);
            _allRows.RemoveAll(r => rowSet.Contains(r));
            Rows.RemoveRange(rows);
            if (SelectedRow != null && rowSet.Contains(SelectedRow))
            {
                SelectedRow = null;
            }

            for (int i = 0; i < Rows.Count; i++)
            {
                Rows[i].RowIndex = i + 1;
            }
            TotalRows = _allRows.Count;
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(ShowNoFilterMatchesState));
            OnPropertyChanged(nameof(PaginationStatusText));
            InsertQueryToEditorCallback?.Invoke(query);

            if (HasLiveConnection && RecordGridMutationCallback != null && !string.IsNullOrWhiteSpace(inverseSql))
            {
                await RecordGridMutationCallback.Invoke(
                    GridMutationType.BatchDelete,
                    CurrentTableName,
                    CurrentDatabaseType,
                    query,
                    inverseSql,
                    rows.Count,
                    $"Delete {rows.Count} rows from {CurrentTableName}");
                await RefreshUndoStateAsync();
            }
            else if (!HasLiveConnection)
            {
                _demoUndoStack.Push(new DemoUndoEntry(
                    $"Delete {rows.Count} rows from {CurrentTableName}",
                    GridMutationType.BatchDelete,
                    DeletedRows: deletedWithIdx));
                await RefreshUndoStateAsync();
            }

            LastQueryMessage = $"Deleted {rows.Count} rows: {query}";
            HasLastQueryMessage = true;
            return true;
        }
        else
        {
            LastQueryMessage = "Failed to execute DELETE query against database.";
            HasLastQueryMessage = true;
            return false;
        }
    }

    public string BuildBatchDeleteQuery(IReadOnlyList<QueryResultRow> rows)
    {
        if (rows == null || rows.Count == 0) return string.Empty;

        string escapedTable = FormatIdentifier(CurrentTableName, CurrentDatabaseType);

        if (PrimaryKeyColumns.Count <= 1)
        {
            string pkCol = PrimaryKeyColumns.FirstOrDefault() ?? FindIdColumn(rows[0]);
            if (!string.IsNullOrEmpty(pkCol) &&
                rows.All(r =>
                {
                    string v = r[pkCol];
                    return !string.IsNullOrEmpty(v) && !string.Equals(v, "NULL", StringComparison.OrdinalIgnoreCase);
                }))
            {
                string escapedPk = FormatIdentifier(pkCol, CurrentDatabaseType);
                var idList = rows.Select(r => FormatLiteralOrNumber(r[pkCol], CurrentDatabaseType));
                return $"DELETE FROM {escapedTable} WHERE {escapedPk} IN ({string.Join(", ", idList)});";
            }
        }

        var whereClauses = rows.Select(r => $"({BuildWhereClause(r, CurrentDatabaseType)})");
        return $"DELETE FROM {escapedTable} WHERE {string.Join(" OR ", whereClauses)};";
    }

    private static bool IsSqlSafeNumericLiteral(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return false;
        string s = val.Trim();
        if (s != val) return false;

        // Preserve leading-zero codes / phone numbers (e.g. "00701", "09939269677") as strings,
        // while still allowing "0", "-0", "0.5", "-0.5".
        int signOffset = (s[0] == '-' || s[0] == '+') ? 1 : 0;
        if (s.Length - signOffset > 1 && s[signOffset] == '0' && s[signOffset + 1] != '.')
        {
            return false;
        }

        if (long.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            return true;
        }

        return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d)
               && double.IsFinite(d);
    }

    private static string FormatLiteralOrNumber(string val, DatabaseType dbType)
    {
        if (IsSqlSafeNumericLiteral(val))
        {
            return val;
        }
        return EditCellModalViewModel.FormatLiteral(val, dbType);
    }

    public void DeleteColumns(IReadOnlyList<string> columns)
    {
        if (columns == null || columns.Count == 0) return;

        string query = BuildDropColumnsQuery(columns);

        if (RequestConfirmation != null)
        {
            RequestConfirmation(
                "Delete Columns Confirmation",
                $"Are you sure you want to permanently drop {columns.Count} column(s) ({string.Join(", ", columns)}) from table '{CurrentTableName}'? This will execute an ALTER TABLE statement against the database.",
                query,
                () => _ = ExecuteDropColumnsAsync(columns, query)
            );
        }
        else
        {
            _ = ExecuteDropColumnsAsync(columns, query);
        }
    }

    public async Task<bool> ExecuteDropColumnsAsync(IReadOnlyList<string> columns, string query)
    {
        bool success = true;
        if (ExecuteQueryCallback != null)
        {
            success = await ExecuteQueryCallback(query);
        }

        if (success)
        {
            var colSet = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);
            var remaining = (_lastColumns ?? Rows.FirstOrDefault()?.Values.Keys.ToList() ?? new List<string>())
                .Where(c => !colSet.Contains(c))
                .ToList();

            foreach (var col in columns)
            {
                PrimaryKeyColumns.Remove(col);
                ForeignKeyRelations.Remove(col);
                ColumnMetadataMap.Remove(col);
            }

            foreach (var r in Rows)
            {
                foreach (var col in columns)
                {
                    r.Values.Remove(col);
                    r.OriginalValues.Remove(col);
                }
            }

            foreach (var r in _allRows)
            {
                foreach (var col in columns)
                {
                    r.Values.Remove(col);
                    r.OriginalValues.Remove(col);
                }
            }

            var backingRows = _allRows.Count > 0 ? _allRows.ToList() : Rows.ToList();
            SetResults(remaining, backingRows, ExecutionTime);
            InsertQueryToEditorCallback?.Invoke(query);
            LastQueryMessage = $"Dropped {columns.Count} column(s): {string.Join(", ", columns)}";
            HasLastQueryMessage = true;
            return true;
        }
        else
        {
            LastQueryMessage = "Failed to drop column(s) from database.";
            HasLastQueryMessage = true;
            return false;
        }
    }

    public string BuildDropColumnsQuery(IReadOnlyList<string> columns)
    {
        string escapedTable = FormatIdentifier(CurrentTableName, CurrentDatabaseType);
        var escapedCols = columns.Select(c => FormatIdentifier(c, CurrentDatabaseType)).ToList();

        return CurrentDatabaseType switch
        {
            DatabaseType.MSSQL => $"ALTER TABLE {escapedTable} DROP COLUMN {string.Join(", ", escapedCols)};",
            DatabaseType.PostgreSQL or DatabaseType.MySQL => $"ALTER TABLE {escapedTable} {string.Join(", ", escapedCols.Select(c => $"DROP COLUMN {c}"))};",
            DatabaseType.SQLite => string.Join("\n", escapedCols.Select(c => $"ALTER TABLE {escapedTable} DROP COLUMN {c};")),
            _ => $"ALTER TABLE {escapedTable} DROP COLUMN {string.Join(", ", escapedCols)};"
        };
    }

    public void DeleteRow(QueryResultRow? row)
    {
        var targetRow = row ?? SelectedRow ?? Rows.FirstOrDefault();
        if (targetRow == null) return;

        string query = BuildDeleteQuery(targetRow);

        if (RequestConfirmation != null)
        {
            RequestConfirmation(
                "Delete Row Confirmation",
                $"Are you sure you want to permanently delete this row from table '{CurrentTableName}'? This will execute a DELETE statement against the database.",
                query,
                () => _ = ExecuteDeleteAsync(targetRow, query)
            );
        }
        else
        {
            _ = ExecuteDeleteAsync(targetRow, query);
        }
    }

    public async Task<bool> ExecuteDeleteAsync(QueryResultRow row, string query)
    {
        bool hasIdentity = false;
        if (HasLiveConnection && CheckIdentityColumnCallback != null && !string.IsNullOrWhiteSpace(CurrentTableName) && PrimaryKeyColumns.Count > 0)
        {
            hasIdentity = await CheckIdentityColumnCallback.Invoke(CurrentTableName, PrimaryKeyColumns.ToList());
        }

        string inverseSql = InverseSqlGenerator.BuildInverseForDelete(
            CurrentTableName,
            new[] { row },
            _lastColumns,
            CurrentDatabaseType,
            hasIdentity);

        bool success = true;
        if (ExecuteQueryCallback != null)
        {
            success = await ExecuteQueryCallback(query);
        }

        if (success)
        {
            int oldIdx = Rows.IndexOf(row);
            _allRows.Remove(row);
            Rows.Remove(row);
            if (ReferenceEquals(SelectedRow, row))
            {
                SelectedRow = null;
            }
            for (int i = 0; i < Rows.Count; i++)
            {
                Rows[i].RowIndex = i + 1;
            }
            TotalRows = _allRows.Count;
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(ShowNoFilterMatchesState));
            OnPropertyChanged(nameof(PaginationStatusText));
            InsertQueryToEditorCallback?.Invoke(query);

            if (HasLiveConnection && RecordGridMutationCallback != null && !string.IsNullOrWhiteSpace(inverseSql))
            {
                await RecordGridMutationCallback.Invoke(
                    GridMutationType.Delete,
                    CurrentTableName,
                    CurrentDatabaseType,
                    query,
                    inverseSql,
                    1,
                    $"Delete 1 row from {CurrentTableName}");
                await RefreshUndoStateAsync();
            }
            else if (!HasLiveConnection)
            {
                _demoUndoStack.Push(new DemoUndoEntry(
                    $"Delete 1 row from {CurrentTableName}",
                    GridMutationType.Delete,
                    DeletedRows: new List<(QueryResultRow, int)> { (row, oldIdx) }));
                await RefreshUndoStateAsync();
            }

            LastQueryMessage = $"Row deleted: {query}";
            HasLastQueryMessage = true;
            return true;
        }
        else
        {
            LastQueryMessage = "Failed to execute DELETE query against database.";
            HasLastQueryMessage = true;
            return false;
        }
    }

    public string BuildDeleteQuery(QueryResultRow row)
    {
        string escapedTable = FormatIdentifier(CurrentTableName, CurrentDatabaseType);
        string whereClause = BuildWhereClause(row, CurrentDatabaseType);
        return $"DELETE FROM {escapedTable} WHERE {whereClause};";
    }

    public string BuildWhereClause(QueryResultRow row, DatabaseType dbType)
    {
        if (PrimaryKeyColumns.Count > 0)
        {
            var pkConditions = new List<string>();
            foreach (var pk in PrimaryKeyColumns)
            {
                string val = row[pk];
                if (!string.IsNullOrEmpty(val))
                {
                    pkConditions.Add(FormatCondition(pk, val, dbType));
                }
            }
            if (pkConditions.Count > 0)
            {
                return string.Join(" AND ", pkConditions);
            }
        }

        string idCol = FindIdColumn(row);
        if (!string.IsNullOrEmpty(idCol) && !string.IsNullOrEmpty(row[idCol]))
        {
            return FormatCondition(idCol, row[idCol], dbType);
        }

        if (row.Id > 0)
        {
            return $"{FormatIdentifier("Id", dbType)} = {row.Id}";
        }

        var conditions = new List<string>();
        foreach (var kvp in row.Values)
        {
            if (string.Equals(kvp.Key, "Row #", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(kvp.Key, "RowIndex", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrEmpty(kvp.Value)) continue;

            conditions.Add(FormatCondition(kvp.Key, kvp.Value, dbType));
            if (conditions.Count >= 4) break;
        }

        if (conditions.Count > 0)
        {
            return string.Join(" AND ", conditions);
        }

        // Match explicit empty-string columns if present, otherwise emit safe false guard (never 1 = 1)
        foreach (var kvp in row.Values)
        {
            if (string.Equals(kvp.Key, "Row #", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(kvp.Key, "RowIndex", StringComparison.OrdinalIgnoreCase)) continue;
            conditions.Add($"{FormatIdentifier(kvp.Key, dbType)} = ''");
            if (conditions.Count >= 4) break;
        }

        return conditions.Count > 0 ? string.Join(" AND ", conditions) : "1 = 0";
    }

    private static string FormatCondition(string col, string val, DatabaseType dbType)
    {
        string escapedCol = FormatIdentifier(col, dbType);
        if (string.Equals(val, "NULL", StringComparison.OrdinalIgnoreCase))
        {
            return $"{escapedCol} IS NULL";
        }
        if (IsSqlSafeNumericLiteral(val))
        {
            return $"{escapedCol} = {val}";
        }
        return $"{escapedCol} = {EditCellModalViewModel.FormatLiteral(val, dbType)}";
    }

    public static string FindIdColumn(QueryResultRow row)
    {
        foreach (var key in row.Values.Keys)
        {
            if (string.Equals(key, "id", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "guid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "uuid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "pk", StringComparison.OrdinalIgnoreCase) ||
                key.EndsWith("_id", StringComparison.OrdinalIgnoreCase) ||
                key.EndsWith("_pk", StringComparison.OrdinalIgnoreCase) ||
                (key.Length > 2 && (key.EndsWith("Id", StringComparison.Ordinal) || key.EndsWith("ID", StringComparison.Ordinal))))
            {
                return key;
            }
        }
        return row.Id > 0 ? "Id" : string.Empty;
    }

    public static string FormatIdentifier(string identifier, DatabaseType dbType)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return identifier;

        string trimmed = identifier.Trim();
        bool hasMatchingOuterQuotes = trimmed.Length >= 2 &&
            ((trimmed[0] == '[' && trimmed[^1] == ']' && !trimmed[1..^1].Contains(']')) ||
             (trimmed[0] == '"' && trimmed[^1] == '"' && !trimmed[1..^1].Contains('"')) ||
             (trimmed[0] == '`' && trimmed[^1] == '`' && !trimmed[1..^1].Contains('`')));

        if (!hasMatchingOuterQuotes && trimmed.Contains('.'))
        {
            var parts = trimmed.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = FormatIdentifier(parts[i], dbType);
            }
            return string.Join(".", parts);
        }

        string clean = hasMatchingOuterQuotes ? trimmed[1..^1] : trimmed;

        return dbType switch
        {
            DatabaseType.MSSQL => $"[{clean.Replace("]", "]]")}]",
            DatabaseType.MySQL => $"`{clean.Replace("`", "``")}`",
            DatabaseType.PostgreSQL or DatabaseType.SQLite => $"\"{clean.Replace("\"", "\"\"")}\"",
            _ => clean
        };
    }

    [RelayCommand]
    public void DismissMessage()
    {
        HasLastQueryMessage = false;
        LastQueryMessage = string.Empty;
    }

    [RelayCommand]
    public async Task Refresh()
    {
        IsRefreshing = true;
        IsLoading = true;
        LoadingMessage = "Refreshing table data...";
        try
        {
            if (RefreshCallback != null)
            {
                await RefreshCallback();
            }
            else if (!HasLiveConnection)
            {
                ResetToSampleData();
            }
            else
            {
                LastQueryMessage = "No active refresh query configured.";
                HasLastQueryMessage = true;
            }
        }
        catch (Exception ex)
        {
            LastQueryMessage = $"Refresh failed: {ex.Message}";
            HasLastQueryMessage = true;
        }
        finally
        {
            IsRefreshing = false;
            IsLoading = false;
        }
    }

    public void LoadSampleReferencedTable(string tableName, string? filterColumn = null, string? filterValue = null)
    {
        if (HasLiveConnection) return;
        IsLoading = false;

        var (dataset, matchedRow) = DemoDataProvider.GetSampleTable(tableName, filterColumn, filterValue);
        CurrentTableName = dataset.TableName;
        ClearMetadata();
        PrepareTableMetadata(dataset.PrimaryKeys, dataset.ForeignKeys);
        SetResults(dataset.Columns, dataset.Rows, "9 ms");

        if (matchedRow != null)
        {
            SelectedRow = matchedRow;
        }
    }

    public void ResetToSampleData()
    {
        if (HasLiveConnection) return;
        IsLoading = false;

        var dataset = DemoDataProvider.GetDefaultUsersDataset();
        CurrentTableName = dataset.TableName;
        ClearMetadata();
        PrepareTableMetadata(dataset.PrimaryKeys, dataset.ForeignKeys);
        SetResults(dataset.Columns, dataset.Rows, "0 ms");
        LastQueryMessage = $"Table refreshed ({TotalRows} rows)";
        HasLastQueryMessage = true;
    }

    [RelayCommand]
    private Task CopyCell() => WriteClipboardAsync(CopySelection?.Invoke());

    [RelayCommand]
    private Task CopyRow() => WriteClipboardAsync(CopyFocusedRow?.Invoke());

    [RelayCommand]
    private async Task PasteCell()
    {
        if (!HasRows)
        {
            return;
        }

        string? clipboardText = GetClipboardTextCallback != null
            ? await GetClipboardTextCallback.Invoke()
            : await ClipboardService.GetTextAsync();

        if (string.IsNullOrEmpty(clipboardText))
        {
            LastQueryMessage = "Clipboard is empty or contains no text.";
            HasLastQueryMessage = true;
            return;
        }

        var matrix = ParseClipboardTsv(clipboardText);
        if (matrix.Count == 0 || matrix[0].Count == 0)
        {
            LastQueryMessage = "Clipboard is empty or contains no text.";
            HasLastQueryMessage = true;
            return;
        }

        int matrixRows = matrix.Count;
        int matrixCols = matrix.Max(r => r.Count);
        var slots = ResolvePasteSlots(matrixRows, matrixCols);
        if (slots.Count == 0)
        {
            return;
        }

        var edits = new List<(QueryResultRow Row, string ColumnName, string OldValue, string NewValue)>();
        foreach (var slot in slots)
        {
            if (slot.Row == null || string.IsNullOrWhiteSpace(slot.ColumnName) || slot.ColumnName == "ROW #")
            {
                continue;
            }

            if (slot.MatrixRow < 0 || slot.MatrixRow >= matrix.Count)
            {
                continue;
            }

            var rowValues = matrix[slot.MatrixRow];
            if (slot.MatrixCol < 0 || slot.MatrixCol >= rowValues.Count)
            {
                continue;
            }

            string normalizedValue = NormalizePastedValue(rowValues[slot.MatrixCol]);
            edits.Add((slot.Row, slot.ColumnName, slot.Row[slot.ColumnName], normalizedValue));
        }

        if (edits.Count == 0)
        {
            return;
        }

        if (!HasLiveConnection)
        {
            foreach (var edit in edits)
            {
                edit.Row[edit.ColumnName] = edit.NewValue;
                edit.Row.OriginalValues[edit.ColumnName] = edit.NewValue;
            }

            _demoUndoStack.Push(new DemoUndoEntry(
                edits.Count == 1 ? $"Paste {CurrentTableName}.{edits[0].ColumnName}" : $"Paste {edits.Count} cells in {CurrentTableName}",
                edits.Count == 1 ? GridMutationType.Update : GridMutationType.BatchUpdate,
                CellEdits: edits.Select(e => (e.Row, e.ColumnName, e.OldValue)).ToList()));
            await RefreshUndoStateAsync();

            LastQueryMessage = edits.Count == 1
                ? $"Pasted value into {edits[0].ColumnName} (offline mode)"
                : $"Pasted {edits.Count} cells locally (offline mode)";
            HasLastQueryMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(CurrentTableName))
        {
            LastQueryMessage = "Cannot paste to database: query result has no single target table.";
            HasLastQueryMessage = true;
            return;
        }

        // Build SQL UPDATE per row using pre-paste row state BEFORE mutating any cell values.
        var rowGroups = new List<(QueryResultRow Row, List<(string ColumnName, string OldValue, string NewValue)> Cells, string Sql)>();
        var rowIndexMap = new Dictionary<QueryResultRow, int>(ReferenceEqualityComparer.Instance);

        foreach (var edit in edits)
        {
            if (!rowIndexMap.TryGetValue(edit.Row, out int groupIdx))
            {
                groupIdx = rowGroups.Count;
                rowIndexMap[edit.Row] = groupIdx;
                rowGroups.Add((edit.Row, new List<(string, string, string)>(), string.Empty));
            }
            rowGroups[groupIdx].Cells.Add((edit.ColumnName, edit.OldValue, edit.NewValue));
        }

        string escapedTable = FormatIdentifier(CurrentTableName, CurrentDatabaseType);
        for (int i = 0; i < rowGroups.Count; i++)
        {
            var group = rowGroups[i];
            var setClauses = group.Cells.Select(c =>
                $"{FormatIdentifier(c.ColumnName, CurrentDatabaseType)} = {EditCellModalViewModel.FormatLiteral(c.NewValue, CurrentDatabaseType)}");
            string whereClause = BuildWhereClause(group.Row, CurrentDatabaseType);
            string sql = $"UPDATE {escapedTable}\nSET {string.Join(", ", setClauses)}\nWHERE {whereClause};";
            rowGroups[i] = (group.Row, group.Cells, sql);
        }

        int appliedCells = 0;
        string? errorMsg = null;
        var appliedForwardSqls = new List<string>();
        var appliedInverseSqls = new List<string>();
        var pkList = PrimaryKeyColumns.ToList();

        foreach (var group in rowGroups)
        {
            string rowInverseSql = string.Join("\n", group.Cells.Select(c =>
                InverseSqlGenerator.BuildInverseForSingleUpdate(
                    CurrentTableName,
                    c.ColumnName,
                    c.NewValue,
                    group.Row,
                    CurrentDatabaseType,
                    pkList)));

            bool success = true;
            string? rowError = null;

            if (ExecuteQueryDetailedCallback != null)
            {
                (success, rowError) = await ExecuteQueryDetailedCallback.Invoke(group.Sql);
            }
            else if (ExecuteQueryCallback != null)
            {
                success = await ExecuteQueryCallback.Invoke(group.Sql);
            }

            if (!success)
            {
                errorMsg = rowError ?? "Database rejected UPDATE (check column type, constraints, or connection).";
                break;
            }

            appliedForwardSqls.Add(group.Sql);
            if (!string.IsNullOrWhiteSpace(rowInverseSql))
            {
                appliedInverseSqls.Add(rowInverseSql);
            }

            foreach (var cell in group.Cells)
            {
                group.Row[cell.ColumnName] = cell.NewValue;
                group.Row.OriginalValues[cell.ColumnName] = cell.NewValue;
                appliedCells++;
            }
        }

        if (appliedCells > 0 && RecordGridMutationCallback != null && appliedInverseSqls.Count > 0)
        {
            await RecordGridMutationCallback.Invoke(
                appliedCells == 1 ? GridMutationType.Update : GridMutationType.BatchUpdate,
                CurrentTableName,
                CurrentDatabaseType,
                string.Join("\n", appliedForwardSqls),
                string.Join("\n", appliedInverseSqls),
                rowGroups.Count,
                $"Paste {appliedCells} cell(s) in {CurrentTableName}");
            await RefreshUndoStateAsync();
        }

        if (!string.IsNullOrEmpty(errorMsg))
        {
            LastQueryMessage = appliedCells > 0
                ? $"Paste partially failed after {appliedCells} cell(s) (reverted failed row): {errorMsg}"
                : $"Paste failed (reverted): {errorMsg}";
            HasLastQueryMessage = true;
            return;
        }

        LastQueryMessage = appliedCells == 1
            ? $"Pasted & saved 1 cell in {CurrentTableName}.{edits[0].ColumnName}"
            : $"Pasted & saved {appliedCells} cells in {CurrentTableName}";
        HasLastQueryMessage = true;
    }

    private IReadOnlyList<PasteCellSlot> ResolvePasteSlots(int matrixRows, int matrixCols)
    {
        if (ResolvePasteTargetsCallback != null)
        {
            return ResolvePasteTargetsCallback.Invoke(matrixRows, matrixCols);
        }

        var selectedRows = GetSelectedRowsCallback?.Invoke();
        var selectedCols = GetSelectedColumnsCallback?.Invoke();
        var cleanSelectedCols = selectedCols?
            .Where(c => !string.IsNullOrWhiteSpace(c) && c != "ROW #")
            .ToList() ?? new List<string>();

        if (matrixRows == 1 && matrixCols == 1)
        {
            var rows = selectedRows != null && selectedRows.Count > 0
                ? selectedRows
                : (SelectedRow != null ? new[] { SelectedRow } : Array.Empty<QueryResultRow>());
            if (rows.Count == 0 || cleanSelectedCols.Count == 0)
            {
                return Array.Empty<PasteCellSlot>();
            }

            var singleValueSlots = new List<PasteCellSlot>(rows.Count * cleanSelectedCols.Count);
            foreach (var row in rows)
            {
                foreach (var col in cleanSelectedCols)
                {
                    singleValueSlots.Add(new PasteCellSlot(row, col, 0, 0));
                }
            }
            return singleValueSlots;
        }

        var allDataCols = (_lastColumns ?? Rows.FirstOrDefault()?.Values.Keys.ToList() ?? new List<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c) && !string.Equals(c, "ROW #", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var startRow = selectedRows?.FirstOrDefault() ?? SelectedRow ?? Rows.FirstOrDefault();
        int startRowIdx = startRow != null ? Rows.IndexOf(startRow) : -1;
        string? startCol = cleanSelectedCols.FirstOrDefault() ?? allDataCols.FirstOrDefault();
        int startColIdx = !string.IsNullOrEmpty(startCol)
            ? allDataCols.FindIndex(c => string.Equals(c, startCol, StringComparison.OrdinalIgnoreCase))
            : -1;

        if (startRowIdx < 0 || startColIdx < 0)
        {
            return Array.Empty<PasteCellSlot>();
        }

        var matrixSlots = new List<PasteCellSlot>();
        for (int r = 0; r < matrixRows && startRowIdx + r < Rows.Count; r++)
        {
            var row = Rows[startRowIdx + r];
            for (int c = 0; c < matrixCols && startColIdx + c < allDataCols.Count; c++)
            {
                matrixSlots.Add(new PasteCellSlot(row, allDataCols[startColIdx + c], r, c));
            }
        }
        return matrixSlots;
    }

    public static string NormalizePastedValue(string value)
    {
        return string.Equals(value, "NULL", StringComparison.OrdinalIgnoreCase)
            ? "NULL"
            : value;
    }

    public static List<List<string>> ParseClipboardTsv(string text)
    {
        var rows = new List<List<string>>();
        if (text == null) return rows;
        var currentRow = new List<string>();
        var cell = new StringBuilder();
        bool inQuotes = false;
        bool atCellStart = true;

        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    cell.Append(ch);
                }
                continue;
            }

            if (atCellStart && ch == '"')
            {
                inQuotes = true;
                atCellStart = false;
                continue;
            }

            if (ch == '\t')
            {
                currentRow.Add(cell.ToString());
                cell.Clear();
                atCellStart = true;
                continue;
            }

            if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                currentRow.Add(cell.ToString());
                rows.Add(currentRow);
                currentRow = new List<string>();
                cell.Clear();
                atCellStart = true;
                continue;
            }

            cell.Append(ch);
            atCellStart = false;
        }

        // Ignore a single trailing phantom row created by a final unquoted newline (e.g. Excel copy).
        bool endedWithUnquotedNewline = !inQuotes && atCellStart && currentRow.Count == 0 && cell.Length == 0 && rows.Count > 0;
        if (!endedWithUnquotedNewline)
        {
            currentRow.Add(cell.ToString());
            rows.Add(currentRow);
        }

        return rows;
    }

    private static async Task WriteClipboardAsync(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        await ClipboardService.CopyTextAsync(text);
    }

    public async Task RefreshUndoStateAsync()
    {
        void SetUndoProps(bool canUndo, string description)
        {
            void Apply()
            {
                CanUndoLastDbEdit = canUndo;
                LastUndoDescription = description;
            }

            try
            {
                Apply();
            }
            catch
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
            }
        }

        if (!HasLiveConnection)
        {
            if (_demoUndoStack.Count > 0)
            {
                var top = _demoUndoStack.Peek();
                SetUndoProps(true, $"{top.SummaryText} (Demo Mode)");
            }
            else
            {
                SetUndoProps(false, string.Empty);
            }
            return;
        }

        if (GetLatestUndoMutationCallback == null)
        {
            SetUndoProps(false, string.Empty);
            return;
        }

        try
        {
            var latest = await GetLatestUndoMutationCallback.Invoke();
            SetUndoProps(latest != null, latest != null ? $"{latest.SummaryText} ({latest.ExecutedAt})" : string.Empty);
        }
        catch
        {
            SetUndoProps(false, string.Empty);
        }
    }

    [RelayCommand]
    public async Task UndoLastDbEditAsync()
    {
        if (IsUndoingDbEdit)
            return;

        if (!HasLiveConnection)
        {
            if (_demoUndoStack.Count == 0)
            {
                CanUndoLastDbEdit = false;
                LastUndoDescription = string.Empty;
                LastQueryMessage = "No demo grid edit or delete left to undo.";
                HasLastQueryMessage = true;
                return;
            }

            var entry = _demoUndoStack.Pop();
            if (entry.OperationType.IsDelete() && entry.DeletedRows != null)
            {
                foreach (var (row, origIdx) in entry.DeletedRows)
                {
                    int insertIdx = origIdx >= 0 && origIdx <= Rows.Count ? origIdx : Rows.Count;
                    Rows.Insert(insertIdx, row);
                    if (!_allRows.Contains(row))
                    {
                        _allRows.Insert(Math.Min(insertIdx, _allRows.Count), row);
                    }
                }
                for (int i = 0; i < Rows.Count; i++)
                {
                    Rows[i].RowIndex = i + 1;
                }
                TotalRows = Rows.Count;
            }
            else if (entry.CellEdits != null)
            {
                foreach (var (row, colName, oldVal) in entry.CellEdits)
                {
                    row[colName] = oldVal;
                    row.OriginalValues[colName] = oldVal;
                }
            }

            LastQueryMessage = $"Undone: {entry.SummaryText}";
            HasLastQueryMessage = true;
            await RefreshUndoStateAsync();
            return;
        }

        if (GetLatestUndoMutationCallback == null || ExecuteUndoMutationCallback == null)
            return;

        IsUndoingDbEdit = true;
        try
        {
            var latest = await GetLatestUndoMutationCallback.Invoke();
            if (latest == null)
            {
                CanUndoLastDbEdit = false;
                LastUndoDescription = string.Empty;
                LastQueryMessage = "No committed grid edit or delete left to undo.";
                HasLastQueryMessage = true;
                return;
            }

            var (success, message) = await ExecuteUndoMutationCallback.Invoke(latest);
            if (success)
            {
                LastQueryMessage = $"Undone: {latest.SummaryText}";
                HasLastQueryMessage = true;
                await RefreshUndoStateAsync();
                if (RefreshCallback != null)
                {
                    await RefreshCallback.Invoke();
                }
            }
            else
            {
                LastQueryMessage = $"Undo failed: {message}";
                HasLastQueryMessage = true;
            }
        }
        finally
        {
            IsUndoingDbEdit = false;
        }
    }
}
