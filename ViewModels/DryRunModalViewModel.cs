using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Quell.Services.DatabaseProviders;
using Quell.Services.DryRun;

namespace Quell.ViewModels;

public partial class DryRunModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModalTitle))]
    [NotifyPropertyChangedFor(nameof(ModalSubtitle))]
    [NotifyPropertyChangedFor(nameof(ModeBadgeText))]
    [NotifyPropertyChangedFor(nameof(SafetyExplanationText))]
    [NotifyPropertyChangedFor(nameof(ConfirmButtonText))]
    private bool _isSuggestionMode;

    [ObservableProperty]
    private bool _dontShowAgain;

    [ObservableProperty]
    private string _queryText = string.Empty;

    [ObservableProperty]
    private string _targetDatabaseName = "(No Connection)";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatabaseDialect))]
    private DatabaseType _databaseType = DatabaseType.MSSQL;

    public string DatabaseDialect => DatabaseType.ToDialectString();

    [ObservableProperty]
    private string _operationSummary = "SQL Mutation";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTransactionMode))]
    [NotifyPropertyChangedFor(nameof(ModeBadgeText))]
    [NotifyPropertyChangedFor(nameof(SafetyExplanationText))]
    [NotifyPropertyChangedFor(nameof(ConfirmButtonText))]
    private bool _isNoLockEstimate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnfilteredWarning))]
    private string? _unfilteredWarning;

    public bool IsTransactionMode => !IsNoLockEstimate;
    public bool HasUnfilteredWarning => !string.IsNullOrWhiteSpace(UnfilteredWarning);

    public string ModalTitle => IsSuggestionMode
        ? "Write Query Detected — Preview with Dry Run?"
        : "Safe & Isolated Dry Run";

    public string ModalSubtitle => IsSuggestionMode
        ? "Running this mutation directly will modify your database immediately. Preview safely first or run directly."
        : "Preview Before -> After diff and cascading FK impact before any changes are saved";

    public string ModeBadgeText => IsNoLockEstimate
        ? "NO-LOCK ESTIMATE (READ-ONLY SELECT)"
        : "ISOLATED TRANSACTION (AUTO-ROLLBACK SAFE)";

    public string SafetyExplanationText => IsNoLockEstimate
        ? "Running in No-Lock Estimate mode: your mutation will NOT execute and zero database locks will be acquired. Quell rewrites the statement into read-only pre-flight SELECT queries to estimate affected rows and foreign-key cascades."
        : "Dry Run executes your query inside a safe, isolated database transaction (BEGIN / ROLLBACK). Nothing is persisted until you explicitly click Commit Changes in the Impact tab, and disconnecting or closing Quell automatically rolls back.";

    public string ConfirmButtonText => IsNoLockEstimate
        ? "Run No-Lock Dry Run"
        : "Preview with Dry Run";

    public Func<string, bool, bool, Task>? RunDryRunCallback { get; set; }
    public Func<string, bool, Task>? RunDirectlyCallback { get; set; }

    public void Open(string query, string targetDatabaseName, DatabaseType databaseType, bool defaultNoLock = false)
    {
        OpenInternal(query, targetDatabaseName, databaseType, defaultNoLock, isSuggestionMode: false);
    }

    public void OpenSuggestion(string query, string targetDatabaseName, DatabaseType databaseType, bool defaultNoLock = false)
    {
        OpenInternal(query, targetDatabaseName, databaseType, defaultNoLock, isSuggestionMode: true);
    }

    private void OpenInternal(string query, string targetDatabaseName, DatabaseType databaseType, bool defaultNoLock, bool isSuggestionMode)
    {
        IsSuggestionMode = isSuggestionMode;
        DontShowAgain = false;
        QueryText = query ?? string.Empty;
        TargetDatabaseName = string.IsNullOrWhiteSpace(targetDatabaseName) ? "Sample DB (Demo)" : targetDatabaseName;
        DatabaseType = databaseType;
        IsNoLockEstimate = defaultNoLock;

        var info = SqlDmlAnalyzer.Analyze(QueryText);
        OperationSummary = info.Kind switch
        {
            DmlOperationKind.Delete when !string.IsNullOrWhiteSpace(info.TargetTable) => $"DELETE on {info.TargetTable}",
            DmlOperationKind.Update when !string.IsNullOrWhiteSpace(info.TargetTable) => $"UPDATE on {info.TargetTable}",
            DmlOperationKind.Insert when !string.IsNullOrWhiteSpace(info.TargetTable) => $"INSERT into {info.TargetTable}",
            DmlOperationKind.Select => "SELECT (read-only query)",
            DmlOperationKind.Ddl => $"DDL on {info.TargetTable}",
            _ => "SQL Statement"
        };
        UnfilteredWarning = info.Warning;
        IsOpen = true;
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        string sql = QueryText;
        bool noLock = IsNoLockEstimate;
        bool dontShowAgain = IsSuggestionMode && DontShowAgain;
        IsOpen = false;
        if (RunDryRunCallback != null)
        {
            await RunDryRunCallback.Invoke(sql, noLock, dontShowAgain);
        }
    }

    [RelayCommand]
    private async Task RunDirectlyAsync()
    {
        string sql = QueryText;
        bool dontShowAgain = DontShowAgain;
        IsOpen = false;
        if (RunDirectlyCallback != null)
        {
            await RunDirectlyCallback.Invoke(sql, dontShowAgain);
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        IsOpen = false;
    }
}
