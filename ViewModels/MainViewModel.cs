using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Data;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.Services.DemoData;
using Quell.Services.DryRun;

namespace Quell.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    private NavbarViewModel _navbar;

    [ObservableProperty]
    private SidebarViewModel _sidebar;

    [ObservableProperty]
    private EditorViewModel _editor;

    [ObservableProperty]
    private FooterViewModel _footer;

    [ObservableProperty]
    private TerminalViewModel _terminal;

    [ObservableProperty]
    private ConnectDatabaseModalViewModel _connectModal;

    [ObservableProperty]
    private ConfirmActionModalViewModel _confirmModal;

    [ObservableProperty]
    private ExportDataModalViewModel _exportModal;

    [ObservableProperty]
    private ImportDataModalViewModel _importModal;

    [ObservableProperty]
    private DatabaseDiagramModalViewModel _diagramModal;

    [ObservableProperty]
    private SettingsModalViewModel _settingsModal;

    [ObservableProperty]
    private UpdateModalViewModel _updateModal;

    [ObservableProperty]
    private UserManagementModalViewModel _userManagementModal;

    [ObservableProperty]
    private QueryResultTableViewModel _sampleQueryResult;

    [ObservableProperty]
    private SchemaPropertiesTableViewModel _sampleSchema;

    [ObservableProperty]
    private ImpactPreviewViewModel _impactPreview;

    [ObservableProperty]
    private DryRunModalViewModel _dryRunModal;

    [ObservableProperty]
    private CreateFolderModalViewModel _createFolderModal;

    [ObservableProperty]
    private SaveQueryModalViewModel _saveQueryModal;

    [ObservableProperty]
    private bool _isDryRunNoLock;

    [ObservableProperty]
    private bool _hasPendingDryRun;

    [ObservableProperty]
    private bool _suppressDryRunSuggestion;

    public ObservableCollection<TargetDatabaseItem> AvailableTargetDatabases { get; } = new();
    public ObservableCollection<TargetDatabaseItem> FilteredOtherConnections { get; } = new();
    public ObservableCollection<DatabaseSwitcherDbItem> FilteredServerDatabases { get; } = new();
    private readonly List<string> _activeServerDatabaseNames = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveServerGroupTitle))]
    [NotifyPropertyChangedFor(nameof(HasSelectedTargetDatabase))]
    [NotifyPropertyChangedFor(nameof(ActiveTargetName))]
    [NotifyPropertyChangedFor(nameof(ActiveTargetServerSummary))]
    [NotifyPropertyChangedFor(nameof(ActiveTargetDialect))]
    [NotifyPropertyChangedFor(nameof(ActiveTargetStatusDotColor))]
    private TargetDatabaseItem? _selectedTargetDatabase;

    [ObservableProperty]
    private string _switcherSearchFilter = string.Empty;

    public bool HasSelectedTargetDatabase => SelectedTargetDatabase != null || HasActiveDatabaseConnection();
    public string ActiveTargetName => SelectedTargetDatabase?.FullDisplayName
        ?? (DatabaseSessionService.Instance.IsConnected ? DatabaseSessionService.Instance.ConnectionDisplayText : "Select database…");
    public string ActiveTargetServerSummary => SelectedTargetDatabase?.ServerSummary
        ?? (DatabaseSessionService.Instance.IsConnected ? $"{DatabaseSessionService.Instance.ActiveConfig?.Server}" : "Not connected");
    public string ActiveTargetDialect => SelectedTargetDatabase?.DialectTag
        ?? DatabaseSessionService.Instance.ActiveConfig?.DatabaseType.ToDialectString()
        ?? "";
    public bool HasActiveTargetDialect => !string.IsNullOrEmpty(ActiveTargetDialect);
    public string ActiveTargetStatusDotColor => HasActiveDatabaseConnection() ? "#3DD68C" : "#8A93A3";
    public string ActiveServerGroupTitle => SelectedTargetDatabase != null
        ? $"DATABASES ON {SelectedTargetDatabase.ServerSummary.ToUpperInvariant()}"
        : "ACTIVE DATABASES";

    partial void OnSwitcherSearchFilterChanged(string value)
    {
        ApplySwitcherFilter();
    }

    public MainViewModel()
    {
        _navbar = new NavbarViewModel();
        _sidebar = new SidebarViewModel();
        _editor = new EditorViewModel();
        _footer = new FooterViewModel();
        _terminal = new TerminalViewModel();
        _connectModal = new ConnectDatabaseModalViewModel();
        _confirmModal = new ConfirmActionModalViewModel();
        _exportModal = new ExportDataModalViewModel();
        _importModal = new ImportDataModalViewModel();
        _diagramModal = new DatabaseDiagramModalViewModel();
        _settingsModal = new SettingsModalViewModel();
        _updateModal = new UpdateModalViewModel();
        _userManagementModal = new UserManagementModalViewModel();
        _userManagementModal.OpenSqlInEditorCallback = (title, sql) =>
        {
            Editor.AddTab();
            if (Editor.SelectedTab != null)
            {
                Editor.SelectedTab.Title = title;
                Editor.SelectedTab.Text = sql;
            }
        };
        _userManagementModal.OpenConnectModalCallback = () => _connectModal.Open();
        _userManagementModal.RequestConfirmationCallback = (title, msg, target, onConfirm) =>
        {
            _confirmModal.Show(title, msg, target, isDestructive: true, confirmText: "Drop User", onConfirmed: onConfirm);
        };
        _navbar.RequestCheckForUpdates += () =>
        {
            _ = _updateModal.CheckForUpdatesAsync();
        };
        _sampleQueryResult = new QueryResultTableViewModel();
        _sampleSchema = new SchemaPropertiesTableViewModel();
        _impactPreview = new ImpactPreviewViewModel();
        _dryRunModal = new DryRunModalViewModel();
        _createFolderModal = new CreateFolderModalViewModel();
        _saveQueryModal = new SaveQueryModalViewModel();
        _createFolderModal.CreateFolderCallback = CreateWorkspaceFolderAsync;
        _saveQueryModal.SaveQueryCallback = SaveQueryToDiskAndStorageAsync;
        _saveQueryModal.RequestNewFolderCallback = onCreated =>
        {
            _ = OpenCreateFolderModalAsync(WorkspaceFolderKind.SavedQueries, onCreated);
        };
        _footer.QueryResult = _sampleQueryResult;
        _footer.Schema = _sampleSchema;
        _footer.Terminal = _terminal;
        _footer.ImpactPreview = _impactPreview;

        _impactPreview.CommitCallback = CommitDryRunReportAsync;
        _impactPreview.RollbackCallback = RollbackDryRunReportAsync;
        _dryRunModal.RunDryRunCallback = async (sql, noLock, dontShowAgain) =>
        {
            if (dontShowAgain)
            {
                SuppressDryRunSuggestion = true;
                await DatabaseStorageService.Instance.SaveSuppressDryRunSuggestionAsync(true);
            }
            IsDryRunNoLock = noLock;
            await ExecuteDryRunInternalAsync(sql);
        };
        _dryRunModal.RunDirectlyCallback = async (sql, dontShowAgain) =>
        {
            if (dontShowAgain)
            {
                SuppressDryRunSuggestion = true;
                await DatabaseStorageService.Instance.SaveSuppressDryRunSuggestionAsync(true);
            }
            await ExecuteQueryDirectAsync(sql);
        };

        _exportModal.PerformExportCallback = async (source, tableName, includeHeaders, filePath) =>
        {
            return await ExecuteDataExportAsync(source, tableName, includeHeaders, filePath);
        };
        _importModal.PerformImportCallback = async (tableName, mappedCols, rawRows, importMode, keyColumn, skipErrors, batchSize, progress) =>
        {
            return await ExecuteDataImportAsync(tableName, mappedCols, rawRows, importMode, keyColumn, skipErrors, batchSize, progress);
        };

        _importModal.LoadTableColumnsCallback = async tableName =>
        {
            string? key = ResolveActiveSessionKey();
            if (!string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.IsSessionOpen(key))
            {
                var cols = await DatabaseSessionService.Instance.GetColumnsAsync(tableName, key);
                var pks = await DatabaseSessionService.Instance.GetPrimaryKeyColumnsAsync(tableName, key);

                return cols.Select(c =>
                {
                    bool isPk = pks.Contains(c.ColumnName, StringComparer.OrdinalIgnoreCase);
                    bool isReq = isPk;
                    return (c.ColumnName, c.DataType, isPk, isReq);
                }).ToList();
            }

            return DemoDataProvider.GetSampleImportColumns();
        };

        _diagramModal.OpenTableDataCallback = async tableName =>
        {
            string q = $"SELECT * FROM {tableName} LIMIT 100;";
            if (Editor.SelectedTab != null) Editor.SelectedTab.Text = q;
            await ExecuteQuery();
        };

        _diagramModal.GenerateDdlCallback = tableName =>
        {
            GenerateTableDdlFor(tableName);
        };
        _diagramModal.RefreshDiagramCallback = async () =>
        {
            await OpenDiagramModal(forceRefresh: true);
        };
        _diagramModal.RefreshDiagramCallbackWithFlag = async (forceRefresh) =>
        {
            await OpenDiagramModal(forceRefresh: forceRefresh);
        };

        _footer.TerminalTabActivated += () =>
        {
            if (_terminal.Sessions.Count == 0)
            {
                _terminal.NewSession();
            }
        };

        ResetFooterTabs();

        _sampleQueryResult.EditCellModal.ExecuteQueryDetailedCallback = async sql =>
        {
            string? key = ResolveOpenSessionKey();
            if (string.IsNullOrEmpty(key))
            {
                return (true, null);
            }
            var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(sql, key);
            if (res.Success)
            {
                await Quell.Services.DatabaseStorageService.Instance.SaveQueryHistoryAsync(
                    sql, res.ExecutionTime, res.RowCount > 0 ? res.RowCount : 1, "Success");
                return (true, null);
            }
            return (false, res.Message);
        };
        _sampleQueryResult.EditCellModal.ExecuteQueryCallback = async sql =>
        {
            var (ok, _) = await _sampleQueryResult.EditCellModal.ExecuteQueryDetailedCallback(sql);
            return ok;
        };

        _sampleQueryResult.EditCellModal.InsertQueryToEditorCallback = sql =>
        {
            if (Editor.SelectedTab != null)
            {
                Editor.SelectedTab.Text = sql;
            }
            else
            {
                Editor.AddTab();
                if (Editor.SelectedTab != null) Editor.SelectedTab.Text = sql;
            }
        };

        _sampleQueryResult.EditCellModal.PreviewDryRunCallback = sql =>
        {
            OpenDryRunModalForQuery(sql);
        };

        _sampleQueryResult.RequestConfirmation = (title, msg, target, onConfirm) =>
        {
            _confirmModal.Show(
                title,
                msg,
                target,
                isDestructive: true,
                confirmText: "Delete Row",
                onConfirmed: onConfirm,
                secondaryButtonText: !string.IsNullOrWhiteSpace(target) ? "Dry Run" : null,
                onSecondaryAction: !string.IsNullOrWhiteSpace(target) ? () => OpenDryRunModalForQuery(target!) : null);
        };
        _sampleQueryResult.ExecuteQueryCallback = _sampleQueryResult.EditCellModal.ExecuteQueryCallback;
        _sampleQueryResult.ExecuteQueryDetailedCallback = _sampleQueryResult.EditCellModal.ExecuteQueryDetailedCallback;
        _sampleQueryResult.InsertQueryToEditorCallback = _sampleQueryResult.EditCellModal.InsertQueryToEditorCallback;
        _sampleQueryResult.RefreshCallback = RefreshQueryResultAsync;
        _sampleQueryResult.NavigateToForeignKeyCallback = NavigateToForeignKeyTableAsync;
        _sampleQueryResult.CancelQueryCallback = () => _activeQueryCts?.Cancel();

        async Task RecordGridMutationAsync(
            GridMutationType opType,
            string tableName,
            DatabaseType dbType,
            string forwardSql,
            string inverseSql,
            int affectedRowCount,
            string summary)
        {
            string? key = ResolveOpenSessionKey();
            if (string.IsNullOrEmpty(key))
                return;

            string dbName = SelectedTargetDatabase?.FullDisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;
            await DatabaseStorageService.Instance.RecordGridMutationAsync(new GridMutationAuditRecord
            {
                SessionKey = key,
                DatabaseName = dbName,
                DatabaseType = dbType,
                TableName = tableName,
                OperationType = opType,
                ForwardSql = forwardSql,
                InverseSql = inverseSql,
                AffectedRowCount = affectedRowCount,
                SummaryText = summary
            });
            await _sampleQueryResult.RefreshUndoStateAsync();
        }

        _sampleQueryResult.EditCellModal.OnMutationCommittedCallback = RecordGridMutationAsync;
        _sampleQueryResult.RecordGridMutationCallback = RecordGridMutationAsync;
        _sampleQueryResult.GetLatestUndoMutationCallback = async () =>
        {
            string? key = ResolveOpenSessionKey();
            if (string.IsNullOrEmpty(key))
                return null;
            return await DatabaseStorageService.Instance.GetLatestUndoableMutationAsync(key);
        };
        _sampleQueryResult.CheckIdentityColumnCallback = async (tableName, pkCols) =>
        {
            string? key = ResolveOpenSessionKey();
            if (string.IsNullOrEmpty(key) || pkCols.Count == 0)
                return false;
            return await DatabaseSessionService.Instance.IsColumnIdentityAsync(tableName, pkCols[0], key);
        };
        _sampleQueryResult.ExecuteUndoMutationCallback = async record =>
        {
            string? key = ResolveOpenSessionKey();
            if (string.IsNullOrEmpty(key))
                return (false, "No active database connection.");

            var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(record.InverseSql, key);
            if (!res.Success)
            {
                return (false, res.Message);
            }

            await DatabaseStorageService.Instance.MarkMutationUndoneAsync(record.Id);
            await DatabaseStorageService.Instance.SaveQueryHistoryAsync(
                record.InverseSql, res.ExecutionTime, record.AffectedRowCount, "Undo", record.DatabaseName);
            _ = Sidebar.RefreshHistoryAsync();
            return (true, res.Message);
        };

        _sampleQueryResult.ForeignKeyInspectorModal.FetchRecordCallback = async (tgtTable, tgtCol, val) =>
        {
            string? key = ResolveActiveSessionKey();
            if (!string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.IsSessionOpen(key))
            {
                DatabaseType dbType = SelectedTargetDatabase?.DatabaseType
                    ?? DatabaseSessionService.Instance.ActiveSession?.DatabaseType
                    ?? DatabaseType.MSSQL;

                string quotedTable = QueryResultTableViewModel.FormatIdentifier(tgtTable, dbType);
                string quotedCol = QueryResultTableViewModel.FormatIdentifier(tgtCol, dbType);
                string formattedVal = EditCellModalViewModel.FormatLiteralOrNumber(val, dbType);
                string whereClause = $"WHERE {quotedCol} = {formattedVal}";

                string q = dbType == DatabaseType.MSSQL
                    ? $"SELECT TOP 1 * FROM {quotedTable} {whereClause};"
                    : $"SELECT * FROM {quotedTable} {whereClause} LIMIT 1;";

                var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(q, key);
                if (res.Success && res.Rows.Count > 0)
                {
                    return res.Rows[0];
                }

                // Connected to real DB: never fall back to demo/sample rows
                return null;
            }

            return DemoDataProvider.GetSampleRow(tgtTable, tgtCol, val);
        };
        _sampleQueryResult.ForeignKeyInspectorModal.FetchTableSchemaCallback = async tgtTable =>
        {
            string? key = ResolveActiveSessionKey();
            if (!string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.IsSessionOpen(key))
            {
                var schema = await DatabaseMetadataService.Instance.GetTableSchemaAsync(tgtTable, key);
                if (schema != null)
                {
                    return new TableSchemaMetadata(
                        schema.ToColumnTuples(),
                        schema.PrimaryKeyColumns.ToList(),
                        schema.ForeignKeys.ToList());
                }
            }

            return DemoDataProvider.GetSampleTableMetadata(tgtTable);
        };
        _sampleQueryResult.ForeignKeyInspectorModal.NavigateToTableCallback = NavigateToForeignKeyTableAsync;
        _sampleQueryResult.CheckConnectionCallback = HasActiveDatabaseConnection;

        // Wire sidebar actions to editor and connect modal
        _sidebar.InsertQueryToEditor = q =>
        {
            if (Editor.SelectedTab != null)
            {
                Editor.SelectedTab.Text = q;
            }
            else
            {
                Editor.AddTab();
                if (Editor.SelectedTab != null) Editor.SelectedTab.Text = q;
            }
        };

        _sidebar.ExecuteQueryInEditor = async q =>
        {
            try
            {
                if (Editor.SelectedTab != null)
                {
                    Editor.SelectedTab.Text = q;
                }
                else
                {
                    Editor.AddTab();
                    if (Editor.SelectedTab != null) Editor.SelectedTab.Text = q;
                }
                await ExecuteQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MainViewModel] ExecuteQueryInEditor error: {ex.Message}");
            }
        };

        _sidebar.OpenConnectModal = () => _connectModal.Open();

        _sidebar.OpenQueryInNewTab = (title, sql) =>
        {
            Editor.AddTab();
            if (Editor.SelectedTab != null)
            {
                Editor.SelectedTab.Title = title;
                Editor.SelectedTab.Text = sql;
            }
        };

        _sidebar.OpenSavedQueryRecordInNewTab = (record, sql) =>
        {
            Editor.AddTab();
            if (Editor.SelectedTab != null)
            {
                string fileName = !string.IsNullOrWhiteSpace(record.FilePath)
                    ? System.IO.Path.GetFileName(record.FilePath)
                    : WorkspaceFolderFileService.EnsureSqlExtension(record.Title);
                Editor.SelectedTab.Title = fileName;
                Editor.SelectedTab.Text = sql;
                Editor.SelectedTab.SavedQueryId = record.Id > 0 ? record.Id : null;
                Editor.SelectedTab.FilePath = record.FilePath ?? string.Empty;
                Editor.SelectedTab.FolderName = record.FolderName ?? string.Empty;
            }
        };

        _sidebar.RequestCreateConnectionFolderModal = () =>
        {
            _ = OpenCreateFolderModalAsync(WorkspaceFolderKind.DatabaseConnections);
        };

        _sidebar.RequestCreateQueryFolderModal = () =>
        {
            _ = OpenCreateFolderModalAsync(WorkspaceFolderKind.SavedQueries);
        };

        _sidebar.RequestSaveQueryModal = (sqlOverride, titleOverride, preselectedFolder) =>
        {
            _ = OpenSaveQueryModalAsync(sqlOverride, titleOverride, preselectedFolder);
        };

        _sidebar.GetCurrentEditorQuery = () => Editor.SelectedTab?.Text ?? string.Empty;
        _sidebar.GetCurrentEditorTitle = () => Editor.SelectedTab?.Title ?? string.Empty;

        _sidebar.ViewTableStructureCallback = async tableName =>
        {
            if (string.IsNullOrWhiteSpace(tableName)) return;
            await LoadTablePropertiesAsync(tableName);
            ShowSchemaPropertiesFooter();
        };

        _sidebar.ShowTableMetadataInResultCallback = ShowTableMetadataInResultAsync;

        _sidebar.ShowTableInDiagramCallback = async _ =>
        {
            await OpenDiagramModal();
        };

        _sidebar.GenerateTableScriptCallback = GenerateTableScriptAsync;

        _sidebar.RequestTruncateConfirmationCallback = (title, msg, target, onConfirm) =>
        {
            _confirmModal.Show(title, msg, target, isDestructive: true, confirmText: "Truncate", onConfirmed: onConfirm);
        };

        _sidebar.RequestClearHistoryConfirmationCallback = (title, msg, onConfirm) =>
        {
            _confirmModal.Show(title, msg, "Query History", isDestructive: true, confirmText: "Clear All", onConfirmed: onConfirm);
        };

        _sidebar.RequestActivateConnection = rec =>
        {
            _ = ActivateDatabaseConnectionAsync(rec);
        };

        _sidebar.RequestEditConnection = rec =>
        {
            _connectModal.OpenForEdit(rec);
        };

        _sidebar.ManageUsersCallback = async sessionKey =>
        {
            await OpenUserManagementModal(sessionKey);
        };

        _sidebar.ConnectionDeleted += rec =>
        {
            _ = RefreshAvailableDatabasesAsync();
        };

        _sidebar.ConnectionDisconnected += rec =>
        {
            if (SelectedTargetDatabase?.ConnectionId == rec.Id)
            {
                SelectedTargetDatabase = null;
                SampleQueryResult.TargetDatabaseName = "(No Connection)";
            }
            _ = RefreshAvailableDatabasesAsync();
        };

        _connectModal.ConnectionDeleted += rec =>
        {
            _ = RefreshAvailableDatabasesAsync();
        };

        // Listen for live database connection changes to update the UI badge and reload available databases
        DatabaseSessionService.Instance.ConnectionChanged += () =>
        {
            try
            {
                SampleQueryResult.IsConnectedToDatabase = HasActiveDatabaseConnection();
                Navbar.UpdateConnectionStatus();
                Terminal.UpdateConnectionContext(DatabaseSessionService.Instance.ActiveConfig);
                NotifyTargetSwitcherProperties();
                _ = RefreshAvailableDatabasesAsync();
                _ = SampleQueryResult.RefreshUndoStateAsync();
                HasPendingDryRun = DatabaseSessionService.Instance.HasPendingDryRunTransaction(ResolveActiveSessionKey());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MainViewModel] ConnectionChanged handler error: {ex.Message}");
            }
        };

        DatabaseSessionService.Instance.DryRunStateChanged += () =>
        {
            HasPendingDryRun = DatabaseSessionService.Instance.HasPendingDryRunTransaction(ResolveActiveSessionKey());
        };

        // Initialize SQLite local storage, load available databases and tables
        _ = InitializeStartupAsync();
    }

    private async Task InitializeStartupAsync()
    {
        await Quell.Services.DatabaseStorageService.Instance.InitializeAsync();
        SuppressDryRunSuggestion = await Quell.Services.DatabaseStorageService.Instance.GetSuppressDryRunSuggestionAsync();
        await RefreshAvailableDatabasesAsync();
        await Sidebar.RefreshAsync();
        await SampleQueryResult.RefreshUndoStateAsync();

        // If an update was discovered during splash screen, surface the modal
        if (AppUpdateService.Instance.IsUpdateAvailable && AppUpdateService.Instance.LatestRelease != null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                UpdateModal.ApplyRelease(AppUpdateService.Instance.LatestRelease);
                UpdateModal.Open();
            });
        }

        // Secondary non-blocking background check in case network was slow at launch
        _ = Task.Run(async () =>
        {
            await Task.Delay(2000).ConfigureAwait(false);
            if (!AppUpdateService.Instance.IsUpdateAvailable)
            {
                await AppUpdateService.Instance.CheckForUpdatesAsync().ConfigureAwait(false);
            }
        });
    }

    private string? ResolveActiveSessionKey() =>
        SelectedTargetDatabase?.Key ?? DatabaseSessionService.Instance.ActiveSession?.Key;

    private string? ResolveOpenSessionKey()
    {
        string? selectedKey = SelectedTargetDatabase?.Key;
        if (!string.IsNullOrEmpty(selectedKey) && DatabaseSessionService.Instance.IsSessionOpen(selectedKey))
        {
            return selectedKey;
        }

        var active = DatabaseSessionService.Instance.ActiveSession;
        if (active != null && DatabaseSessionService.Instance.IsSessionOpen(active.Key))
        {
            return active.Key;
        }

        return DatabaseSessionService.Instance.OpenSessions
            .FirstOrDefault(s => s.Connection.State == ConnectionState.Open)?.Key;
    }

    private bool HasActiveDatabaseConnection()
    {
        if (DatabaseSessionService.Instance.IsConnected) return true;
        string? key = SelectedTargetDatabase?.Key;
        return !string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.IsSessionOpen(key);
    }

    private bool _isUpdatingTargetSilently;
    private bool _isRefreshingAvailableDbs;
    private bool _refreshAvailableDbsRequested;
    private bool _isRefreshingSwitcherDbs;
    private bool _refreshSwitcherDbsRequested;

    public async Task RefreshAvailableDatabasesAsync()
    {
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(RefreshAvailableDatabasesAsync);
            return;
        }

        if (_isRefreshingAvailableDbs)
        {
            _refreshAvailableDbsRequested = true;
            return;
        }

        _isRefreshingAvailableDbs = true;
        try
        {
            do
            {
                _refreshAvailableDbsRequested = false;
                await RefreshAvailableDatabasesInternalAsync();
            } while (_refreshAvailableDbsRequested);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainViewModel] RefreshAvailableDatabasesAsync error: {ex.Message}");
        }
        finally
        {
            _isRefreshingAvailableDbs = false;
        }
    }

    private async Task RefreshAvailableDatabasesInternalAsync()
    {
        var conns = (await Quell.Services.DatabaseStorageService.Instance.GetRecentConnectionsAsync())
            .Where(c => !c.Server.Contains("quell", StringComparison.OrdinalIgnoreCase) && !c.DatabaseName.Contains("quell", StringComparison.OrdinalIgnoreCase) && !c.Server.Contains("fdb_studio", StringComparison.OrdinalIgnoreCase) && !c.DatabaseName.Contains("fdb_studio", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var currentSelectedKey = SelectedTargetDatabase?.Key;
        var activeSessionKey = DatabaseSessionService.Instance.IsConnected
            ? DatabaseSessionService.Instance.ActiveSession?.Key
            : null;

        AvailableTargetDatabases.Clear();
        TargetDatabaseItem? itemToSelect = null;

        foreach (var c in conns)
        {
            string key = c.Id > 0 ? $"id_{c.Id}" : $"{c.DatabaseType}_{c.Server}_{c.Port}_{c.DatabaseName}";
            bool isOpen = DatabaseSessionService.Instance.IsSessionOpen(key);
            var targetItem = new TargetDatabaseItem
            {
                ConnectionId = c.Id,
                Key = key,
                DatabaseType = c.DatabaseType,
                DisplayName = c.DisplayTitle,
                Server = c.Server,
                Port = c.Port,
                DatabaseName = c.DatabaseName,
                AuthType = c.AuthType,
                Username = c.Username,
                Password = c.Password ?? string.Empty,
                IsLocalSqlite = false,
                IsConnected = isOpen
            };

            AvailableTargetDatabases.Add(targetItem);

            if (!string.IsNullOrEmpty(activeSessionKey) && key == activeSessionKey)
            {
                itemToSelect = targetItem;
            }
            else if (itemToSelect == null && key == currentSelectedKey)
            {
                itemToSelect = targetItem;
            }
            else if (itemToSelect == null && isOpen)
            {
                itemToSelect = targetItem;
            }
        }

        if (itemToSelect != null)
        {
            if (SelectedTargetDatabase?.Key != itemToSelect.Key)
            {
                _isUpdatingTargetSilently = true;
                try
                {
                    SelectedTargetDatabase = itemToSelect;
                }
                finally
                {
                    _isUpdatingTargetSilently = false;
                }
            }
        }
        else if (SelectedTargetDatabase != null && !AvailableTargetDatabases.Any(d => d.Key == SelectedTargetDatabase.Key))
        {
            _isUpdatingTargetSilently = true;
            try
            {
                SelectedTargetDatabase = null;
                SampleQueryResult.TargetDatabaseName = "(No Connection)";
            }
            finally
            {
                _isUpdatingTargetSilently = false;
            }
        }

        SampleQueryResult.IsConnectedToDatabase = HasActiveDatabaseConnection();
        NotifyTargetSwitcherProperties();
        _ = RefreshServerDatabasesForSwitcherAsync();
    }

    private void NotifyTargetSwitcherProperties()
    {
        OnPropertyChanged(nameof(HasSelectedTargetDatabase));
        OnPropertyChanged(nameof(ActiveTargetName));
        OnPropertyChanged(nameof(ActiveTargetServerSummary));
        OnPropertyChanged(nameof(ActiveTargetDialect));
        OnPropertyChanged(nameof(HasActiveTargetDialect));
        OnPropertyChanged(nameof(ActiveTargetStatusDotColor));
        OnPropertyChanged(nameof(ActiveServerGroupTitle));
    }

    public async Task RefreshServerDatabasesForSwitcherAsync()
    {
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(RefreshServerDatabasesForSwitcherAsync);
            return;
        }

        if (_isRefreshingSwitcherDbs)
        {
            _refreshSwitcherDbsRequested = true;
            return;
        }

        _isRefreshingSwitcherDbs = true;
        try
        {
            do
            {
                _refreshSwitcherDbsRequested = false;
                string? key = ResolveActiveSessionKey();
                List<string> fetched;

                if (!string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.IsSessionOpen(key))
                {
                    fetched = await Task.Run(() => DatabaseSessionService.Instance.GetServerDatabasesAsync(key));
                }
                else if (SelectedTargetDatabase != null && !string.IsNullOrWhiteSpace(SelectedTargetDatabase.DatabaseName))
                {
                    fetched = new List<string> { SelectedTargetDatabase.DatabaseName };
                }
                else
                {
                    fetched = new List<string>();
                }

                _activeServerDatabaseNames.Clear();
                _activeServerDatabaseNames.AddRange(fetched);
                ApplySwitcherFilter();
            } while (_refreshSwitcherDbsRequested);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainViewModel] RefreshServerDatabasesForSwitcherAsync error: {ex.Message}");
            ApplySwitcherFilter();
        }
        finally
        {
            _isRefreshingSwitcherDbs = false;
        }
    }

    private void ApplySwitcherFilter()
    {
        string term = SwitcherSearchFilter?.Trim().ToLowerInvariant() ?? string.Empty;
        string currentDb = SelectedTargetDatabase?.DatabaseName
            ?? DatabaseSessionService.Instance.ActiveConfig?.Database
            ?? string.Empty;

        FilteredServerDatabases.Clear();
        foreach (var db in _activeServerDatabaseNames)
        {
            if (string.IsNullOrEmpty(term) || db.ToLowerInvariant().Contains(term))
            {
                FilteredServerDatabases.Add(new DatabaseSwitcherDbItem
                {
                    Name = db,
                    IsCurrent = string.Equals(db, currentDb, StringComparison.OrdinalIgnoreCase)
                });
            }
        }

        FilteredOtherConnections.Clear();
        foreach (var conn in AvailableTargetDatabases)
        {
            if (SelectedTargetDatabase != null && conn.Key == SelectedTargetDatabase.Key)
                continue;

            if (string.IsNullOrEmpty(term) ||
                conn.FullDisplayName.ToLowerInvariant().Contains(term) ||
                conn.ServerSummary.ToLowerInvariant().Contains(term) ||
                conn.DialectTag.ToLowerInvariant().Contains(term))
            {
                FilteredOtherConnections.Add(conn);
            }
        }
    }

    [RelayCommand]
    public async Task SwitchDatabaseOnActiveServerAsync(string? databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName)) return;

        try
        {
            string? key = ResolveActiveSessionKey();
            if (!string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.IsSessionOpen(key))
            {
                bool switched = await Task.Run(() => DatabaseSessionService.Instance.SwitchActiveDatabaseCatalogAsync(databaseName, key));
                if (switched)
                {
                    if (SelectedTargetDatabase != null &&
                        (SelectedTargetDatabase.DatabaseType == DatabaseType.MSSQL || SelectedTargetDatabase.DatabaseType == DatabaseType.MySQL))
                    {
                        SelectedTargetDatabase.DatabaseName = databaseName;
                        SelectedTargetDatabase.DisplayName = databaseName;
                    }
                    await RefreshAvailableDatabasesAsync();
                    NotifyTargetSwitcherProperties();
                    ApplySwitcherFilter();
                    SampleQueryResult.TargetDatabaseName = SelectedTargetDatabase?.FullDisplayName ?? databaseName;
                    Navbar.UpdateConnectionStatus();
                    await Sidebar.RefreshAsync();
                    _ = DatabaseMetadataService.Instance.WarmSessionForIntelliSenseAsync(key);
                }
                return;
            }

            var current = SelectedTargetDatabase;
            if (current == null) return;

            var config = new DatabaseConnectionConfig
            {
                Id = 0,
                DatabaseType = current.DatabaseType,
                Server = current.Server,
                Port = current.Port,
                Database = databaseName,
                AuthType = current.AuthType,
                Username = current.Username,
                Password = current.Password ?? string.Empty,
                FilePath = current.Server,
                TrustServerCertificate = true
            };

            await Task.Run(() => DatabaseSessionService.Instance.ConnectAsync(config));
            await RefreshAvailableDatabasesAsync();
            await Sidebar.RefreshAsync();
            _ = DatabaseMetadataService.Instance.WarmSessionForIntelliSenseAsync(config.ConnectionKey);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainViewModel] SwitchDatabaseOnActiveServerAsync error: {ex.Message}");
            SampleQueryResult.LastQueryMessage = $"Failed to switch database: {ex.Message}";
            SampleQueryResult.HasLastQueryMessage = true;
        }
    }

    [RelayCommand]
    public async Task SelectTargetFromSwitcherAsync(TargetDatabaseItem? item)
    {
        if (item == null) return;
        SelectedTargetDatabase = item;
        var rec = new ConnectionRecord
        {
            Id = item.ConnectionId ?? 0,
            DatabaseType = item.DatabaseType,
            Server = item.Server,
            Port = item.Port,
            DatabaseName = item.DatabaseName,
            AuthType = item.AuthType,
            Username = item.Username,
            Password = item.Password
        };
        await ActivateDatabaseConnectionAsync(rec);
    }

    [RelayCommand]
    public void ManageConnections()
    {
        Sidebar.IsVisible = true;
        Sidebar.SelectedTab = "Databases";
        Sidebar.IsDockExpanded = true;
    }

    partial void OnSelectedTargetDatabaseChanged(TargetDatabaseItem? value)
    {
        if (_isUpdatingTargetSilently) return;

        if (value == null)
        {
            SampleQueryResult.TargetDatabaseName = "(No Connection)";
            SampleQueryResult.IsConnectedToDatabase = HasActiveDatabaseConnection();
            NotifyTargetSwitcherProperties();
            ApplySwitcherFilter();
            return;
        }

        SampleQueryResult.TargetDatabaseName = value.FullDisplayName;
        if (DatabaseSessionService.Instance.IsSessionOpen(value.Key) &&
            DatabaseSessionService.Instance.ActiveSession?.Key != value.Key)
        {
            DatabaseSessionService.Instance.SetActiveSession(value.Key);
        }
        SampleQueryResult.IsConnectedToDatabase = HasActiveDatabaseConnection();
        NotifyTargetSwitcherProperties();
        ApplySwitcherFilter();
        _ = SampleQueryResult.RefreshUndoStateAsync();
    }

    public async Task ActivateDatabaseConnectionAsync(ConnectionRecord record)
    {
        if (record == null) return;
        try
        {
            string key = record.Id > 0 ? $"id_{record.Id}" : $"{record.DatabaseType}_{record.Server}_{record.Port}_{record.DatabaseName}";

            if (!DatabaseSessionService.Instance.IsSessionOpen(key))
            {
                var config = new DatabaseConnectionConfig
                {
                    Id = record.Id,
                    DatabaseType = record.DatabaseType,
                    Server = record.Server,
                    Port = record.Port,
                    Database = record.DatabaseName,
                    AuthType = record.AuthType,
                    Username = record.Username,
                    Password = record.Password ?? string.Empty,
                    FilePath = record.Server,
                    TrustServerCertificate = true
                };
                var res = await DatabaseSessionService.Instance.ConnectAsync(config);
                if (!res.Success)
                {
                    SampleQueryResult.LastQueryMessage = $"Could not connect: {res.Message}";
                    SampleQueryResult.HasLastQueryMessage = true;
                    return;
                }
            }
            else
            {
                DatabaseSessionService.Instance.SetActiveSession(key);
            }

            await RefreshAvailableDatabasesAsync();
            var match = AvailableTargetDatabases.FirstOrDefault(d => d.Key == key);
            if (match != null)
            {
                SelectedTargetDatabase = match;
            }
            await Sidebar.RefreshAsync();
            _ = DatabaseMetadataService.Instance.WarmSessionForIntelliSenseAsync(key);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainViewModel] ActivateDatabaseConnectionAsync error: {ex.Message}");
            SampleQueryResult.LastQueryMessage = $"Connection switch error: {ex.Message}";
            SampleQueryResult.HasLastQueryMessage = true;
        }
    }

    private CancellationTokenSource? _activeQueryCts;
    private Avalonia.Threading.DispatcherTimer? _queryLoadingTimer;
    private System.Diagnostics.Stopwatch? _queryLoadingSw;

    private void StartQueryLoadingTimer()
    {
        StopQueryLoadingTimer();
        SampleQueryResult.LoadingElapsedText = "0.0 s";
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) return;
        _queryLoadingSw = System.Diagnostics.Stopwatch.StartNew();
        _queryLoadingTimer = new Avalonia.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _queryLoadingTimer.Tick += (_, _) =>
        {
            if (_queryLoadingSw != null)
            {
                SampleQueryResult.LoadingElapsedText = $"{_queryLoadingSw.Elapsed.TotalSeconds:0.0} s";
            }
        };
        _queryLoadingTimer.Start();
    }

    private void StopQueryLoadingTimer()
    {
        if (_queryLoadingTimer != null)
        {
            _queryLoadingTimer.Stop();
            _queryLoadingTimer = null;
        }
        _queryLoadingSw?.Stop();
        _queryLoadingSw = null;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ExecuteQuery()
    {
        string query = Editor.GetQueryToExecute();

        if (!SuppressDryRunSuggestion)
        {
            var dmlInfo = SqlDmlAnalyzer.Analyze(query);
            if (dmlInfo.Kind is DmlOperationKind.Update or DmlOperationKind.Delete or DmlOperationKind.Insert)
            {
                string targetDb = SelectedTargetDatabase?.FullDisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;
                DatabaseType dbType = SelectedTargetDatabase?.DatabaseType
                    ?? DatabaseSessionService.Instance.ActiveSession?.DatabaseType
                    ?? DatabaseType.MSSQL;

                DryRunModal.OpenSuggestion(query, targetDb, dbType, IsDryRunNoLock);
                return;
            }
        }

        await ExecuteQueryDirectAsync(query);
    }

    private async Task ExecuteQueryDirectAsync(string query)
    {
        var previousCts = _activeQueryCts;
        var cts = new CancellationTokenSource();
        _activeQueryCts = cts;
        try { previousCts?.Cancel(); } catch (ObjectDisposedException) { }
        var ct = cts.Token;

        string execTime = "0 ms";
        int rowCount = 0;
        string status = "Success";
        string targetDbName = SelectedTargetDatabase?.FullDisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;

        string? inferredTable = ExtractTableNameFromQuery(query);
        if (!string.IsNullOrEmpty(SampleQueryResult.SearchFilter))
        {
            SampleQueryResult.SearchFilter = string.Empty;
        }
        SampleQueryResult.IsLoading = true;
        SampleQueryResult.LoadingMessage = !string.IsNullOrWhiteSpace(inferredTable) 
            ? $"Loading {inferredTable}..." 
            : "Executing query...";
        StartQueryLoadingTimer();
        ShowQueryResultFooter();

        try
        {
            if (SelectedTargetDatabase == null)
            {
                var activeSession = DatabaseSessionService.Instance.ActiveSession;
                if (activeSession != null)
                {
                    var match = AvailableTargetDatabases.FirstOrDefault(d => d.Key == activeSession.Key);
                    if (match != null)
                    {
                        SelectedTargetDatabase = match;
                    }
                }
            }

            if (SelectedTargetDatabase == null && !HasActiveDatabaseConnection())
            {
                SampleQueryResult.IsConnectedToDatabase = false;
                string? checkTable = ExtractTableNameFromQuery(query);
                string normTable = DemoDataProvider.NormalizeTableName(checkTable);
                if (DemoDataProvider.IsSampleTableName(normTable))
                {
                    SampleQueryResult.LoadSampleReferencedTable(normTable, null, null);
                    SampleQueryResult.LastExecutedQuery = query;
                    SampleQueryResult.LastQueryMessage = $"Loaded sample data for '{normTable}' ({SampleQueryResult.TotalRows} rows)";
                    SampleQueryResult.HasLastQueryMessage = true;
                    SampleQueryResult.TargetDatabaseName = "Sample DB";
                    ShowQueryResultFooter();
                    return;
                }

                SampleQueryResult.CurrentTableName = string.Empty;
                SampleQueryResult.ClearMetadata();
                SampleQueryResult.SetResults(
                    new List<string> { "Status", "Message" },
                    new List<QueryResultRow>
                    {
                        new QueryResultRow
                        {
                            RowIndex = 1,
                            ["Status"] = "Not Connected",
                            ["Message"] = "No active database connection. Click a database in the Object Explorer to connect."
                        }
                    },
                    "0 ms");
                SampleQueryResult.TargetDatabaseName = "(No Connection)";
                ShowQueryResultFooter();
                return;
            }

            targetDbName = SelectedTargetDatabase?.FullDisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;
            string key = ResolveActiveSessionKey() ?? string.Empty;
            var targetSnapshot = SelectedTargetDatabase;

            if (!string.IsNullOrEmpty(key) && !DatabaseSessionService.Instance.IsSessionOpen(key) && targetSnapshot != null)
            {
                SampleQueryResult.LoadingMessage = $"Connecting to {targetSnapshot.FullDisplayName}...";
                var connResult = await Task.Run(async () =>
                {
                    string pass = targetSnapshot.Password ?? string.Empty;
                    if (string.IsNullOrEmpty(pass) && (targetSnapshot.ConnectionId ?? 0) > 0)
                    {
                        try
                        {
                            var savedRec = await Quell.Services.DatabaseStorageService.Instance.GetConnectionByIdAsync(targetSnapshot.ConnectionId!.Value).ConfigureAwait(false);
                            if (savedRec != null && !string.IsNullOrEmpty(savedRec.Password))
                            {
                                pass = savedRec.Password;
                                targetSnapshot.Password = pass;
                            }
                        }
                        catch { }
                    }

                    var config = new DatabaseConnectionConfig
                    {
                        Id = targetSnapshot.ConnectionId ?? 0,
                        DatabaseType = targetSnapshot.DatabaseType,
                        Server = targetSnapshot.Server,
                        Port = targetSnapshot.Port,
                        Database = targetSnapshot.DatabaseName,
                        AuthType = targetSnapshot.AuthType,
                        Username = targetSnapshot.Username,
                        Password = pass,
                        FilePath = targetSnapshot.Server,
                        TrustServerCertificate = true
                    };
                    return await DatabaseSessionService.Instance.ConnectAsync(config, ct).ConfigureAwait(false);
                }, ct);

                if (ct.IsCancellationRequested || !ReferenceEquals(_activeQueryCts, cts)) return;

                if (!connResult.Success)
                {
                    // Fallback to sample data if user is querying a sample table
                    string? fallbackTable = ExtractTableNameFromQuery(query);
                    string normFallback = DemoDataProvider.NormalizeTableName(fallbackTable);
                    if (DemoDataProvider.IsSampleTableName(normFallback))
                    {
                        SampleQueryResult.LoadSampleReferencedTable(normFallback, null, null);
                        SampleQueryResult.LastExecutedQuery = query;
                        SampleQueryResult.LastQueryMessage = $"Loaded sample data for '{normFallback}' ({SampleQueryResult.TotalRows} rows)";
                        SampleQueryResult.HasLastQueryMessage = true;
                        SampleQueryResult.TargetDatabaseName = "Sample DB";
                        ShowQueryResultFooter();
                        return;
                    }

                    SampleQueryResult.IsConnectedToDatabase = HasActiveDatabaseConnection();
                    SampleQueryResult.CurrentTableName = string.Empty;
                    SampleQueryResult.ClearMetadata();
                    SampleQueryResult.SetResults(
                        new List<string> { "Error", "TargetDatabase" },
                        new List<QueryResultRow>
                        {
                            new QueryResultRow
                            {
                                RowIndex = 1,
                                ["Error"] = connResult.Message,
                                ["TargetDatabase"] = targetDbName
                            }
                        },
                        "0 ms");
                    SampleQueryResult.TargetDatabaseName = targetDbName;
                    ShowQueryResultFooter();
                    return;
                }

                SampleQueryResult.LoadingMessage = !string.IsNullOrWhiteSpace(inferredTable)
                    ? $"Loading {inferredTable}..."
                    : "Executing query...";
                _ = DatabaseMetadataService.Instance.WarmSessionForIntelliSenseAsync(key);
            }
            else
            {
                DatabaseSessionService.Instance.SetActiveSession(key);
            }

            SampleQueryResult.IsConnectedToDatabase = true;
            SampleQueryResult.CurrentDatabaseType = SelectedTargetDatabase?.DatabaseType
                ?? DatabaseSessionService.Instance.ActiveSession?.Config.DatabaseType
                ?? DatabaseType.MSSQL;

            // Execute query + optional PK/FK metadata completely off the UI thread so UI stays 100% responsive
            var bgExec = await Task.Run(async () =>
            {
                var qResult = await DatabaseSessionService.Instance.ExecuteQueryAsync(query, key, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                {
                    return (Result: qResult, TableName: (string?)null, Schema: (TableSchemaDetail?)null);
                }

                string? table = qResult.Success && qResult.ColumnNames.Count > 0
                    ? ExtractTableNameFromQuery(query)
                    : null;

                TableSchemaDetail? schema = null;

                if (!string.IsNullOrWhiteSpace(table))
                {
                    try
                    {
                        schema = await DatabaseMetadataService.Instance
                            .GetTableSchemaAsync(table, key, cancellationToken: ct)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MainViewModel] Metadata lookup failed for '{table}': {ex.Message}");
                    }
                }

                return (Result: qResult, TableName: table, Schema: schema);
            }, ct);

            if (ct.IsCancellationRequested || !ReferenceEquals(_activeQueryCts, cts)) return;

            var result = bgExec.Result;
            execTime = result.ExecutionTime;
            status = result.Success ? "Success" : "Failed";
            inferredTable = bgExec.TableName;

            SampleQueryResult.CurrentTableName = inferredTable ?? string.Empty;
            SampleQueryResult.ClearMetadata();

            if (result.Success && result.ColumnNames.Count > 0)
            {
                if (bgExec.Schema != null)
                {
                    SampleQueryResult.PrepareTableSchema(bgExec.Schema);
                }
                SampleQueryResult.SetResults(result.ColumnNames, result.Rows, result.ExecutionTime);
                SampleQueryResult.LastExecutedQuery = query;
                rowCount = result.Rows.Count;
                if (result.Rows.Count == 0)
                {
                    SampleQueryResult.LastQueryMessage = $"Query executed successfully — 0 rows returned ({result.ExecutionTime})";
                    SampleQueryResult.HasLastQueryMessage = true;
                }
                else
                {
                    SampleQueryResult.LastQueryMessage = string.Empty;
                    SampleQueryResult.HasLastQueryMessage = false;
                }
            }
            else if (result.Success && result.ColumnNames.Count == 0)
            {
                SampleQueryResult.SetResults(
                    new List<string> { "Status", "Message", "TargetDatabase" },
                    new List<QueryResultRow>
                    {
                        new QueryResultRow
                        {
                            RowIndex = 1,
                            ["Status"] = "Success",
                            ["Message"] = result.Message,
                            ["TargetDatabase"] = targetDbName
                        }
                    },
                    execTime);
                SampleQueryResult.LastQueryMessage = result.Message;
                SampleQueryResult.HasLastQueryMessage = true;
                rowCount = result.RowCount;
            }
            else if (!result.Success)
            {
                SampleQueryResult.SetResults(
                    new List<string> { "Error", "TargetDatabase" },
                    new List<QueryResultRow>
                    {
                        new QueryResultRow
                        {
                            RowIndex = 1,
                            ["Error"] = result.Message,
                            ["TargetDatabase"] = targetDbName
                        }
                    },
                    execTime);
                SampleQueryResult.LastQueryMessage = string.Empty;
                SampleQueryResult.HasLastQueryMessage = false;
            }

            SampleQueryResult.TargetDatabaseName = targetDbName;

            await Task.Run(() => Quell.Services.DatabaseStorageService.Instance.SaveQueryHistoryAsync(
                query, execTime, rowCount, status, targetDbName));

            _ = Sidebar.RefreshHistoryAsync();
            ShowQueryResultFooter();
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_activeQueryCts, cts))
            {
                SampleQueryResult.LastQueryMessage = "Query cancelled.";
                SampleQueryResult.HasLastQueryMessage = true;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainViewModel] ExecuteQuery exception: {ex.Message}");
            if (!ct.IsCancellationRequested && ReferenceEquals(_activeQueryCts, cts))
            {
                SampleQueryResult.SetResults(
                    new List<string> { "Error", "TargetDatabase" },
                    new List<QueryResultRow>
                    {
                        new QueryResultRow
                        {
                            RowIndex = 1,
                            ["Error"] = ex.Message,
                            ["TargetDatabase"] = targetDbName
                        }
                    },
                    "0 ms");
                SampleQueryResult.LastQueryMessage = $"Query execution error: {ex.Message}";
                SampleQueryResult.HasLastQueryMessage = true;
                ShowQueryResultFooter();
            }
        }
        finally
        {
            if (ReferenceEquals(_activeQueryCts, cts))
            {
                StopQueryLoadingTimer();
                SampleQueryResult.IsLoading = false;
                _activeQueryCts = null;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    public void OpenDryRunModal()
    {
        OpenDryRunModalForQuery(Editor.GetQueryToExecute());
    }

    public void OpenDryRunModalForQuery(string query)
    {
        string targetDbName = SelectedTargetDatabase?.FullDisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;
        DatabaseType dbType = SelectedTargetDatabase?.DatabaseType
            ?? DatabaseSessionService.Instance.ActiveSession?.DatabaseType
            ?? DatabaseType.MSSQL;

        DryRunModal.Open(query, targetDbName, dbType, IsDryRunNoLock);
    }

    [RelayCommand]
    public async Task ExecuteDryRun()
    {
        await ExecuteDryRunInternalAsync(Editor.GetQueryToExecute());
    }

    private async Task ExecuteDryRunInternalAsync(string query)
    {
        string? key = ResolveActiveSessionKey();
        string targetDbName = SelectedTargetDatabase?.FullDisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;
        DatabaseType dbType = SelectedTargetDatabase?.DatabaseType
            ?? DatabaseSessionService.Instance.ActiveSession?.DatabaseType
            ?? DatabaseType.MSSQL;

        ShowImpactPreviewFooter();

        if (!string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.HasPendingDryRunTransaction(key))
        {
            ImpactPreview.DetailsMessage = "A Dry Run transaction is already pending — click Commit Changes or Rollback before starting another.";
            return;
        }

        ImpactPreview.IsLoading = true;
        ImpactPreview.LoadingMessage = IsDryRunNoLock
            ? "Running No-Lock Pre-Flight SELECT & Blast-Radius analysis..."
            : "Executing inside uncommitted transaction & calculating FK blast radius...";

        try
        {
            if (SelectedTargetDatabase == null)
            {
                var activeSession = DatabaseSessionService.Instance.ActiveSession;
                if (activeSession != null)
                {
                    var match = AvailableTargetDatabases.FirstOrDefault(d => d.Key == activeSession.Key);
                    if (match != null) SelectedTargetDatabase = match;
                    key = ResolveActiveSessionKey();
                }
            }

            if (!string.IsNullOrEmpty(key) && !DatabaseSessionService.Instance.IsSessionOpen(key) && SelectedTargetDatabase != null)
            {
                var snap = SelectedTargetDatabase;
                var config = new DatabaseConnectionConfig
                {
                    Id = snap.ConnectionId ?? 0,
                    DatabaseType = snap.DatabaseType,
                    Server = snap.Server,
                    Port = snap.Port,
                    Database = snap.DatabaseName,
                    AuthType = snap.AuthType,
                    Username = snap.Username,
                    Password = snap.Password ?? string.Empty,
                    FilePath = snap.Server,
                    TrustServerCertificate = true
                };
                var connRes = await Task.Run(() => DatabaseSessionService.Instance.ConnectAsync(config));
                if (!connRes.Success)
                {
                    key = null;
                }
            }

            var report = await Task.Run(() => BlastRadiusService.Instance.ExecuteDryRunAsync(
                query,
                key,
                targetDbName,
                dbType,
                IsDryRunNoLock));

            ImpactPreview.LoadReport(report);
            HasPendingDryRun = !string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.HasPendingDryRunTransaction(key);
        }
        catch (Exception ex)
        {
            ImpactPreview.LoadReport(new BlastRadiusReport
            {
                Success = false,
                IsNoLockEstimate = IsDryRunNoLock,
                Sql = query,
                SessionKey = key ?? string.Empty,
                DatabaseName = targetDbName,
                DatabaseType = dbType,
                Severity = DryRunSeverity.Blocked,
                Headline = "Dry Run failed",
                ErrorMessage = ex.Message
            });
        }
        finally
        {
            ImpactPreview.IsLoading = false;
        }
    }

    private async Task CommitDryRunReportAsync(BlastRadiusReport report)
    {
        if (report.SessionKey == "DEMO" || string.IsNullOrWhiteSpace(report.SessionKey) || !DatabaseSessionService.Instance.IsSessionOpen(report.SessionKey))
        {
            ImpactPreview.MarkCommitted("Demo preview committed (sample mode).");
            return;
        }

        if (report.IsNoLockEstimate)
        {
            var execRes = await Task.Run(() => DatabaseSessionService.Instance.ExecuteQueryAsync(report.Sql, report.SessionKey));
            if (execRes.Success)
            {
                await Task.Run(() => DatabaseStorageService.Instance.SaveQueryHistoryAsync(
                    report.Sql, execRes.ExecutionTime, execRes.RowCount, "Success", report.DatabaseName));
                _ = Sidebar.RefreshHistoryAsync();
                ImpactPreview.MarkCommitted($"Executed mutation directly ({execRes.Message})");
                if (!string.IsNullOrWhiteSpace(report.TargetTable) &&
                    string.Equals(SampleQueryResult.CurrentTableName, report.TargetTable, StringComparison.OrdinalIgnoreCase))
                {
                    await RefreshQueryResultAsync();
                }
            }
            else
            {
                ImpactPreview.DetailsMessage = $"Execution failed: {execRes.Message}";
            }
            return;
        }

        var (ok, msg) = await Task.Run(() => DatabaseSessionService.Instance.CommitDryRunTransactionAsync(report.SessionKey));
        HasPendingDryRun = DatabaseSessionService.Instance.HasPendingDryRunTransaction(report.SessionKey);
        if (ok)
        {
            await Task.Run(() => DatabaseStorageService.Instance.SaveQueryHistoryAsync(
                report.Sql, report.ExecutionTime, report.ImpactedTables.FirstOrDefault()?.AffectedRowCount ?? 0, "Committed (Dry Run)", report.DatabaseName));
            _ = Sidebar.RefreshHistoryAsync();
            ImpactPreview.MarkCommitted(msg);
            if (!string.IsNullOrWhiteSpace(report.TargetTable) &&
                string.Equals(SampleQueryResult.CurrentTableName, report.TargetTable, StringComparison.OrdinalIgnoreCase))
            {
                await RefreshQueryResultAsync();
            }
        }
        else
        {
            ImpactPreview.MarkRolledBack(msg);
        }
    }

    private async Task RollbackDryRunReportAsync(BlastRadiusReport? report)
    {
        if (report != null && report.IsPendingTransaction &&
            !string.IsNullOrWhiteSpace(report.SessionKey) && report.SessionKey != "DEMO")
        {
            var (_, msg) = await Task.Run(() => DatabaseSessionService.Instance.RollbackDryRunTransactionAsync(report.SessionKey));
            HasPendingDryRun = DatabaseSessionService.Instance.HasPendingDryRunTransaction(report.SessionKey);
            ImpactPreview.MarkRolledBack(msg);
        }
        else
        {
            ImpactPreview.MarkRolledBack("Dry Run preview dismissed — 0 changes persisted.");
        }
    }

    public async Task NavigateToForeignKeyTableAsync(string targetTable, string targetColumn, string? cellValue, string? sourceColumn)
    {
        if (string.IsNullOrWhiteSpace(cellValue) || cellValue.Equals("NULL", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SampleQueryResult.IsLoading = true;
        SampleQueryResult.LoadingMessage = $"Loading {targetTable}...";
        StartQueryLoadingTimer();
        ShowQueryResultFooter();

        try
        {
            string sourceDesc = $"Navigated via [{sourceColumn ?? "FK"} -> {targetTable}.{targetColumn} = {cellValue}]";
            SampleQueryResult.PushNavigationState(sourceDesc);
            if (!string.IsNullOrEmpty(SampleQueryResult.SearchFilter))
            {
                SampleQueryResult.SearchFilter = string.Empty;
            }

            string? activeKey = ResolveActiveSessionKey();
            bool isConnected = !string.IsNullOrEmpty(activeKey) && DatabaseSessionService.Instance.IsSessionOpen(activeKey);
            DatabaseType dbType = SelectedTargetDatabase?.DatabaseType
                ?? DatabaseSessionService.Instance.ActiveSession?.DatabaseType
                ?? DatabaseType.MSSQL;

            string quotedTable = QueryResultTableViewModel.FormatIdentifier(targetTable, dbType);
            string quotedColumn = QueryResultTableViewModel.FormatIdentifier(targetColumn, dbType);
            string formattedValue = EditCellModalViewModel.FormatLiteralOrNumber(cellValue, dbType);
            string whereClause = $"WHERE {quotedColumn} = {formattedValue}";

            string query = dbType == DatabaseType.MSSQL
                ? $"SELECT TOP 100 * FROM {quotedTable} {whereClause};"
                : $"SELECT * FROM {quotedTable} {whereClause} LIMIT 100;";

            if (Editor.SelectedTab != null)
            {
                Editor.SelectedTab.Text = query;
            }
            else
            {
                Editor.AddTab();
                if (Editor.SelectedTab != null) Editor.SelectedTab.Text = query;
            }

            if (isConnected)
            {
                SampleQueryResult.IsConnectedToDatabase = true;
                SampleQueryResult.CurrentDatabaseType = dbType;
                var bgFk = await Task.Run(async () =>
                {
                    var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(query, activeKey).ConfigureAwait(false);
                    TableSchemaDetail? schema = null;
                    if (res.Success && res.ColumnNames.Count > 0)
                    {
                        try
                        {
                            schema = await DatabaseMetadataService.Instance
                                .GetTableSchemaAsync(targetTable, activeKey)
                                .ConfigureAwait(false);
                        }
                        catch { }
                    }
                    return (Result: res, Schema: schema);
                });

                var result = bgFk.Result;
                if (result.Success && result.ColumnNames.Count > 0)
                {
                    SampleQueryResult.CurrentTableName = targetTable;
                    SampleQueryResult.ClearMetadata();
                    SampleQueryResult.PrepareTableSchema(bgFk.Schema);
                    SampleQueryResult.SetResults(result.ColumnNames, result.Rows, result.ExecutionTime);
                    SampleQueryResult.LastExecutedQuery = query;
                    SampleQueryResult.LastQueryMessage = result.Rows.Count == 0
                        ? $"Navigated to {targetTable} via FK [{sourceColumn} -> {targetTable}.{targetColumn}] — No matching records found (0 rows)"
                        : $"Navigated to {targetTable} via FK [{sourceColumn} -> {targetTable}.{targetColumn}] ({result.Rows.Count} rows)";
                    SampleQueryResult.HasLastQueryMessage = true;
                    ShowQueryResultFooter();
                    return;
                }

                SampleQueryResult.CurrentTableName = string.Empty;
                SampleQueryResult.ClearMetadata();
                SampleQueryResult.SetResults(
                    new List<string> { "Error", "TargetTable" },
                    new List<QueryResultRow>
                    {
                        new QueryResultRow
                        {
                            RowIndex = 1,
                            ["Error"] = result.Message,
                            ["TargetTable"] = targetTable
                        }
                    },
                    result.ExecutionTime);
                SampleQueryResult.LastQueryMessage = $"FK navigation failed: {result.Message}";
                SampleQueryResult.HasLastQueryMessage = true;
                ShowQueryResultFooter();
                return;
            }

            // Disconnected / demo mode only
            SampleQueryResult.IsConnectedToDatabase = false;
            SampleQueryResult.LoadSampleReferencedTable(targetTable, targetColumn, cellValue);
            SampleQueryResult.LastExecutedQuery = query;
            string matchedInfo = SampleQueryResult.SelectedRow != null ? $" (User: {SampleQueryResult.SelectedRow.Name})" : "";
            SampleQueryResult.LastQueryMessage = $"Navigated to {targetTable} via FK [{sourceColumn} -> {targetTable}]{matchedInfo} ({SampleQueryResult.TotalRows} rows)";
            SampleQueryResult.HasLastQueryMessage = true;
            ShowQueryResultFooter();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainViewModel] NavigateToForeignKeyTableAsync error: {ex.Message}");
            SampleQueryResult.LastQueryMessage = $"FK navigation error: {ex.Message}";
            SampleQueryResult.HasLastQueryMessage = true;
        }
        finally
        {
            StopQueryLoadingTimer();
            SampleQueryResult.IsLoading = false;
        }
    }

    public async Task RefreshQueryResultAsync()
    {
        SampleQueryResult.IsLoading = true;
        SampleQueryResult.LoadingMessage = "Refreshing table data...";
        StartQueryLoadingTimer();
        ShowQueryResultFooter();

        try
        {
            string? activeKey = ResolveActiveSessionKey();
            if (string.IsNullOrEmpty(activeKey) || SelectedTargetDatabase == null || !DatabaseSessionService.Instance.IsSessionOpen(activeKey))
            {
                SampleQueryResult.IsConnectedToDatabase = false;
                SampleQueryResult.ResetToSampleData();
                return;
            }

            SampleQueryResult.IsConnectedToDatabase = true;
            string? queryToRun = null;
            if (!string.IsNullOrWhiteSpace(SampleQueryResult.LastExecutedQuery) &&
                SampleQueryResult.LastExecutedQuery.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                queryToRun = SampleQueryResult.LastExecutedQuery;
            }
            else if (!string.IsNullOrWhiteSpace(SampleQueryResult.CurrentTableName))
            {
                string quotedTable = QueryResultTableViewModel.FormatIdentifier(SampleQueryResult.CurrentTableName, SampleQueryResult.CurrentDatabaseType);
                queryToRun = SampleQueryResult.CurrentDatabaseType == DatabaseType.MSSQL
                    ? $"SELECT TOP 100 * FROM {quotedTable};"
                    : $"SELECT * FROM {quotedTable} LIMIT 100;";
            }
            else if (!string.IsNullOrWhiteSpace(Editor.SelectedTab?.Text) &&
                     Editor.SelectedTab.Text.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                queryToRun = Editor.SelectedTab.Text;
            }
            else
            {
                string? firstTable = DatabaseSessionService.Instance.GetActiveCachedTables().FirstOrDefault()?.FullName;
                if (!string.IsNullOrWhiteSpace(firstTable))
                {
                    string quotedFirst = QueryResultTableViewModel.FormatIdentifier(firstTable, SampleQueryResult.CurrentDatabaseType);
                    queryToRun = SampleQueryResult.CurrentDatabaseType == DatabaseType.MSSQL
                        ? $"SELECT TOP 100 * FROM {quotedFirst};"
                        : $"SELECT * FROM {quotedFirst} LIMIT 100;";
                }
            }

            if (string.IsNullOrWhiteSpace(queryToRun))
            {
                SampleQueryResult.LastQueryMessage = "No active query or table selected to refresh.";
                SampleQueryResult.HasLastQueryMessage = true;
                return;
            }

            string capturedQuery = queryToRun;
            string currentTableFallback = SampleQueryResult.CurrentTableName;
            var bgRef = await Task.Run(async () =>
            {
                var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(capturedQuery, activeKey).ConfigureAwait(false);
                string? tbl = res.Success && res.ColumnNames.Count > 0
                    ? (ExtractTableNameFromQuery(capturedQuery) ?? (string.IsNullOrWhiteSpace(currentTableFallback) ? null : currentTableFallback))
                    : null;
                TableSchemaDetail? schema = null;
                if (!string.IsNullOrWhiteSpace(tbl))
                {
                    try
                    {
                        schema = await DatabaseMetadataService.Instance
                            .GetTableSchemaAsync(tbl, activeKey)
                            .ConfigureAwait(false);
                    }
                    catch { }
                }
                return (Result: res, InferredTable: tbl, Schema: schema);
            });

            var result = bgRef.Result;
            if (result.Success && result.ColumnNames.Count > 0)
            {
                SampleQueryResult.CurrentTableName = bgRef.InferredTable ?? string.Empty;
                SampleQueryResult.ClearMetadata();
                if (bgRef.Schema != null)
                {
                    SampleQueryResult.PrepareTableSchema(bgRef.Schema);
                }
                SampleQueryResult.SetResults(result.ColumnNames, result.Rows, result.ExecutionTime);
                SampleQueryResult.LastExecutedQuery = queryToRun;
                SampleQueryResult.LastQueryMessage = $"Table refreshed ({result.Rows.Count} rows) · {result.ExecutionTime}";
                SampleQueryResult.HasLastQueryMessage = true;
            }
            else if (!result.Success)
            {
                SampleQueryResult.LastQueryMessage = $"Refresh failed: {result.Message}";
                SampleQueryResult.HasLastQueryMessage = true;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainViewModel] RefreshQueryResultAsync error: {ex.Message}");
            SampleQueryResult.LastQueryMessage = $"Refresh error: {ex.Message}";
            SampleQueryResult.HasLastQueryMessage = true;
        }
        finally
        {
            StopQueryLoadingTimer();
            SampleQueryResult.IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task SaveQuery()
    {
        if (Editor.SelectedTab == null) return;
        await OpenSaveQueryModalAsync(sqlOverride: null, titleOverride: null, preselectedFolderName: null);
    }

    public async Task OpenCreateFolderModalAsync(WorkspaceFolderKind kind, Action<string, string>? onCreated = null)
    {
        string defaultParent = await DatabaseStorageService.Instance.GetLastFolderParentPathAsync(kind);
        CreateFolderModal.Open(kind, defaultParent, onCreated);
    }

    public async Task<(bool Success, string ErrorMessage)> CreateWorkspaceFolderAsync(
        WorkspaceFolderKind kind,
        string folderName,
        string existingDirectoryPath,
        bool importExistingSqlFiles)
    {
        if (string.IsNullOrWhiteSpace(existingDirectoryPath))
        {
            return (false, "Please select an existing folder.");
        }

        string normalizedPath;
        try
        {
            normalizedPath = System.IO.Path.GetFullPath(existingDirectoryPath.Trim());
        }
        catch (Exception ex)
        {
            return (false, $"Invalid folder path: {ex.Message}");
        }

        if (!System.IO.Directory.Exists(normalizedPath))
        {
            return (false, "The selected folder does not exist. Please choose an existing folder.");
        }

        string trimmedName = !string.IsNullOrWhiteSpace(folderName)
            ? folderName.Trim()
            : WorkspaceFolderFileService.GetFolderDisplayName(normalizedPath);
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return (false, "Could not determine a name from the selected folder path.");
        }

        if (kind == WorkspaceFolderKind.SavedQueries)
        {
            var existingFolders = await DatabaseStorageService.Instance.GetSavedQueryFoldersAsync();
            if (existingFolders.Any(f =>
                string.Equals(f.Name, trimmedName, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(f.DirectoryPath) &&
                 string.Equals(SafeFullPath(f.DirectoryPath), normalizedPath, StringComparison.OrdinalIgnoreCase))))
            {
                return (false, $"The query folder '{trimmedName}' is already added.");
            }
        }
        else
        {
            var existingFolders = await DatabaseStorageService.Instance.GetConnectionFoldersAsync();
            if (existingFolders.Any(f =>
                string.Equals(f.Name, trimmedName, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(f.DirectoryPath) &&
                 string.Equals(SafeFullPath(f.DirectoryPath), normalizedPath, StringComparison.OrdinalIgnoreCase))))
            {
                return (false, $"The database folder '{trimmedName}' is already added.");
            }
        }

        string parentToRemember = System.IO.Path.GetDirectoryName(normalizedPath) ?? normalizedPath;
        await DatabaseStorageService.Instance.SaveLastFolderParentPathAsync(kind, parentToRemember);

        if (kind == WorkspaceFolderKind.SavedQueries)
        {
            await DatabaseStorageService.Instance.SaveQueryFolderAsync(trimmedName, normalizedPath);

            if (importExistingSqlFiles)
            {
                var existingQueries = await DatabaseStorageService.Instance.GetSavedQueriesAsync();
                var knownPaths = existingQueries
                    .Where(q => !string.IsNullOrWhiteSpace(q.FilePath))
                    .Select(q => q.FilePath)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var discovered in WorkspaceFolderFileService.DiscoverSqlFilesInDirectory(normalizedPath))
                {
                    if (knownPaths.Contains(discovered.FilePath)) continue;
                    await DatabaseStorageService.Instance.SaveOrUpdateSavedQueryAsync(new SavedQueryRecord
                    {
                        Title = discovered.Title,
                        QueryText = discovered.SqlContent,
                        FolderName = trimmedName,
                        FilePath = discovered.FilePath,
                        IsPinned = false
                    });
                }
            }

            await Sidebar.RefreshSavedQueriesAsync();
        }
        else
        {
            await DatabaseStorageService.Instance.CreateConnectionFolderAsync(trimmedName, normalizedPath);
            await Sidebar.RefreshAsync();
        }

        return (true, string.Empty);
    }

    private static string SafeFullPath(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    public async Task OpenSaveQueryModalAsync(
        string? sqlOverride = null,
        string? titleOverride = null,
        string? preselectedFolderName = null)
    {
        bool isForTab = sqlOverride == null;
        var activeTab = Editor.SelectedTab;
        string sql = sqlOverride ?? activeTab?.Text ?? string.Empty;
        string suggestedTitle = !string.IsNullOrWhiteSpace(titleOverride)
            ? titleOverride
            : (!string.IsNullOrWhiteSpace(activeTab?.Title) ? activeTab.Title : "query");

        var folders = await DatabaseStorageService.Instance.GetSavedQueryFoldersAsync();
        string defaultDir = await DatabaseStorageService.Instance.GetLastFolderParentPathAsync(WorkspaceFolderKind.SavedQueries);

        string? folderToSelect = preselectedFolderName;
        if (string.IsNullOrWhiteSpace(folderToSelect) && isForTab && !string.IsNullOrWhiteSpace(activeTab?.FolderName))
        {
            folderToSelect = activeTab.FolderName;
        }

        string? existingFilePath = isForTab ? activeTab?.FilePath : null;
        int? existingId = isForTab ? activeTab?.SavedQueryId : null;

        SaveQueryModal.Open(
            sqlContent: sql,
            suggestedFileName: suggestedTitle,
            folders: folders,
            defaultDirectory: defaultDir,
            preselectedFolderName: folderToSelect,
            existingFilePath: existingFilePath,
            existingSavedQueryId: existingId,
            isPinned: false,
            isForActiveEditorTab: isForTab);
    }

    public async Task<(bool Success, string ErrorMessage)> SaveQueryToDiskAndStorageAsync(SaveQueryRequest request)
    {
        var writeResult = await WorkspaceFolderFileService.WriteQueryFileAsync(
            request.DirectoryPath,
            request.FileName,
            request.SqlContent);
        if (!writeResult.Success)
        {
            return (false, writeResult.ErrorMessage);
        }

        string writtenPath = writeResult.FilePath;
        string fileNameWithExt = System.IO.Path.GetFileName(writtenPath);
        string displayTitle = WorkspaceFolderFileService.StripSqlExtension(fileNameWithExt);
        string folderName = request.FolderName?.Trim() ?? string.Empty;

        if (!string.IsNullOrEmpty(folderName))
        {
            var existingFolders = await DatabaseStorageService.Instance.GetSavedQueryFoldersAsync();
            var match = existingFolders.FirstOrDefault(f => string.Equals(f.Name, folderName, StringComparison.OrdinalIgnoreCase));
            if (match == null || string.IsNullOrWhiteSpace(match.DirectoryPath))
            {
                await DatabaseStorageService.Instance.SaveQueryFolderAsync(folderName, request.DirectoryPath);
            }
        }
        else
        {
            await DatabaseStorageService.Instance.SaveLastFolderParentPathAsync(WorkspaceFolderKind.SavedQueries, request.DirectoryPath);
        }

        var record = new SavedQueryRecord
        {
            Id = request.SavedQueryId ?? 0,
            Title = displayTitle,
            QueryText = request.SqlContent,
            FolderName = folderName,
            FilePath = writtenPath,
            IsPinned = request.IsPinned
        };

        int savedId = await DatabaseStorageService.Instance.SaveOrUpdateSavedQueryAsync(record);

        if (request.IsForActiveEditorTab && Editor.SelectedTab != null)
        {
            Editor.SelectedTab.Title = fileNameWithExt;
            Editor.SelectedTab.FilePath = writtenPath;
            Editor.SelectedTab.SavedQueryId = savedId > 0 ? savedId : request.SavedQueryId;
            Editor.SelectedTab.FolderName = folderName;
        }

        string dbName = SelectedTargetDatabase?.FullDisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;
        await DatabaseStorageService.Instance.SaveQueryHistoryAsync(
            request.SqlContent, "0 ms", 0, "Saved", dbName);

        await Sidebar.RefreshSavedQueriesAsync();
        await Sidebar.RefreshHistoryAsync();

        SampleQueryResult.LastQueryMessage = $"Saved query to {writtenPath}";
        SampleQueryResult.HasLastQueryMessage = true;

        return (true, string.Empty);
    }

    [RelayCommand]
    public void Disconnect()
    {
        string target = SelectedTargetDatabase?.DisplayName ?? DatabaseSessionService.Instance.TargetDisplayName;
        ConfirmModal.Show(
            title: "Disconnect Database",
            message: $"Are you sure you want to disconnect from {target}? Active queries in tabs will remain preserved.",
            targetName: target,
            isDestructive: true,
            confirmText: "Disconnect",
            onConfirmed: async () =>
            {
                if (SelectedTargetDatabase != null)
                {
                    await DatabaseSessionService.Instance.DisconnectAsync(SelectedTargetDatabase.Key);
                }
                else
                {
                    await DatabaseSessionService.Instance.DisconnectAsync();
                }

                await RefreshAvailableDatabasesAsync();
                SelectedTargetDatabase = null;
                SampleQueryResult.TargetDatabaseName = "(No Connection)";
                SampleQueryResult.IsConnectedToDatabase = HasActiveDatabaseConnection();
                Navbar.UpdateConnectionStatus();
                await Sidebar.RefreshAsync();
            });
    }

    [RelayCommand]
    public void ToggleSidebar()
    {
        Sidebar.IsVisible = !Sidebar.IsVisible;
    }

    [RelayCommand]
    public void ShowSidebar()
    {
        Sidebar.IsVisible = true;
    }

    [RelayCommand]
    public void CloseSidebar()
    {
        Sidebar.IsVisible = false;
    }

    [RelayCommand]
    public void ToggleFooter()
    {
        Footer.IsVisible = !Footer.IsVisible;
        if (Footer.IsVisible && Footer.Tabs.Count == 0)
        {
            ResetFooterTabs();
        }
    }

    [RelayCommand]
    public void ToggleFooterMaximized()
    {
        Footer.ToggleMaximizeCommand.Execute(null);
    }

    [RelayCommand]
    public void ToggleTerminal()
    {
        if (!Footer.IsVisible)
        {
            Footer.IsVisible = true;

            if (!Footer.Tabs.Contains("Terminal"))
            {
                Footer.Tabs.Add("Terminal");
            }
            Footer.SelectedTab = "Terminal";
            if (Terminal.Sessions.Count == 0)
            {
                Terminal.NewSession();
            }
        }
        else if (Footer.SelectedTab == "Terminal")
        {
            Footer.IsVisible = false;
        }
        else
        {
            if (!Footer.Tabs.Contains("Terminal"))
            {
                Footer.Tabs.Add("Terminal");
            }
            Footer.SelectedTab = "Terminal";
            if (Terminal.Sessions.Count == 0)
            {
                Terminal.NewSession();
            }
        }
    }

    [RelayCommand]
    public void RunSelectionInTerminal(string? queryText = null)
    {
        var textToSend = queryText;
        if (string.IsNullOrWhiteSpace(textToSend))
        {
            textToSend = Editor.SelectedTab?.Text;
        }
        if (string.IsNullOrWhiteSpace(textToSend)) return;

        Footer.IsVisible = true;

        if (!Footer.Tabs.Contains("Terminal"))
        {
            Footer.Tabs.Add("Terminal");
        }
        Footer.SelectedTab = "Terminal";

        Terminal.SendTextToActiveTerminal(textToSend);
    }

    [RelayCommand]
    public void LaunchCliInTerminal(Quell.Services.DatabaseProviders.DatabaseConnectionConfig? config = null)
    {
        Footer.IsVisible = true;

        if (!Footer.Tabs.Contains("Terminal"))
        {
            Footer.Tabs.Add("Terminal");
        }
        Footer.SelectedTab = "Terminal";
        Terminal.LaunchDatabaseCli(config ?? Quell.Services.DatabaseProviders.DatabaseSessionService.Instance.ActiveConfig);
    }

    [RelayCommand]
    public void ShowFooter()
    {
        Footer.IsVisible = true;
    }

    [RelayCommand]
    public void ShowQueryResultFooter()
    {
        Footer.IsVisible = true;
        if (!Footer.Tabs.Contains("Results"))
        {
            Footer.Tabs.Insert(0, "Results");
        }
        Footer.SelectedTab = "Results";
    }

    [RelayCommand]
    public void ShowSchemaPropertiesFooter()
    {
        Footer.IsVisible = true;
        if (!Footer.Tabs.Contains("Schema"))
        {
            int idx = Footer.Tabs.IndexOf("Results");
            Footer.Tabs.Insert(idx >= 0 ? idx + 1 : 0, "Schema");
        }
        Footer.SelectedTab = "Schema";
    }

    [RelayCommand]
    public void ShowImpactPreviewFooter()
    {
        Footer.IsVisible = true;
        if (!Footer.Tabs.Contains("Impact"))
        {
            int idx = Footer.Tabs.IndexOf("Results");
            Footer.Tabs.Insert(idx >= 0 ? idx + 1 : 0, "Impact");
        }
        Footer.SelectedTab = "Impact";
    }

    [RelayCommand]
    public void RestoreFooterTab(string tabName)
    {
        Footer.IsVisible = true;

        if (!Footer.Tabs.Contains(tabName))
        {
            Footer.Tabs.Add(tabName);
        }
        Footer.SelectedTab = tabName;
    }

    [RelayCommand]
    public void RestoreSidebarTab(string tabName)
    {
        Sidebar.IsVisible = true;
        if (!Sidebar.Tabs.Contains(tabName))
        {
            Sidebar.Tabs.Add(tabName);
        }
        Sidebar.SelectedTab = tabName;
    }

    [RelayCommand]
    public void ResetLayout()
    {
        // Restore Sidebar
        Sidebar.IsVisible = true;
        Sidebar.Tabs.Clear();
        Sidebar.Tabs.Add("Explorer");
        Sidebar.Tabs.Add("SavedQueries");
        Sidebar.Tabs.Add("History");
        Sidebar.Tabs.Add("Databases");
        Sidebar.SelectedTab = "Explorer";

        // Restore Footer
        Footer.IsVisible = true;

        ResetFooterTabs();

        // Restore Editor
        if (Editor.Tabs.Count == 0)
        {
            Editor.Tabs.Add(new EditorTabItem { Title = "Tab 1", IsActive = true });
        }
    }

    [RelayCommand]
    public void ResetFooterTabs()
    {
        Footer.Tabs.Clear();
        Footer.Tabs.Add("Results");
        Footer.Tabs.Add("Terminal");
        Footer.SelectedTab = "Results";
    }

    [RelayCommand]
    public void SwitchFooterTab()
    {
        Footer.SwitchTab();
    }

    internal static string? ExtractTableNameFromQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;

        string masked = SqlIntelliSenseContext.MaskCommentsAndStrings(query);
        const string identifierPart = @"(?:\[[^\]]+\]|""[^""]+""|`[^`]+`|[\w]+)";
        string pattern = $@"\b(?:FROM|UPDATE|INSERT\s+INTO)\s+({identifierPart}(?:\s*\.\s*{identifierPart})*)";

        var match = System.Text.RegularExpressions.Regex.Match(
            masked,
            pattern,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        if (match.Success)
        {
            var group = match.Groups[1];
            // Slice from original query so bracketed/quoted identifiers with spaces retain exact characters
            string extracted = query.Substring(group.Index, group.Length).Trim().TrimEnd(';');
            return string.IsNullOrWhiteSpace(extracted) ? null : extracted;
        }
        return null;
    }

    #region Database Management, Backup, Export &amp; Diagram Commands

    public void PopulateExportModalTables(string? defaultTable = null)
    {
        var tables = new List<string>();
        var cached = DatabaseSessionService.Instance.GetActiveCachedTables();
        foreach (var t in cached)
        {
            tables.Add(t.FullName);
        }

        var activeDb = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);
        if (tables.Count == 0 && activeDb != null)
        {
            foreach (var t in activeDb.AllTableNodes)
            {
                tables.Add(t.FullName);
            }
        }

        if (tables.Count == 0 && !HasActiveDatabaseConnection())
        {
            tables.AddRange(DemoDataProvider.GetSampleTableNames());
        }

        string? selected = defaultTable ?? Sidebar.SelectedTable?.FullName ?? SampleQueryResult.CurrentTableName;
        ExportModal.SetAvailableTables(tables, selected);
    }

    [RelayCommand]
    public void OpenExportTableModal()
    {
        PopulateExportModalTables();
        ExportModal.ExportSource = "Specific Database Table";
        ExportModal.Open();
    }

    [RelayCommand]
    public void OpenExportResultsModal()
    {
        PopulateExportModalTables();
        ExportModal.ExportSource = SampleQueryResult.Rows.Count > 0
            ? "Active Query Results"
            : "Specific Database Table";
        ExportModal.Open();
    }

    [RelayCommand]
    public void QuickExportExcel()
    {
        PopulateExportModalTables();
        ExportModal.SelectedFormat = "Excel Spreadsheet (*.xlsx)";
        ExportModal.ExportSource = "Specific Database Table";
        ExportModal.Open();
    }

    private void PopulateImportModalTables(string? defaultTable = null)
    {
        var tables = new List<string>();
        var cached = DatabaseSessionService.Instance.GetActiveCachedTables();
        foreach (var t in cached)
        {
            tables.Add(t.FullName);
        }

        var activeDb = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);
        if (tables.Count == 0 && activeDb != null)
        {
            foreach (var t in activeDb.AllTableNodes)
            {
                tables.Add(t.FullName);
            }
        }

        if (tables.Count == 0 && !HasActiveDatabaseConnection())
        {
            tables.AddRange(DemoDataProvider.GetSampleTableNames());
        }

        if (!string.IsNullOrWhiteSpace(defaultTable) && !tables.Contains(defaultTable))
        {
            tables.Insert(0, defaultTable);
        }

        string? selected = defaultTable ?? Sidebar.SelectedTable?.FullName ?? SampleQueryResult.CurrentTableName;
        ImportModal.TargetDatabaseName = activeDb?.DatabaseName ?? SelectedTargetDatabase?.DisplayName ?? "Active Database";
        ImportModal.SetAvailableTables(tables, selected);
    }

    [RelayCommand]
    public void OpenImportModal()
    {
        PopulateImportModalTables();
        ImportModal.Open();
    }

    [RelayCommand]
    public void OpenImportModalForTable(string? tableName)
    {
        PopulateImportModalTables(tableName);
        ImportModal.Open();
    }

    [RelayCommand]
    public async Task DownloadTableTemplate()
    {
        await DownloadTemplateForTable(ImportModal.SelectedTable ?? Sidebar.SelectedTable?.FullName ?? SampleQueryResult.CurrentTableName);
    }

    [RelayCommand]
    public async Task DownloadTemplateForTable(string? tableName)
    {
        bool isConnected = HasActiveDatabaseConnection();
        string? sessionKey = ResolveActiveSessionKey();

        if (string.IsNullOrWhiteSpace(tableName))
        {
            var activeDb = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);
            tableName = activeDb?.AllTableNodes.FirstOrDefault(t => t.IsActive)?.Table.FullName 
                ?? Sidebar.SelectedTable?.FullName 
                ?? SampleQueryResult.CurrentTableName;
        }

        if (string.IsNullOrWhiteSpace(tableName))
        {
            if (isConnected)
            {
                SampleQueryResult.LastQueryMessage = "No table selected to generate an Excel template.";
                SampleQueryResult.HasLastQueryMessage = true;
                return;
            }
            tableName = "Users";
        }

        try
        {
            var cols = isConnected
                ? await DatabaseSessionService.Instance.GetColumnsAsync(tableName, sessionKey)
                : new List<(string ColumnName, string DataType)>();
            var pks = isConnected
                ? await DatabaseSessionService.Instance.GetPrimaryKeyColumnsAsync(tableName, sessionKey)
                : new List<string>();

            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop)) desktop = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            string cleanName = tableName.Replace(".", "_").Replace("[", "").Replace("]", "").Replace("\"", "");
            string templatePath = System.IO.Path.Combine(desktop, $"{cleanName}_import_template.xlsx");

            var colTuples = cols.Select(c => (c.ColumnName, c.DataType, pks.Contains(c.ColumnName, StringComparer.OrdinalIgnoreCase))).ToList();
            if (colTuples.Count == 0)
            {
                if (isConnected)
                {
                    SampleQueryResult.LastQueryMessage = $"No columns found in database metadata for '{tableName}'.";
                    SampleQueryResult.HasLastQueryMessage = true;
                    return;
                }

                colTuples.AddRange(DemoDataProvider.GetSampleImportColumns().Select(c => (c.ColumnName, c.DataType, c.IsPrimaryKey)));
            }

            ExcelDataService.CreateExcelTemplate(templatePath, cleanName, colTuples);

            SampleQueryResult.LastQueryMessage = $"Excel Template saved to Desktop: '{System.IO.Path.GetFileName(templatePath)}'";
            SampleQueryResult.HasLastQueryMessage = true;
        }
        catch (Exception ex)
        {
            SampleQueryResult.LastQueryMessage = $"Failed to create template: {ex.Message}";
            SampleQueryResult.HasLastQueryMessage = true;
        }
    }

    [RelayCommand]
    public async Task BackupDatabase()
    {
        await ExecuteDatabaseBackupAsync();
    }

    [RelayCommand]
    public async Task RestoreDatabase()
    {
        await ExecuteDatabaseRestoreAsync();
    }

    [RelayCommand]
    public async Task OpenDiagramModal()
    {
        await OpenDiagramModalInternal(forceRefresh: false);
    }

    [RelayCommand]
    public async Task OpenUserManagementModal(string? sessionKey = null)
    {
        await UserManagementModal.OpenAsync(sessionKey ?? ResolveActiveSessionKey());
    }

    [RelayCommand]
    public async Task ForceRefreshDiagramModal()
    {
        await OpenDiagramModalInternal(forceRefresh: true);
    }

    public async Task OpenDiagramModal(bool forceRefresh)
    {
        await OpenDiagramModalInternal(forceRefresh);
    }

    private async Task OpenDiagramModalInternal(bool forceRefresh)
    {
        bool isConnected = HasActiveDatabaseConnection();
        string? sessionKey = ResolveActiveSessionKey();
        var activeSession = DatabaseSessionService.Instance.ActiveSession;
        string dbKey = activeSession?.Key ?? SelectedTargetDatabase?.Key ?? activeSession?.DisplayName ?? SelectedTargetDatabase?.DisplayName ?? "Default";
        string dbName = activeSession?.DisplayName ?? SelectedTargetDatabase?.DisplayName ?? "Quell Studio DB";
        DatabaseType dbType = activeSession?.DatabaseType ?? SelectedTargetDatabase?.DatabaseType ?? DatabaseType.SQLite;

        // 1. Check in-memory cache if not forcing refresh
        if (!forceRefresh && DiagramCacheService.Instance.TryGet(dbKey, out var cachedData) && cachedData != null)
        {
            var cachedTables = DatabaseSessionService.Instance.GetActiveCachedTables();
            var activeDb = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);
            if (cachedTables.Count == 0 && activeDb != null)
            {
                cachedTables = activeDb.AllTableNodes.Select(t => t.Table).ToList();
            }

            // Check if schema changed (e.g. new table added, dropped, or moved across schemas)
            bool schemaChanged = cachedTables.Count > 0 &&
                DiagramCacheService.Instance.IsStale(dbKey, cachedTables.Select(t => t.FullName));

            if (!schemaChanged)
            {
                DiagramModal.LoadFromCache(cachedData.Tables.Select(t => t.Clone()), dbName, dbType, dbKey, cachedData.CachedAt);
                DiagramModal.StatusMessage = $"Loaded instantly from cache ({cachedData.TableCount} tables)";
                DiagramModal.HasStatusMessage = true;
                DiagramModal.Open();
                return;
            }
        }

        // 2. Cache miss, schema changed, or forced reload:
        DiagramModal.DatabaseTitle = dbName;
        DiagramModal.DatabaseType = dbType;
        DiagramModal.DatabaseKey = dbKey;
        DiagramModal.IsLoading = true;
        DiagramModal.LoadingMessage = forceRefresh ? "Re-analyzing database schema & refreshing cache..." : "Discovering database tables and relationships...";
        DiagramModal.LoadingDetailText = "Querying schema information...";
        DiagramModal.LoadingProgress = 0.0;
        DiagramModal.AllTables.Clear();
        DiagramModal.FilteredTables.Clear();
        DiagramModal.Open();

        await Task.Delay(150);

        try
        {
            if (!isConnected)
            {
                var sampleTables = DemoDataProvider.GetSampleDiagramTables();
                DiagramModal.LoadTables(sampleTables, dbName, dbType, dbKey);
                DiagramCacheService.Instance.Store(dbKey, dbName, dbType, sampleTables);
                return;
            }

            var cachedTables = forceRefresh
                ? await DatabaseMetadataService.Instance.GetTablesAsync(sessionKey, forceRefresh: true)
                : DatabaseSessionService.Instance.GetActiveCachedTables();
            if (cachedTables.Count == 0)
            {
                cachedTables = await DatabaseMetadataService.Instance.GetTablesAsync(sessionKey, forceRefresh: forceRefresh);
            }
            var activeDb = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);
            if (cachedTables.Count == 0 && activeDb != null)
            {
                cachedTables = activeDb.AllTableNodes.Select(t => t.Table).ToList();
            }

            if (cachedTables.Count == 0)
            {
                var emptyTables = new List<DiagramTableItem>();
                DiagramModal.LoadTables(emptyTables, dbName, dbType, dbKey);
                DiagramModal.StatusMessage = "No user tables found in database.";
                DiagramModal.HasStatusMessage = true;
                return;
            }

            var tables = new System.Collections.Concurrent.ConcurrentBag<DiagramTableItem>();
            int total = cachedTables.Count;
            int processed = 0;

            using var semaphore = new System.Threading.SemaphoreSlim(4);
            var tasks = cachedTables.Select(async t =>
            {
                await semaphore.WaitAsync();
                try
                {
                    var schema = await DatabaseMetadataService.Instance
                        .GetTableSchemaAsync(t.FullName, sessionKey, forceRefresh: forceRefresh)
                        .ConfigureAwait(false);

                    var item = new DiagramTableItem
                    {
                        TableName = t.TableName,
                        Schema = t.SchemaName,
                        DatabaseType = dbType
                    };

                    if (schema != null)
                    {
                        foreach (var c in schema.Columns)
                        {
                            item.Columns.Add(new DiagramColumnItem
                            {
                                ColumnName = c.Name,
                                DataType = c.FormattedDataType,
                                IsPrimaryKey = c.IsPrimaryKey,
                                IsForeignKey = c.IsForeignKey,
                                ReferencedTable = c.ForeignKey?.TargetTable,
                                ReferencedColumn = c.ForeignKey?.TargetColumn,
                                DeleteRule = c.ForeignKey?.DeleteRule ?? ForeignKeyReferentialAction.NoAction,
                                UpdateRule = c.ForeignKey?.UpdateRule ?? ForeignKeyReferentialAction.NoAction
                            });

                            if (c.ForeignKey != null)
                            {
                                item.OutgoingRelations.Add($"{item.TableName}.{c.Name} -> {c.ForeignKey.TargetTable}.{c.ForeignKey.TargetColumn}");
                            }
                        }
                    }

                    tables.Add(item);

                    int current = System.Threading.Interlocked.Increment(ref processed);
                    double progress = (double)current / total * 100.0;

                    void UpdateProgress()
                    {
                        DiagramModal.LoadingMessage = $"Analyzing schema: {t.TableName} ({current} of {total})";
                        DiagramModal.LoadingDetailText = $"Loaded {item.Columns.Count} columns for {t.TableName}";
                        DiagramModal.LoadingProgress = progress;
                    }

                    if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                    {
                        UpdateProgress();
                    }
                    else
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(UpdateProgress);
                    }
                }
                finally
                {
                    semaphore.Release();
                }
            });

            await Task.WhenAll(tasks);

            var sortedTables = tables.OrderBy(t => t.TableName).ToList();
            DiagramModal.LoadTables(sortedTables, dbName, dbType, dbKey);
            DiagramCacheService.Instance.Store(dbKey, dbName, dbType, sortedTables);
            DiagramModal.StatusMessage = sortedTables.Count == 0
                ? "No user tables found in database."
                : $"Diagram generated & cached ({sortedTables.Count} tables)";
            DiagramModal.HasStatusMessage = true;
        }
        catch (Exception ex)
        {
            DiagramModal.StatusMessage = $"Schema analysis warning: {ex.Message}";
            DiagramModal.HasStatusMessage = true;
            if (!isConnected && DiagramModal.AllTables.Count == 0)
            {
                var samples = DemoDataProvider.GetSampleDiagramTables();
                DiagramModal.LoadTables(samples, dbName, dbType, dbKey);
                DiagramCacheService.Instance.Store(dbKey, dbName, dbType, samples);
            }
        }
        finally
        {
            DiagramModal.IsLoading = false;
        }
    }

    [RelayCommand]
    public void GenerateTableDdl()
    {
        string? target = Sidebar.SelectedTable?.FullName ?? SampleQueryResult.CurrentTableName;
        if (string.IsNullOrWhiteSpace(target))
        {
            if (HasActiveDatabaseConnection())
            {
                SampleQueryResult.LastQueryMessage = "No table selected to generate DDL.";
                SampleQueryResult.HasLastQueryMessage = true;
                return;
            }
            target = "Users";
        }
        GenerateTableDdlFor(target);
    }

    [RelayCommand]
    public async Task ShowTableProperties()
    {
        string? target = Sidebar.SelectedTable?.FullName ?? Sidebar.SelectedTable?.TableName;
        if (string.IsNullOrWhiteSpace(target))
        {
            var cached = DatabaseSessionService.Instance.GetActiveCachedTables();
            var activeDb = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);
            if (cached.Count == 0 && activeDb != null)
            {
                cached = activeDb.AllTableNodes.Select(t => t.Table).ToList();
            }
            target = cached.FirstOrDefault()?.FullName ?? SampleQueryResult.CurrentTableName;
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            if (HasActiveDatabaseConnection())
            {
                SampleSchema.TableName = string.Empty;
                SampleSchema.Columns.Clear();
                SampleQueryResult.LastQueryMessage = "No table selected to inspect properties.";
                SampleQueryResult.HasLastQueryMessage = true;
                ShowSchemaPropertiesFooter();
                return;
            }
            target = "Users";
        }

        await LoadTablePropertiesAsync(target);
        ShowSchemaPropertiesFooter();
    }

    [RelayCommand]
    public async Task OptimizeDatabase()
    {
        var activeSession = DatabaseSessionService.Instance.ActiveSession;
        var activeNode = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);

        string key = SelectedTargetDatabase?.Key ?? activeSession?.Key ?? activeNode?.ConnectionKey ?? string.Empty;
        DatabaseType dbType = SelectedTargetDatabase?.DatabaseType ?? activeSession?.DatabaseType ?? activeNode?.DatabaseType ?? DatabaseType.SQLite;
        string dbName = SelectedTargetDatabase?.DisplayName ?? activeSession?.DisplayName ?? activeNode?.DatabaseName ?? "Active Database";

        if (string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.ActiveSession == null)
        {
            SampleQueryResult.LastQueryMessage = "Please connect to a database before optimizing.";
            SampleQueryResult.HasLastQueryMessage = true;
            ShowQueryResultFooter();
            return;
        }

        if (string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.ActiveSession != null)
        {
            key = DatabaseSessionService.Instance.ActiveSession.Key;
            dbType = DatabaseSessionService.Instance.ActiveSession.DatabaseType;
        }

        string sql;
        if (dbType == DatabaseType.PostgreSQL || dbType == DatabaseType.SQLite)
        {
            sql = "VACUUM;";
        }
        else if (dbType == DatabaseType.MySQL)
        {
            var cached = DatabaseSessionService.Instance.GetActiveCachedTables();
            string? tableTarget = Sidebar.SelectedTable?.TableName ?? cached.FirstOrDefault()?.TableName ?? SampleQueryResult.CurrentTableName;
            if (string.IsNullOrWhiteSpace(tableTarget))
            {
                SampleQueryResult.LastQueryMessage = "No table selected or cached to optimize.";
                SampleQueryResult.HasLastQueryMessage = true;
                return;
            }
            sql = $"OPTIMIZE TABLE {QueryResultTableViewModel.FormatIdentifier(tableTarget, DatabaseType.MySQL)};";
        }
        else
        {
            sql = "CHECKPOINT;";
        }

        SampleQueryResult.LastQueryMessage = $"Executing {sql} on {dbName}...";
        SampleQueryResult.HasLastQueryMessage = true;
        ShowQueryResultFooter();

        var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(sql, key);
        if (res.Success)
        {
            SampleQueryResult.LastQueryMessage = $"Database optimization ({sql.Trim(';')}) completed successfully for '{dbName}' ({res.ExecutionTime})";
        }
        else
        {
            SampleQueryResult.LastQueryMessage = $"Optimization notice: {res.Message}";
        }
        SampleQueryResult.HasLastQueryMessage = true;
    }

    [RelayCommand]
    public async Task RefreshDatabaseSchema()
    {
        await Sidebar.RefreshAsync();
        string? dbKey = DatabaseSessionService.Instance.ActiveSession?.Key ?? SelectedTargetDatabase?.Key;
        if (!string.IsNullOrEmpty(dbKey))
        {
            DiagramCacheService.Instance.Invalidate(dbKey);
        }
        SampleQueryResult.LastQueryMessage = "Database schema & tables refreshed (Diagram cache invalidated)";
        SampleQueryResult.HasLastQueryMessage = true;
    }

    internal async Task<(bool Success, string Message, int RowCount)> ExecuteDataExportAsync(
        string source, string tableName, bool includeHeaders, string filePath)
    {
        try
        {
            List<string> columns = new();
            List<Dictionary<string, string>> rows = new();
            DatabaseType exportDbType = SampleQueryResult.CurrentDatabaseType;

            if (source.Contains("Table", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(tableName))
            {
                string key = SelectedTargetDatabase?.Key ?? DatabaseSessionService.Instance.ActiveSession?.Key ?? string.Empty;
                exportDbType = SelectedTargetDatabase?.DatabaseType
                    ?? DatabaseSessionService.Instance.ActiveSession?.DatabaseType
                    ?? exportDbType;
                string quotedQueryTable = QueryResultTableViewModel.FormatIdentifier(tableName, exportDbType);
                var res = await DatabaseSessionService.Instance.ExecuteQueryAsync($"SELECT * FROM {quotedQueryTable};", key);
                if (!res.Success)
                {
                    return (false, $"Failed to query table {tableName}: {res.Message}", 0);
                }
                columns = res.ColumnNames;
                foreach (var r in res.Rows)
                {
                    var dict = new Dictionary<string, string>();
                    foreach (var c in columns)
                    {
                        dict[c] = r[c];
                    }
                    rows.Add(dict);
                }
            }
            else
            {
                columns = SampleQueryResult.LastColumns?.ToList() ?? SampleQueryResult.Rows.FirstOrDefault()?.Values.Keys.ToList() ?? new List<string>();
                foreach (var r in SampleQueryResult.Rows)
                {
                    var dict = new Dictionary<string, string>();
                    foreach (var c in columns)
                    {
                        dict[c] = r[c];
                    }
                    rows.Add(dict);
                }
            }

            if (columns.Count == 0 && rows.Count == 0)
            {
                return (false, "No data available to export.", 0);
            }

            string dir = System.IO.Path.GetDirectoryName(filePath) ?? "";
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
            {
                System.IO.Directory.CreateDirectory(dir);
            }

            string ext = System.IO.Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".xlsx")
            {
                string sheetName = source.Contains("Table", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(tableName)
                    ? tableName.Trim('[', ']', '"', '`')
                    : (!string.IsNullOrWhiteSpace(SampleQueryResult.CurrentTableName)
                        ? SampleQueryResult.CurrentTableName.Trim('[', ']', '"', '`')
                        : "QueryResults");

                var rowValues = rows
                    .Select(row => columns.Select(col => row.GetValueOrDefault(col, string.Empty)).ToList())
                    .ToList();

                await Task.Run(() => ExcelDataService.CreateXlsx(filePath, sheetName, columns, rowValues, includeHeaders));
            }
            else if (ext == ".xml")
            {
                string excelContent = GenerateExcelXml(columns, rows, includeHeaders);
                await System.IO.File.WriteAllTextAsync(filePath, excelContent, System.Text.Encoding.UTF8);
            }
            else if (ext == ".json")
            {
                var jsonOptions = new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                string jsonContent = System.Text.Json.JsonSerializer.Serialize(rows, jsonOptions);
                await System.IO.File.WriteAllTextAsync(filePath, jsonContent, System.Text.Encoding.UTF8);
            }
            else if (ext == ".sql")
            {
                string target = !string.IsNullOrWhiteSpace(tableName) ? tableName : "ExportedTable";
                string quotedTarget = QueryResultTableViewModel.FormatIdentifier(target, exportDbType);
                var colNames = string.Join(", ", columns.Select(c => QueryResultTableViewModel.FormatIdentifier(c, exportDbType)));
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"-- Exported data for table {target}");
                foreach (var row in rows)
                {
                    var values = string.Join(", ", columns.Select(c => FormatExportSqlValue(row.GetValueOrDefault(c, ""), exportDbType)));
                    sb.AppendLine($"INSERT INTO {quotedTarget} ({colNames}) VALUES ({values});");
                }
                await System.IO.File.WriteAllTextAsync(filePath, sb.ToString(), System.Text.Encoding.UTF8);
            }
            else if (ext == ".html")
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("<!DOCTYPE html><html><head><meta charset='utf-8'/><style>table{border-collapse:collapse;font-family:sans-serif;width:100%}th,td{border:1px solid #ccc;padding:6px 10px;text-align:left}th{background:#f0f0f0}</style></head><body>");
                sb.AppendLine("<table><thead><tr>");
                foreach (var col in columns) sb.Append($"<th>{System.Net.WebUtility.HtmlEncode(col)}</th>");
                sb.AppendLine("</tr></thead><tbody>");
                foreach (var row in rows)
                {
                    sb.Append("<tr>");
                    foreach (var col in columns) sb.Append($"<td>{System.Net.WebUtility.HtmlEncode(row.GetValueOrDefault(col, ""))}</td>");
                    sb.AppendLine("</tr>");
                }
                sb.AppendLine("</tbody></table></body></html>");
                await System.IO.File.WriteAllTextAsync(filePath, sb.ToString(), System.Text.Encoding.UTF8);
            }
            else
            {
                char delim = ext == ".tsv" ? '\t' : ',';
                var sb = new System.Text.StringBuilder();
                if (includeHeaders)
                {
                    sb.AppendLine(string.Join(delim, columns.Select(c => EscapeCsv(c, delim))));
                }
                foreach (var row in rows)
                {
                    sb.AppendLine(string.Join(delim, columns.Select(c => EscapeCsv(row.GetValueOrDefault(c, ""), delim))));
                }
                await System.IO.File.WriteAllTextAsync(filePath, sb.ToString(), new System.Text.UTF8Encoding(true));
            }

            return (true, $"Exported {rows.Count} rows to {System.IO.Path.GetFileName(filePath)}", rows.Count);
        }
        catch (Exception ex)
        {
            return (false, $"Export error: {ex.Message}", 0);
        }
    }

    private static string EscapeCsv(string val, char delimiter)
    {
        if (string.IsNullOrEmpty(val)) return "";
        if (val.Contains(delimiter) || val.Contains('"') || val.Contains('\n') || val.Contains('\r'))
        {
            return $"\"{val.Replace("\"", "\"\"")}\"";
        }
        return val;
    }

    private static string FormatExportSqlValue(string val, DatabaseType dbType)
    {
        if (string.Equals(val, "NULL", StringComparison.OrdinalIgnoreCase))
        {
            return "NULL";
        }
        return dbType == DatabaseType.MySQL
            ? $"'{DatabaseUserService.EscapeMySqlLiteral(val)}'"
            : $"'{val.Replace("'", "''")}'";
    }

    internal static string GenerateExcelXml(List<string> columns, List<Dictionary<string, string>> rows, bool includeHeaders = true)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\"?>");
        sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        sb.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\"");
        sb.AppendLine(" xmlns:o=\"urn:schemas-microsoft-com:office:office\"");
        sb.AppendLine(" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"");
        sb.AppendLine(" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
        sb.AppendLine(" <Styles>");
        sb.AppendLine("  <Style ss:ID=\"HeaderStyle\">");
        sb.AppendLine("   <Font ss:Bold=\"1\" ss:Color=\"#FFFFFF\"/>");
        sb.AppendLine("   <Interior ss:Color=\"#0284C7\" ss:Pattern=\"Solid\"/>");
        sb.AppendLine("  </Style>");
        sb.AppendLine(" </Styles>");
        sb.AppendLine(" <Worksheet ss:Name=\"ExportedData\">");
        sb.AppendLine("  <Table>");

        if (includeHeaders)
        {
            sb.AppendLine("   <Row ss:StyleID=\"HeaderStyle\">");
            foreach (var col in columns)
            {
                string safeCol = ExcelDataService.SanitizeXmlText(col);
                sb.AppendLine($"    <Cell><Data ss:Type=\"String\">{System.Security.SecurityElement.Escape(safeCol)}</Data></Cell>");
            }
            sb.AppendLine("   </Row>");
        }

        foreach (var row in rows)
        {
            sb.AppendLine("   <Row>");
            foreach (var col in columns)
            {
                string val = ExcelDataService.SanitizeXmlText(row.GetValueOrDefault(col, ""));
                string type = IsExcelXmlNumber(val) ? "Number" : "String";
                sb.AppendLine($"    <Cell><Data ss:Type=\"{type}\">{System.Security.SecurityElement.Escape(val)}</Data></Cell>");
            }
            sb.AppendLine("   </Row>");
        }

        sb.AppendLine("  </Table>");
        sb.AppendLine(" </Worksheet>");
        sb.AppendLine("</Workbook>");
        return sb.ToString();
    }

    private static bool IsExcelXmlNumber(string val)
    {
        if (string.IsNullOrWhiteSpace(val) || val.Length >= 11) return false;
        string s = val.Trim();
        if (s != val) return false;

        int signOffset = (s[0] == '-' || s[0] == '+') ? 1 : 0;
        if (s.Length - signOffset > 1 && s[signOffset] == '0' && s[signOffset + 1] != '.')
        {
            return false;
        }

        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
               && double.IsFinite(d);
    }

    private async Task<(bool Success, string Message, int RowsImported)> ExecuteDataImportAsync(
        string tableName,
        List<ImportColumnMappingItem> mappedCols,
        List<List<string>> rawRows,
        string importMode,
        string keyColumn,
        bool skipErrors,
        int batchSize,
        Action<int, int> progressCallback)
    {
        if (string.IsNullOrWhiteSpace(tableName) || mappedCols.Count == 0 || rawRows.Count == 0)
        {
            return (false, "No valid data or mappings provided for import.", 0);
        }

        string sessionKey = SelectedTargetDatabase?.Key 
            ?? DatabaseSessionService.Instance.ActiveSession?.Key 
            ?? string.Empty;

        var activeNode = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) 
            ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);

        if (string.IsNullOrEmpty(sessionKey) && activeNode != null)
        {
            sessionKey = activeNode.ConnectionKey;
        }

        var activeSession = DatabaseSessionService.Instance.ActiveSession 
            ?? DatabaseSessionService.Instance.OpenSessions.FirstOrDefault(s => s.Connection.State == ConnectionState.Open);

        if (string.IsNullOrEmpty(sessionKey) && activeSession != null)
        {
            sessionKey = activeSession.Key;
        }

        if (string.IsNullOrEmpty(sessionKey) && activeSession == null)
        {
            return (false, "No active database connection found. Please connect to a database first.", 0);
        }

        DatabaseType dbType = activeSession?.DatabaseType 
            ?? SelectedTargetDatabase?.DatabaseType 
            ?? activeNode?.DatabaseType 
            ?? DatabaseType.SQLite;

        string QuoteCol(string col)
        {
            string clean = col.Trim('[', ']', '"', '`');
            return dbType switch
            {
                DatabaseType.PostgreSQL => $"\"{clean.Replace("\"", "\"\"")}\"",
                DatabaseType.MySQL => $"`{clean.Replace("`", "``")}`",
                _ => $"[{clean.Replace("]", "]]")}]"
            };
        }

        string QuoteTable(string tbl)
        {
            string clean = tbl.Trim();
            var parts = clean.Split('.');
            var quotedParts = parts.Select(p => QuoteCol(p));
            return string.Join(".", quotedParts);
        }

        string quotedTarget = QuoteTable(tableName);

        bool isTruncate = importMode.StartsWith("Truncate", StringComparison.OrdinalIgnoreCase);
        bool isOverwrite = importMode.StartsWith("Overwrite", StringComparison.OrdinalIgnoreCase);

        try
        {
            if (isTruncate)
            {
                string deleteSql = dbType == DatabaseType.SQLite
                    ? $"DELETE FROM {quotedTarget};"
                    : $"TRUNCATE TABLE {quotedTarget};";
                
                var truncRes = await DatabaseSessionService.Instance.ExecuteQueryAsync(deleteSql, sessionKey);
                if (!truncRes.Success && truncRes.Message.Contains("TRUNCATE", StringComparison.OrdinalIgnoreCase))
                {
                    await DatabaseSessionService.Instance.ExecuteQueryAsync($"DELETE FROM {quotedTarget};", sessionKey);
                }
            }

            var targetColsList = mappedCols.Select(m => QuoteCol(m.TargetColumnName)).ToList();
            string colsSql = string.Join(", ", targetColsList);

            var keyMapping = mappedCols.FirstOrDefault(m => m.TargetColumnName.Equals(keyColumn, StringComparison.OrdinalIgnoreCase))
                ?? mappedCols.FirstOrDefault(m => m.IsPrimaryKey)
                ?? mappedCols.First();
            string quotedKey = QuoteCol(keyMapping.TargetColumnName);
            int keyColIndex = mappedCols.IndexOf(keyMapping);

            int totalRows = rawRows.Count;
            int importedRows = 0;
            int errorRows = 0;

            int effectiveBatchSize = isOverwrite ? Math.Max(5, Math.Min(50, batchSize)) : Math.Max(10, Math.Min(500, batchSize));

            for (int i = 0; i < totalRows; i += effectiveBatchSize)
            {
                var chunk = rawRows.Skip(i).Take(effectiveBatchSize).ToList();

                if (isOverwrite)
                {
                    var batchStatements = new List<string>();
                    foreach (var row in chunk)
                    {
                        var rowVals = ExtractRowValues(row, mappedCols, dbType);
                        string keyVal = rowVals[keyColIndex];

                        if (keyVal == "NULL")
                        {
                            batchStatements.Add($"INSERT INTO {quotedTarget} ({colsSql}) VALUES ({string.Join(", ", rowVals)});");
                            continue;
                        }

                        var updateAssignments = new List<string>();
                        for (int c = 0; c < mappedCols.Count; c++)
                        {
                            if (c == keyColIndex) continue;
                            updateAssignments.Add($"{QuoteCol(mappedCols[c].TargetColumnName)} = {rowVals[c]}");
                        }

                        if (updateAssignments.Count > 0)
                        {
                            string updateStmt = $"UPDATE {quotedTarget} SET {string.Join(", ", updateAssignments)} WHERE {quotedKey} = {keyVal};";
                            string insertStmt = BuildOverwriteInsertStatement(dbType, quotedTarget, colsSql, rowVals, quotedKey, keyVal);
                            batchStatements.Add($"{updateStmt}\n{insertStmt}");
                        }
                        else
                        {
                            string insertStmt = BuildOverwriteInsertStatement(dbType, quotedTarget, colsSql, rowVals, quotedKey, keyVal);
                            batchStatements.Add(insertStmt);
                        }
                    }

                    if (batchStatements.Count > 0)
                    {
                        string batchSql = string.Join("\n", batchStatements);
                        var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(batchSql, sessionKey);
                        if (res.Success)
                        {
                            importedRows += chunk.Count;
                        }
                        else
                        {
                            if (skipErrors)
                            {
                                foreach (var singleStmt in batchStatements)
                                {
                                    var sRes = await DatabaseSessionService.Instance.ExecuteQueryAsync(singleStmt, sessionKey);
                                    if (sRes.Success) importedRows++;
                                    else errorRows++;
                                }
                            }
                            else
                            {
                                return (false, $"Overwrite failed at row {i + 1}: {res.Message}", importedRows);
                            }
                        }
                    }
                }
                else
                {
                    var batchValues = new List<string>();
                    foreach (var row in chunk)
                    {
                        var rowVals = ExtractRowValues(row, mappedCols, dbType);
                        batchValues.Add($"({string.Join(", ", rowVals)})");
                    }

                    if (batchValues.Count > 0)
                    {
                        string insertSql = $"INSERT INTO {quotedTarget} ({colsSql}) VALUES\n{string.Join(",\n", batchValues)};";
                        var res = await DatabaseSessionService.Instance.ExecuteQueryAsync(insertSql, sessionKey);

                        if (res.Success)
                        {
                            importedRows += chunk.Count;
                        }
                        else
                        {
                            if (skipErrors)
                            {
                                foreach (var singleRowVals in batchValues)
                                {
                                    string singleInsert = $"INSERT INTO {quotedTarget} ({colsSql}) VALUES {singleRowVals};";
                                    var singleRes = await DatabaseSessionService.Instance.ExecuteQueryAsync(singleInsert, sessionKey);
                                    if (singleRes.Success) importedRows++;
                                    else errorRows++;
                                }
                            }
                            else
                            {
                                return (false, $"Import failed at row {i + 1}: {res.Message}", importedRows);
                            }
                        }
                    }
                }

                progressCallback?.Invoke(importedRows, totalRows);
            }

            await Quell.Services.DatabaseStorageService.Instance.SaveQueryHistoryAsync(
                $"-- Bulk Imported {importedRows} rows from spreadsheet into {tableName}", "0ms", importedRows, "Success");

            // Automatically query and refresh the active result table view so user immediately sees the imported data
            try
            {
                string selectQuery = dbType switch
                {
                    DatabaseType.MSSQL => $"SELECT TOP 200 * FROM {quotedTarget};",
                    _ => $"SELECT * FROM {quotedTarget} LIMIT 200;"
                };
                var selectRes = await DatabaseSessionService.Instance.ExecuteQueryAsync(selectQuery, sessionKey);
                Console.WriteLine($"[ExecuteDataImportAsync] Post-import select: Success={selectRes.Success}, Cols={selectRes.ColumnNames.Count}, Rows={selectRes.Rows.Count}, Msg='{selectRes.Message}'");
                if (selectRes.Success && selectRes.ColumnNames.Count > 0)
                {
                    void UpdateResults()
                    {
                        SampleQueryResult.CurrentTableName = tableName;
                        SampleQueryResult.CurrentDatabaseType = dbType;
                        SampleQueryResult.SetResults(selectRes.ColumnNames, selectRes.Rows, selectRes.ExecutionTime);
                        SampleQueryResult.LastExecutedQuery = selectQuery;
                        SampleQueryResult.LastQueryMessage = $"Imported {importedRows:N0} rows into {tableName} · Table View Updated";
                        SampleQueryResult.HasLastQueryMessage = true;
                    }

                    try
                    {
                        UpdateResults();
                    }
                    catch
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(UpdateResults);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ExecuteDataImportAsync] Post-import refresh error: {ex.Message}");
            }

            string summary = errorRows > 0
                ? $"Successfully imported {importedRows:N0} rows into {tableName} ({errorRows} rows skipped due to errors)."
                : $"Successfully imported all {importedRows:N0} rows into {tableName}!";

            return (true, summary, importedRows);
        }
        catch (Exception ex)
        {
            return (false, $"Import error: {ex.Message}", 0);
        }
    }

    internal static string BuildOverwriteInsertStatement(
        DatabaseType dbType,
        string quotedTarget,
        string colsSql,
        IReadOnlyList<string> rowVals,
        string quotedKey,
        string keyVal)
    {
        string fromClause = dbType == DatabaseType.MySQL ? " FROM DUAL" : string.Empty;
        return $"INSERT INTO {quotedTarget} ({colsSql}) SELECT {string.Join(", ", rowVals)}{fromClause} WHERE NOT EXISTS (SELECT 1 FROM {quotedTarget} WHERE {quotedKey} = {keyVal});";
    }

    internal static List<string> ExtractRowValues(List<string> row, List<ImportColumnMappingItem> mappedCols, DatabaseType dbType)
    {
        var rowVals = new List<string>();
        foreach (var mapping in mappedCols)
        {
            string rawVal = string.Empty;
            if (mapping.IsConstant)
            {
                rawVal = mapping.ConstantValue;
            }
            else
            {
                int excelIdx = ExtractExcelColumnIndex(mapping.SelectedExcelColumn);
                if (excelIdx >= 0 && excelIdx < row.Count)
                {
                    rawVal = row[excelIdx];
                }
            }

            if (string.IsNullOrWhiteSpace(rawVal) || rawVal.Trim().Equals("NULL", StringComparison.OrdinalIgnoreCase))
            {
                rowVals.Add("NULL");
            }
            else
            {
                rawVal = rawVal.Trim();
                string dt = (mapping.DataType ?? string.Empty).ToUpperInvariant();
                if (IsNumericSqlType(dt)
                    && decimal.TryParse(rawVal, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var numVal))
                {
                    rowVals.Add(numVal.ToString(CultureInfo.InvariantCulture));
                }
                else if (IsBooleanSqlType(dt) && TryParseSqlBoolean(rawVal, out var bVal))
                {
                    if (dbType == DatabaseType.PostgreSQL)
                    {
                        rowVals.Add(bVal ? "TRUE" : "FALSE");
                    }
                    else
                    {
                        rowVals.Add(bVal ? "1" : "0");
                    }
                }
                else
                {
                    rowVals.Add(FormatExportSqlValue(rawVal, dbType));
                }
            }
        }
        return rowVals;
    }

    private static bool IsNumericSqlType(string upperDataType)
    {
        if (string.IsNullOrWhiteSpace(upperDataType)) return false;
        int parenIdx = upperDataType.IndexOf('(');
        string baseType = (parenIdx > 0 ? upperDataType[..parenIdx] : upperDataType).Trim();
        // Strip modifiers like UNSIGNED / PRECISION
        string firstWord = baseType.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;

        return firstWord is "INT" or "INTEGER" or "BIGINT" or "SMALLINT" or "TINYINT" or "MEDIUMINT"
            or "INT2" or "INT4" or "INT8" or "SERIAL" or "BIGSERIAL" or "SMALLSERIAL"
            or "DECIMAL" or "NUMERIC" or "NUMBER" or "DEC" or "FIXED"
            or "FLOAT" or "FLOAT4" or "FLOAT8" or "DOUBLE" or "REAL"
            or "MONEY" or "SMALLMONEY";
    }

    private static bool IsBooleanSqlType(string upperDataType)
    {
        if (string.IsNullOrWhiteSpace(upperDataType)) return false;
        int parenIdx = upperDataType.IndexOf('(');
        string baseType = (parenIdx > 0 ? upperDataType[..parenIdx] : upperDataType).Trim();
        string firstWord = baseType.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return firstWord is "BOOL" or "BOOLEAN" or "BIT";
    }

    private static bool TryParseSqlBoolean(string value, out bool result)
    {
        if (bool.TryParse(value, out result)) return true;
        if (value == "1" || value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("y", StringComparison.OrdinalIgnoreCase))
        {
            result = true;
            return true;
        }
        if (value == "0" || value.Equals("no", StringComparison.OrdinalIgnoreCase) || value.Equals("n", StringComparison.OrdinalIgnoreCase))
        {
            result = false;
            return true;
        }
        result = false;
        return false;
    }

    private static int ExtractExcelColumnIndex(string option)
        => ImportDataModalViewModel.ExtractExcelColumnIndexStatic(option);

    private async Task ExecuteDatabaseBackupAsync()
    {
        try
        {
            var activeSession = DatabaseSessionService.Instance.ActiveSession;
            DatabaseType dbType = activeSession?.DatabaseType ?? SelectedTargetDatabase?.DatabaseType ?? DatabaseType.SQLite;
            string dbName = activeSession?.DisplayName ?? SelectedTargetDatabase?.DisplayName ?? "quell_db";
            string cleanName = dbName.Replace(" ", "_").Replace(":", "_").Replace("/", "_").Replace("\\", "_");
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktopPath)) desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            string key = SelectedTargetDatabase?.Key ?? activeSession?.Key ?? string.Empty;

            var tables = await DatabaseSessionService.Instance.GetTablesAsync(key);
            var activeDb = Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsActive) ?? Sidebar.DatabaseNodes.FirstOrDefault(n => n.IsConnected);
            if (tables.Count == 0 && activeDb != null)
            {
                tables = activeDb.AllTableNodes.Select(t => t.Table).ToList();
            }

            string backupFile = System.IO.Path.Combine(desktopPath, $"{cleanName}_backup_{timestamp}.sql");

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"-- =============================================");
            sb.AppendLine($"-- Quell Database Backup");
            sb.AppendLine($"-- Database: {dbName} ({dbType})");
            sb.AppendLine($"-- Backup Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"-- Total Tables: {tables.Count}");
            sb.AppendLine($"-- =============================================\n");

            foreach (var t in tables)
            {
                string quotedTable = QueryResultTableViewModel.FormatIdentifier(t.FullName, dbType);
                sb.AppendLine($"-- Table: {t.FullName}");
                var queryRes = await DatabaseSessionService.Instance.ExecuteQueryAsync($"SELECT * FROM {quotedTable};", key);
                if (queryRes.Success && queryRes.ColumnNames.Count > 0)
                {
                    string colList = string.Join(", ", queryRes.ColumnNames.Select(c => QueryResultTableViewModel.FormatIdentifier(c, dbType)));
                    foreach (var row in queryRes.Rows)
                    {
                        var valList = string.Join(", ", queryRes.ColumnNames.Select(c => FormatExportSqlValue(row[c], dbType)));
                        sb.AppendLine($"INSERT INTO {quotedTable} ({colList}) VALUES ({valList});");
                    }
                }
                sb.AppendLine();
            }

            await System.IO.File.WriteAllTextAsync(backupFile, sb.ToString(), System.Text.Encoding.UTF8);

            SampleQueryResult.LastQueryMessage = $"Backup saved: {System.IO.Path.GetFileName(backupFile)} ({tables.Count} tables)";
            SampleQueryResult.HasLastQueryMessage = true;
            ShowQueryResultFooter();
        }
        catch (Exception ex)
        {
            SampleQueryResult.LastQueryMessage = $"Backup failed: {ex.Message}";
            SampleQueryResult.HasLastQueryMessage = true;
        }
    }

    private async Task ExecuteDatabaseRestoreAsync()
    {
        SampleQueryResult.LastQueryMessage = "Ready to restore. Open a .sql backup script in the Editor and click Run (F5).";
        SampleQueryResult.HasLastQueryMessage = true;
        ShowQueryResultFooter();
    }

    internal async Task GenerateTableScriptAsync(string tableName, string sessionKey, string mode)
    {
        string key = !string.IsNullOrEmpty(sessionKey) ? sessionKey : (ResolveActiveSessionKey() ?? string.Empty);
        bool isConnected = !string.IsNullOrEmpty(key) && DatabaseSessionService.Instance.IsSessionOpen(key);
        DatabaseType dbType = SelectedTargetDatabase?.DatabaseType
            ?? DatabaseSessionService.Instance.ActiveSession?.Config.DatabaseType
            ?? DatabaseType.MSSQL;

        var (cols, pks) = await Task.Run(async () =>
        {
            var c = isConnected ? await DatabaseSessionService.Instance.GetColumnsAsync(tableName, key).ConfigureAwait(false) : new List<(string ColumnName, string DataType)>();
            var p = isConnected ? await DatabaseSessionService.Instance.GetPrimaryKeyColumnsAsync(tableName, key).ConfigureAwait(false) : new List<string>();
            return (c, p);
        });

        string formattedTable = QueryResultTableViewModel.FormatIdentifier(tableName, dbType);
        string clean = tableName.Trim('[', ']', '"', '`');
        var sb = new System.Text.StringBuilder();

        string upperMode = mode.ToUpperInvariant();
        if (upperMode == "DDL")
        {
            sb.AppendLine($"-- DDL Script generated by Quell for {clean}");
            sb.AppendLine($"CREATE TABLE {formattedTable} (");
            if (cols.Count > 0)
            {
                bool hasCompositePk = pks.Count > 1;
                for (int i = 0; i < cols.Count; i++)
                {
                    var col = cols[i];
                    string pkStr = (!hasCompositePk && pks.Contains(col.ColumnName, StringComparer.OrdinalIgnoreCase))
                        ? " PRIMARY KEY"
                        : "";
                    string comma = (i < cols.Count - 1 || hasCompositePk) ? "," : "";
                    sb.AppendLine($"    {QueryResultTableViewModel.FormatIdentifier(col.ColumnName, dbType)} {col.DataType}{pkStr}{comma}");
                }
                if (hasCompositePk)
                {
                    string pkList = string.Join(", ", pks.Select(p => QueryResultTableViewModel.FormatIdentifier(p, dbType)));
                    sb.AppendLine($"    PRIMARY KEY ({pkList})");
                }
            }
            sb.AppendLine(");");
        }
        else if (upperMode == "INSERT")
        {
            string colList = cols.Count > 0
                ? string.Join(", ", cols.Select(c => QueryResultTableViewModel.FormatIdentifier(c.ColumnName, dbType)))
                : "col1, col2";
            string valList = cols.Count > 0
                ? string.Join(", ", cols.Select(c => $"<{c.ColumnName}:{c.DataType}>"))
                : "'val1', 'val2'";
            sb.AppendLine($"INSERT INTO {formattedTable} ({colList})");
            sb.AppendLine($"VALUES ({valList});");
        }
        else if (upperMode == "UPDATE")
        {
            var setCols = cols.Where(c => !pks.Contains(c.ColumnName, StringComparer.OrdinalIgnoreCase)).ToList();
            if (setCols.Count == 0) setCols = cols;
            sb.AppendLine($"UPDATE {formattedTable}");
            sb.AppendLine("SET");
            if (setCols.Count > 0)
            {
                for (int i = 0; i < setCols.Count; i++)
                {
                    string comma = i < setCols.Count - 1 ? "," : "";
                    sb.AppendLine($"    {QueryResultTableViewModel.FormatIdentifier(setCols[i].ColumnName, dbType)} = <{setCols[i].ColumnName}>{comma}");
                }
            }
            else
            {
                sb.AppendLine("    col1 = <val1>");
            }
            string pkCol = pks.FirstOrDefault() ?? cols.FirstOrDefault().ColumnName ?? "Id";
            sb.AppendLine($"WHERE {QueryResultTableViewModel.FormatIdentifier(pkCol, dbType)} = <{pkCol}>;");
        }
        else if (upperMode == "DELETE")
        {
            string pkCol = pks.FirstOrDefault() ?? cols.FirstOrDefault().ColumnName ?? "Id";
            sb.AppendLine($"DELETE FROM {formattedTable}");
            sb.AppendLine($"WHERE {QueryResultTableViewModel.FormatIdentifier(pkCol, dbType)} = <{pkCol}>;");
        }
        else
        {
            string colList = cols.Count > 0
                ? string.Join(",\n    ", cols.Select(c => QueryResultTableViewModel.FormatIdentifier(c.ColumnName, dbType)))
                : "*";
            sb.AppendLine(dbType == DatabaseType.MSSQL ? "SELECT TOP 100" : "SELECT");
            sb.AppendLine($"    {colList}");
            sb.AppendLine($"FROM {formattedTable}{(dbType == DatabaseType.MSSQL ? ";" : "\nLIMIT 100;")}");
        }

        Editor.AddTab();
        if (Editor.SelectedTab != null)
        {
            Editor.SelectedTab.Title = $"{clean}_{upperMode}.sql";
            Editor.SelectedTab.Text = sb.ToString();
        }
    }

    internal void GenerateTableDdlFor(string tableName)
    {
        bool isConnected = HasActiveDatabaseConnection();
        string? sessionKey = ResolveActiveSessionKey();
        DatabaseType dbType = SelectedTargetDatabase?.DatabaseType
            ?? DatabaseSessionService.Instance.ActiveSession?.Config.DatabaseType
            ?? DatabaseType.MSSQL;
        string clean = tableName.Trim('[', ']', '"', '`');
        string formattedTable = QueryResultTableViewModel.FormatIdentifier(clean, dbType);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"-- DDL Script generated by Quell for {clean}");
        sb.AppendLine($"CREATE TABLE {formattedTable} (");

        var cols = isConnected
            ? DatabaseSessionService.Instance.GetColumnsAsync(clean, sessionKey).GetAwaiter().GetResult()
            : new List<(string ColumnName, string DataType)>();
        var pks = isConnected
            ? DatabaseSessionService.Instance.GetPrimaryKeyColumnsAsync(clean, sessionKey).GetAwaiter().GetResult()
            : new List<string>();

        if (cols.Count > 0)
        {
            bool hasCompositePk = pks.Count > 1;
            for (int i = 0; i < cols.Count; i++)
            {
                var col = cols[i];
                string pkStr = (!hasCompositePk && pks.Contains(col.ColumnName, StringComparer.OrdinalIgnoreCase)) ? " PRIMARY KEY" : "";
                string comma = (i < cols.Count - 1 || hasCompositePk) ? "," : "";
                sb.AppendLine($"    {QueryResultTableViewModel.FormatIdentifier(col.ColumnName, dbType)} {col.DataType}{pkStr}{comma}");
            }
            if (hasCompositePk)
            {
                string pkList = string.Join(", ", pks.Select(p => QueryResultTableViewModel.FormatIdentifier(p, dbType)));
                sb.AppendLine($"    PRIMARY KEY ({pkList})");
            }
        }
        else if (!isConnected)
        {
            sb.AppendLine("    [Id] INT PRIMARY KEY IDENTITY(1,1),");
            sb.AppendLine("    [Name] NVARCHAR(100) NOT NULL,");
            sb.AppendLine("    [CreatedAt] DATETIME DEFAULT CURRENT_TIMESTAMP");
        }
        else
        {
            sb.AppendLine("    -- No columns found for this table in database metadata");
        }

        sb.AppendLine(");");

        Editor.AddTab();
        if (Editor.SelectedTab != null)
        {
            Editor.SelectedTab.Title = $"{clean}_DDL.sql";
            Editor.SelectedTab.Text = sb.ToString();
        }
    }

    private Task ShowTableMetadataInResultAsync(TableSchemaDetail schema, string groupType)
    {
        var columns = new List<string>();
        var rows = new List<QueryResultRow>();
        int idx = 1;

        if (groupType.Equals("Columns", StringComparison.OrdinalIgnoreCase))
        {
            columns.AddRange(new[] { "Ordinal", "ColumnName", "DataType", "Nullable", "PrimaryKey", "ForeignKey", "Unique", "Identity", "DefaultValue", "Description" });
            foreach (var col in schema.Columns)
            {
                var row = new QueryResultRow { RowIndex = idx++ };
                row.SetRawValue("Ordinal", col.Ordinal.ToString());
                row.SetRawValue("ColumnName", col.Name);
                row.SetRawValue("DataType", col.FormattedDataType);
                row.SetRawValue("Nullable", col.IsNullable ? "YES" : "NO");
                row.SetRawValue("PrimaryKey", col.IsPrimaryKey ? "YES" : "NO");
                row.SetRawValue("ForeignKey", col.ForeignKey != null ? $"{col.ForeignKey.TargetTable}({col.ForeignKey.TargetColumn})" : string.Empty);
                row.SetRawValue("Unique", col.IsUnique ? "YES" : "NO");
                row.SetRawValue("Identity", col.IsIdentity ? "YES" : "NO");
                row.SetRawValue("DefaultValue", col.DefaultValue ?? string.Empty);
                row.SetRawValue("Description", col.Description ?? string.Empty);
                rows.Add(row);
            }
        }
        else if (groupType.Equals("Indexes", StringComparison.OrdinalIgnoreCase))
        {
            columns.AddRange(new[] { "IndexName", "PrimaryKey", "Unique", "Columns" });
            foreach (var index in schema.Indexes)
            {
                var row = new QueryResultRow { RowIndex = idx++ };
                row.SetRawValue("IndexName", index.Name);
                row.SetRawValue("PrimaryKey", index.IsPrimaryKey ? "YES" : "NO");
                row.SetRawValue("Unique", index.IsUnique ? "YES" : "NO");
                row.SetRawValue("Columns", string.Join(", ", index.Columns));
                rows.Add(row);
            }
        }
        else if (groupType.Equals("ForeignKeys", StringComparison.OrdinalIgnoreCase))
        {
            columns.AddRange(new[] { "ConstraintName", "ColumnName", "TargetTable", "TargetColumn" });
            foreach (var fk in schema.ForeignKeys)
            {
                var row = new QueryResultRow { RowIndex = idx++ };
                row.SetRawValue("ConstraintName", fk.ConstraintName);
                row.SetRawValue("ColumnName", fk.ColumnName);
                row.SetRawValue("TargetTable", fk.TargetTable);
                row.SetRawValue("TargetColumn", fk.TargetColumn);
                rows.Add(row);
            }
        }

        SampleQueryResult.CurrentTableName = string.Empty;
        SampleQueryResult.ClearMetadata();
        SampleQueryResult.SetResults(columns, rows, "0 ms");
        SampleQueryResult.LastExecutedQuery = $"-- Metadata: {schema.FullName} ({groupType})";
        SampleQueryResult.LastQueryMessage = $"{schema.FullName} • {groupType} ({rows.Count} items)";
        SampleQueryResult.HasLastQueryMessage = true;

        return Task.CompletedTask;
    }

    private async Task LoadTablePropertiesAsync(string tableName)
    {
        bool isConnected = HasActiveDatabaseConnection();
        string? sessionKey = ResolveActiveSessionKey();
        string clean = tableName.Trim('[', ']', '"');
        SampleSchema.TableName = clean;

        var schema = isConnected
            ? await DatabaseMetadataService.Instance.GetTableSchemaAsync(clean, sessionKey)
            : null;

        if (schema != null && schema.Columns.Count > 0)
        {
            SampleSchema.Columns.Clear();
            foreach (var col in schema.Columns)
            {
                SampleSchema.Columns.Add(new Quell.Models.TableColumnItem
                {
                    Name = col.Name,
                    DataType = col.FormattedDataType,
                    MaxLength = col.MaxLength,
                    IsNullable = col.IsNullable,
                    IsPrimaryKey = col.IsPrimaryKey,
                    IsForeignKey = col.IsForeignKey,
                    DefaultValue = col.DefaultValue ?? string.Empty,
                    Description = col.Description,
                    Ordinal = col.Ordinal
                });
            }
        }
        else if (!isConnected)
        {
            SampleSchema.LoadDemoColumns(clean);
        }
        else
        {
            SampleSchema.Columns.Clear();
        }

        SampleQueryResult.LastQueryMessage = SampleSchema.Columns.Count > 0
            ? $"Table schema & properties loaded for '{clean}' ({SampleSchema.Columns.Count} columns)"
            : $"No schema columns found in database metadata for '{clean}'";
        SampleQueryResult.HasLastQueryMessage = true;
    }

    #endregion

    [RelayCommand]
    public void OpenUpdateModal()
    {
        UpdateModal.Open();
    }

    [RelayCommand]
    public void Exit()
    {
        try
        {
            DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        }
        catch { }

        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.MainWindow != null)
            {
                desktop.MainWindow.Close();
            }
            else
            {
                desktop.Shutdown();
            }
        }
    }
}

