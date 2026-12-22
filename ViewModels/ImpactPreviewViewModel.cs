using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Quell.Services.DryRun;

namespace Quell.ViewModels;

public partial class ImpactTableChipViewModel : ObservableObject
{
    public TableImpactSummary Summary { get; init; } = null!;
    public string TableName => Summary.TableName;
    public int AffectedRowCount => Summary.AffectedRowCount;
    public BlastRadiusImpactRole ImpactRole => Summary.ImpactRole;
    public string ImpactRoleLabel => Summary.ImpactRole.ToDisplayLabel();
    public bool IsPrimaryTarget => Summary.IsPrimaryTarget;
    public bool IsBlocked => ImpactRole == BlastRadiusImpactRole.Blocked;
    public bool IsCascade => ImpactRole == BlastRadiusImpactRole.Cascade;

    public string ChipLabel => IsPrimaryTarget
        ? $"{TableName}: {AffectedRowCount} ({Summary.OperationKind.ToString().ToUpperInvariant()})"
        : $"{TableName}: {AffectedRowCount} ({ImpactRoleLabel})";

    [ObservableProperty]
    private bool _isSelected;
}

public sealed class ImpactDiffDisplayRow
{
    public int RowIndex { get; init; }
    public DryRunRowDiffKind DiffKind { get; init; }
    public string DiffKindLabel { get; init; } = string.Empty;
    public string PrimaryKeyDisplay { get; init; } = string.Empty;
    public Dictionary<string, DryRunDiffCell> Cells { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsDeleted => DiffKind == DryRunRowDiffKind.Deleted;
    public bool IsAdded => DiffKind == DryRunRowDiffKind.Added;
    public bool IsModified => DiffKind == DryRunRowDiffKind.Modified;

    public string this[string columnName]
    {
        get
        {
            if (!Cells.TryGetValue(columnName, out var cell)) return string.Empty;
            if (cell.IsChanged && DiffKind is DryRunRowDiffKind.Modified or DryRunRowDiffKind.CascadeImpacted)
            {
                return $"{cell.BeforeValue}  ->  {cell.AfterValue}";
            }
            if (DiffKind == DryRunRowDiffKind.Added)
            {
                return cell.AfterValue;
            }
            return cell.BeforeValue;
        }
    }

    public bool IsColumnChanged(string columnName) =>
        Cells.TryGetValue(columnName, out var cell) && cell.IsChanged;
}

public partial class ImpactPreviewViewModel : ViewModelBase
{
    private BlastRadiusReport? _report;
    public BlastRadiusReport? Report => _report;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(CanCommit))]
    [NotifyPropertyChangedFor(nameof(CanRollback))]
    private bool _hasReport;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private bool _isLoading;

    [ObservableProperty]
    private string _loadingMessage = "Analyzing blast radius inside transaction...";

    [ObservableProperty]
    private string _headline = "Run a Dry Run (Shift+F5) on an UPDATE, DELETE, or INSERT query to preview its Before -> After diff and cascading impacts.";

    [ObservableProperty]
    private string _detailsMessage = string.Empty;

    [ObservableProperty]
    private string _executionTime = "0 ms";

    [ObservableProperty]
    private string _targetDatabaseName = "(No Connection)";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit))]
    [NotifyPropertyChangedFor(nameof(CanRollback))]
    [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
    [NotifyPropertyChangedFor(nameof(RollbackButtonText))]
    private bool _isPendingTransaction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit))]
    [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
    [NotifyPropertyChangedFor(nameof(CommitButtonText))]
    private bool _isNoLockEstimate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit))]
    [NotifyPropertyChangedFor(nameof(CanRollback))]
    [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
    private bool _isCommitted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit))]
    [NotifyPropertyChangedFor(nameof(CanRollback))]
    [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
    private bool _isRolledBack;

    [ObservableProperty]
    private bool _isBlockedOrError;

    [ObservableProperty]
    private bool _isCommittingOrRollingBack;

    [ObservableProperty]
    private bool _showChangedColumnsOnly;

    public bool ShowEmptyState => !HasReport && !IsLoading;

    public bool CanCommit => HasReport && !IsBlockedOrError && !IsCommitted && !IsRolledBack && !IsCommittingOrRollingBack &&
                             (IsPendingTransaction || (IsNoLockEstimate && _report?.Success == true));

    public bool CanRollback => HasReport && !IsCommitted && !IsRolledBack && !IsCommittingOrRollingBack;

    public string CommitButtonText => IsNoLockEstimate ? "Execute Mutation" : "Commit Changes";
    public string RollbackButtonText => IsPendingTransaction ? "Rollback" : "Dismiss";

    public string StatusBadgeText
    {
        get
        {
            if (IsCommitted) return "COMMITTED";
            if (IsRolledBack) return "ROLLED BACK";
            if (IsBlockedOrError) return "BLOCKED / ERROR";
            if (IsNoLockEstimate) return "NO-LOCK ESTIMATE";
            if (IsPendingTransaction) return "UNCOMMITTED TX";
            return "READY";
        }
    }

    public ObservableCollection<string> Warnings { get; } = new();
    public bool HasWarnings => Warnings.Count > 0;

    public ObservableCollection<ImpactTableChipViewModel> ImpactedTables { get; } = new();
    public BulkObservableCollection<ImpactDiffDisplayRow> DiffRows { get; } = new();

    private TableImpactSummary? _selectedSummary;
    private IReadOnlyList<string> _activeColumns = Array.Empty<string>();
    public IReadOnlyList<string> ActiveColumns => _activeColumns;

    public event Action<IReadOnlyList<string>>? ColumnsChanged;

    public Func<BlastRadiusReport, Task>? CommitCallback { get; set; }
    public Func<BlastRadiusReport?, Task>? RollbackCallback { get; set; }

    partial void OnShowChangedColumnsOnlyChanged(bool value)
    {
        if (_selectedSummary != null)
        {
            RebuildGridForSummary(_selectedSummary);
        }
    }

    public void LoadReport(BlastRadiusReport report)
    {
        void Apply()
        {
            _report = report;
            HasReport = true;
            Headline = report.Headline;
            DetailsMessage = !string.IsNullOrWhiteSpace(report.ErrorMessage) ? report.ErrorMessage : report.DetailsMessage;
            ExecutionTime = report.ExecutionTime;
            TargetDatabaseName = string.IsNullOrWhiteSpace(report.DatabaseName) ? "(No Connection)" : report.DatabaseName;
            IsPendingTransaction = report.IsPendingTransaction;
            IsNoLockEstimate = report.IsNoLockEstimate;
            IsCommitted = report.IsCommitted;
            IsRolledBack = report.IsRolledBack;
            IsBlockedOrError = !report.Success || report.Severity == DryRunSeverity.Blocked;

            Warnings.Clear();
            foreach (var w in report.Warnings)
            {
                Warnings.Add(w);
            }
            OnPropertyChanged(nameof(HasWarnings));

            ImpactedTables.Clear();
            foreach (var tbl in report.ImpactedTables)
            {
                ImpactedTables.Add(new ImpactTableChipViewModel
                {
                    Summary = tbl,
                    IsSelected = false
                });
            }

            if (ImpactedTables.Count > 0)
            {
                SelectTableChip(ImpactedTables[0]);
            }
            else
            {
                _selectedSummary = null;
                _activeColumns = Array.Empty<string>();
                DiffRows.Clear();
                ColumnsChanged?.Invoke(_activeColumns);
            }

            OnPropertyChanged(nameof(CanCommit));
            OnPropertyChanged(nameof(CanRollback));
            OnPropertyChanged(nameof(StatusBadgeText));
            OnPropertyChanged(nameof(CommitButtonText));
            OnPropertyChanged(nameof(RollbackButtonText));
        }

        try
        {
            Apply();
        }
        catch
        {
            Dispatcher.UIThread.Post(Apply);
        }
    }

    public void MarkCommitted(string message)
    {
        if (_report != null)
        {
            _report.IsPendingTransaction = false;
            _report.IsCommitted = true;
        }
        IsPendingTransaction = false;
        IsCommitted = true;
        DetailsMessage = message;
    }

    public void MarkRolledBack(string message)
    {
        if (_report != null)
        {
            _report.IsPendingTransaction = false;
            _report.IsRolledBack = true;
        }
        IsPendingTransaction = false;
        IsRolledBack = true;
        DetailsMessage = message;
    }

    [RelayCommand]
    public void SelectTableChip(ImpactTableChipViewModel? chip)
    {
        if (chip == null) return;
        foreach (var item in ImpactedTables)
        {
            item.IsSelected = ReferenceEquals(item, chip);
        }
        _selectedSummary = chip.Summary;
        RebuildGridForSummary(chip.Summary);
    }

    private void RebuildGridForSummary(TableImpactSummary summary)
    {
        var cols = summary.Columns.ToList();
        if (ShowChangedColumnsOnly && summary.DiffRows.Count > 0)
        {
            var changedCols = cols
                .Where(c => summary.DiffRows.Any(r => r.Cells.TryGetValue(c, out var cell) && cell.IsChanged))
                .ToList();
            if (changedCols.Count > 0)
            {
                cols = changedCols;
            }
        }

        _activeColumns = cols;
        var displayRows = summary.DiffRows.Select(r => new ImpactDiffDisplayRow
        {
            RowIndex = r.RowIndex,
            DiffKind = r.DiffKind,
            DiffKindLabel = r.DiffKindLabel,
            PrimaryKeyDisplay = r.PrimaryKeyDisplay,
            Cells = r.Cells
        }).ToList();

        ColumnsChanged?.Invoke(_activeColumns);
        DiffRows.ReplaceAll(displayRows);
    }

    [RelayCommand]
    private async Task CommitAsync()
    {
        if (_report == null || !CanCommit || CommitCallback == null) return;
        IsCommittingOrRollingBack = true;
        OnPropertyChanged(nameof(CanCommit));
        OnPropertyChanged(nameof(CanRollback));
        try
        {
            await CommitCallback(_report);
        }
        finally
        {
            IsCommittingOrRollingBack = false;
            OnPropertyChanged(nameof(CanCommit));
            OnPropertyChanged(nameof(CanRollback));
        }
    }

    [RelayCommand]
    private async Task RollbackAsync()
    {
        if (!CanRollback || RollbackCallback == null) return;
        IsCommittingOrRollingBack = true;
        OnPropertyChanged(nameof(CanCommit));
        OnPropertyChanged(nameof(CanRollback));
        try
        {
            await RollbackCallback(_report);
        }
        finally
        {
            IsCommittingOrRollingBack = false;
            OnPropertyChanged(nameof(CanCommit));
            OnPropertyChanged(nameof(CanRollback));
        }
    }
}
