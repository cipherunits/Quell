using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.ViewModels;

public partial class SelectableDatabaseOption : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public bool IsCurrent { get; init; }

    [ObservableProperty]
    private bool _isSelected;

    public Action? SelectionChangedCallback { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        SelectionChangedCallback?.Invoke();
    }
}

public partial class SelectableEngineRoleOption : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    public Action? SelectionChangedCallback { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        SelectionChangedCallback?.Invoke();
    }
}

public partial class TablePrivilegeItemViewModel : ObservableObject
{
    public string TableName { get; init; } = string.Empty;
    public string TableType { get; init; } = "TABLE";

    [ObservableProperty]
    private bool _select;

    [ObservableProperty]
    private bool _insert;

    [ObservableProperty]
    private bool _update;

    [ObservableProperty]
    private bool _delete;

    public Action? ChangedCallback { get; set; }

    partial void OnSelectChanged(bool value) => ChangedCallback?.Invoke();
    partial void OnInsertChanged(bool value) => ChangedCallback?.Invoke();
    partial void OnUpdateChanged(bool value) => ChangedCallback?.Invoke();
    partial void OnDeleteChanged(bool value) => ChangedCallback?.Invoke();

    public TablePrivilegeSpec ToSpec() => new()
    {
        TableName = TableName,
        Select = Select,
        Insert = Insert,
        Update = Update,
        Delete = Delete
    };
}

public sealed class ConnectionSessionOption
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public DatabaseType DatabaseType { get; init; }
    public string Server { get; init; } = string.Empty;
    public string Database { get; init; } = string.Empty;
    public string DialectTag => DatabaseType.ToDialectString();
    public string BadgeColor => DatabaseType.GetBadgeColor();
    public string FullLabel => $"{DisplayName} ({DialectTag} • {Server})";
}

public partial class UserManagementModalViewModel : ViewModelBase
{
    private bool _suppressRebuild;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isExecuting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUsersPane))]
    [NotifyPropertyChangedFor(nameof(ShowEditorPane))]
    private bool _isCompactLayout;

    // Mobile / compact view switcher: "Users" or "Editor"
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMobileUsersPane))]
    [NotifyPropertyChangedFor(nameof(IsMobileEditorPane))]
    [NotifyPropertyChangedFor(nameof(ShowUsersPane))]
    [NotifyPropertyChangedFor(nameof(ShowEditorPane))]
    private string _mobilePane = "Editor";

    public bool IsMobileUsersPane => MobilePane == "Users";
    public bool IsMobileEditorPane => MobilePane == "Editor";
    public bool ShowUsersPane => !IsCompactLayout || IsMobileUsersPane;
    public bool ShowEditorPane => !IsCompactLayout || IsMobileEditorPane;

    // Right-pane section tabs: "Identity", "Permissions", "SqlPreview"
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdentityTab))]
    [NotifyPropertyChangedFor(nameof(IsPermissionsTab))]
    [NotifyPropertyChangedFor(nameof(IsSqlPreviewTab))]
    private string _activeEditorTab = "Identity";

    public bool IsIdentityTab => ActiveEditorTab == "Identity";
    public bool IsPermissionsTab => ActiveEditorTab == "Permissions";
    public bool IsSqlPreviewTab => ActiveEditorTab == "SqlPreview";

    // Connections
    public ObservableCollection<ConnectionSessionOption> AvailableConnections { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnection))]
    [NotifyPropertyChangedFor(nameof(ActiveDatabaseType))]
    [NotifyPropertyChangedFor(nameof(IsSupportedEngine))]
    [NotifyPropertyChangedFor(nameof(IsUnsupportedEngine))]
    [NotifyPropertyChangedFor(nameof(IsMySql))]
    [NotifyPropertyChangedFor(nameof(IsMssql))]
    [NotifyPropertyChangedFor(nameof(IsPostgres))]
    [NotifyPropertyChangedFor(nameof(SupportsRoleAccountKind))]
    [NotifyPropertyChangedFor(nameof(ActiveDialectLabel))]
    [NotifyPropertyChangedFor(nameof(ActiveDialectColor))]
    private ConnectionSessionOption? _selectedConnection;

    public bool HasConnection => SelectedConnection != null;
    public DatabaseType ActiveDatabaseType => SelectedConnection?.DatabaseType ?? DatabaseType.MSSQL;
    public bool IsSupportedEngine => HasConnection && DatabaseUserService.SupportsUserManagement(ActiveDatabaseType);
    public bool IsUnsupportedEngine => HasConnection && !DatabaseUserService.SupportsUserManagement(ActiveDatabaseType);
    public bool IsMySql => ActiveDatabaseType == DatabaseType.MySQL;
    public bool IsMssql => ActiveDatabaseType == DatabaseType.MSSQL;
    public bool IsPostgres => ActiveDatabaseType == DatabaseType.PostgreSQL;
    public bool SupportsRoleAccountKind => ActiveDatabaseType is DatabaseType.MSSQL or DatabaseType.PostgreSQL;
    public string ActiveDialectLabel => SelectedConnection?.DialectTag ?? "NO DB";
    public string ActiveDialectColor => SelectedConnection?.BadgeColor ?? "#64748B";

    // Existing Principals
    public ObservableCollection<DatabasePrincipalInfo> AllPrincipals { get; } = new();
    public ObservableCollection<DatabasePrincipalInfo> FilteredPrincipals { get; } = new();

    [ObservableProperty]
    private string _principalSearchFilter = string.Empty;

    [ObservableProperty]
    private DatabasePrincipalInfo? _selectedPrincipal;

    // Target Databases on Selected Server
    public ObservableCollection<SelectableDatabaseOption> TargetDatabases { get; } = new();

    // Engine Roles & Attributes
    public ObservableCollection<SelectableEngineRoleOption> EngineRoleOptions { get; } = new();

    // Per-Table Overrides
    public ObservableCollection<TablePrivilegeItemViewModel> AllTablePrivileges { get; } = new();
    public ObservableCollection<TablePrivilegeItemViewModel> FilteredTablePrivileges { get; } = new();

    [ObservableProperty]
    private string _tableFilterText = string.Empty;

    // Editor Mode & Identity Fields
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryActionText))]
    [NotifyPropertyChangedFor(nameof(ModeBadgeText))]
    [NotifyPropertyChangedFor(nameof(PasswordLabel))]
    private bool _isEditMode;

    public string PrimaryActionText => IsEditMode ? "Apply Changes" : "Create User";
    public string ModeBadgeText => IsEditMode ? "EDITING USER" : "NEW USER";
    public string PasswordLabel => IsEditMode ? "New Password (leave blank to keep)" : "Password";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUserAccountKind))]
    [NotifyPropertyChangedFor(nameof(IsRoleAccountKind))]
    [NotifyPropertyChangedFor(nameof(ShowPasswordInputs))]
    private DatabaseAccountKind _accountKind = DatabaseAccountKind.UserWithLogin;

    public bool IsUserAccountKind => AccountKind == DatabaseAccountKind.UserWithLogin;
    public bool IsRoleAccountKind => AccountKind == DatabaseAccountKind.RoleOnly;
    public bool ShowPasswordInputs => IsUserAccountKind;

    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _confirmPassword = string.Empty;

    [ObservableProperty]
    private bool _isPasswordRevealed;

    [ObservableProperty]
    private string _host = "%";

    [ObservableProperty]
    private string _targetSchema = "dbo";

    // Presets
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnlyPreset))]
    [NotifyPropertyChangedFor(nameof(IsReadWritePreset))]
    [NotifyPropertyChangedFor(nameof(IsDeveloperPreset))]
    [NotifyPropertyChangedFor(nameof(IsAdminPreset))]
    [NotifyPropertyChangedFor(nameof(IsCustomPreset))]
    private DatabaseAccessPreset _selectedPreset = DatabaseAccessPreset.ReadOnly;

    public bool IsReadOnlyPreset => SelectedPreset == DatabaseAccessPreset.ReadOnly;
    public bool IsReadWritePreset => SelectedPreset == DatabaseAccessPreset.ReadWrite;
    public bool IsDeveloperPreset => SelectedPreset == DatabaseAccessPreset.DeveloperDdl;
    public bool IsAdminPreset => SelectedPreset == DatabaseAccessPreset.AdminOwner;
    public bool IsCustomPreset => SelectedPreset == DatabaseAccessPreset.Custom;

    // Scope Mode
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEntireDatabaseScope))]
    [NotifyPropertyChangedFor(nameof(IsSpecificTablesScope))]
    private PermissionScopeMode _scopeMode = PermissionScopeMode.EntireDatabase;

    public bool IsEntireDatabaseScope => ScopeMode == PermissionScopeMode.EntireDatabase;
    public bool IsSpecificTablesScope => ScopeMode == PermissionScopeMode.SpecificTables;

    // Granular Privileges
    [ObservableProperty] private bool _allowSelect = true;
    [ObservableProperty] private bool _allowInsert;
    [ObservableProperty] private bool _allowUpdate;
    [ObservableProperty] private bool _allowDelete;
    [ObservableProperty] private bool _allowExecute;
    [ObservableProperty] private bool _allowCreate;
    [ObservableProperty] private bool _allowAlter;
    [ObservableProperty] private bool _allowDrop;
    [ObservableProperty] private bool _allowIndex;
    [ObservableProperty] private bool _allowReferences;

    // Engine Options
    [ObservableProperty] private bool _createServerLogin = true;
    [ObservableProperty] private bool _includeDefaultPrivileges = true;
    [ObservableProperty] private bool _withGrantOption;
    [ObservableProperty] private bool _replaceExistingPermissions = true;

    // Live SQL & Diagnostics
    [ObservableProperty]
    private string _generatedSqlPreview = string.Empty;

    [ObservableProperty]
    private string _existingGrantsSummary = string.Empty;

    [ObservableProperty]
    private bool _hasExistingGrantsSummary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusSuccess))]
    [NotifyPropertyChangedFor(nameof(IsStatusError))]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string? _statusMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusSuccess))]
    [NotifyPropertyChangedFor(nameof(IsStatusError))]
    private bool? _isStatusOk;

    public bool IsStatusSuccess => IsStatusOk == true && !string.IsNullOrWhiteSpace(StatusMessage);
    public bool IsStatusError => IsStatusOk == false && !string.IsNullOrWhiteSpace(StatusMessage);
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    // Callbacks wired by MainViewModel
    public Action<string, string>? OpenSqlInEditorCallback { get; set; }
    public Action? OpenConnectModalCallback { get; set; }
    public Action<string, string, string, Action>? RequestConfirmationCallback { get; set; }

    public async Task OpenAsync(string? preferredSessionKey = null)
    {
        StatusMessage = null;
        IsStatusOk = null;
        IsOpen = true;
        ActiveEditorTab = "Identity";
        MobilePane = "Editor";

        RefreshAvailableConnections(preferredSessionKey);
        if (SelectedConnection != null)
        {
            await LoadConnectionContextAsync(SelectedConnection.Key);
        }
        else
        {
            AllPrincipals.Clear();
            FilteredPrincipals.Clear();
            TargetDatabases.Clear();
            AllTablePrivileges.Clear();
            FilteredTablePrivileges.Clear();
            RebuildSqlPreview();
        }
    }

    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
    }

    [RelayCommand]
    public void OpenConnectDialog()
    {
        IsOpen = false;
        OpenConnectModalCallback?.Invoke();
    }

    [RelayCommand]
    public void SelectMobilePane(string pane)
    {
        if (pane is "Users" or "Editor")
        {
            MobilePane = pane;
        }
    }

    [RelayCommand]
    public void SelectEditorTab(string tab)
    {
        if (tab is "Identity" or "Permissions" or "SqlPreview")
        {
            ActiveEditorTab = tab;
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        RefreshAvailableConnections(SelectedConnection?.Key);
        if (SelectedConnection != null)
        {
            await LoadConnectionContextAsync(SelectedConnection.Key);
        }
    }

    private void RefreshAvailableConnections(string? preferredSessionKey)
    {
        var openSessions = DatabaseSessionService.Instance.OpenSessions;
        AvailableConnections.Clear();

        foreach (var s in openSessions)
        {
            AvailableConnections.Add(new ConnectionSessionOption
            {
                Key = s.Key,
                DisplayName = s.DisplayName,
                DatabaseType = s.DatabaseType,
                Server = s.Config.Server,
                Database = s.Config.Database
            });
        }

        string? activeKey = preferredSessionKey ?? DatabaseSessionService.Instance.ActiveSession?.Key;
        var match = AvailableConnections.FirstOrDefault(c => c.Key.Equals(activeKey, StringComparison.OrdinalIgnoreCase))
                    ?? AvailableConnections.FirstOrDefault();

        _suppressRebuild = true;
        SelectedConnection = match;
        _suppressRebuild = false;
    }

    private int _connectionLoadVersion;

    partial void OnSelectedConnectionChanged(ConnectionSessionOption? value)
    {
        if (_suppressRebuild) return;
        if (value != null)
        {
            _ = LoadConnectionContextAsync(value.Key);
        }
        else
        {
            _connectionLoadVersion++;
            AllPrincipals.Clear();
            FilteredPrincipals.Clear();
            TargetDatabases.Clear();
            AllTablePrivileges.Clear();
            FilteredTablePrivileges.Clear();
            EngineRoleOptions.Clear();
            StartNewUser();
        }
    }

    private async Task LoadConnectionContextAsync(string sessionKey)
    {
        int requestVersion = ++_connectionLoadVersion;
        IsLoading = true;
        StatusMessage = null;
        IsStatusOk = null;

        try
        {
            var conn = AvailableConnections.FirstOrDefault(c => c.Key.Equals(sessionKey, StringComparison.OrdinalIgnoreCase));
            if (conn == null) return;

            _suppressRebuild = true;
            try
            {
                TargetSchema = conn.DatabaseType switch
                {
                    DatabaseType.PostgreSQL => "public",
                    DatabaseType.MSSQL => "dbo",
                    _ => string.Empty
                };
                if (!SupportsRoleAccountKind)
                {
                    AccountKind = DatabaseAccountKind.UserWithLogin;
                }
                RebuildEngineRoleOptions(conn.DatabaseType);
            }
            finally
            {
                _suppressRebuild = false;
            }

            if (!DatabaseUserService.SupportsUserManagement(conn.DatabaseType))
            {
                AllPrincipals.Clear();
                FilteredPrincipals.Clear();
                TargetDatabases.Clear();
                AllTablePrivileges.Clear();
                FilteredTablePrivileges.Clear();
                StartNewUser();
                RebuildSqlPreview();
                return;
            }

            var principalsTask = Task.Run(() => DatabaseUserService.Instance.GetPrincipalsAsync(sessionKey));
            var dbsTask = Task.Run(() => DatabaseSessionService.Instance.GetServerDatabasesAsync(sessionKey));
            var tablesTask = Task.Run(() => DatabaseSessionService.Instance.GetTablesAsync(sessionKey));

            await Task.WhenAll(principalsTask, dbsTask, tablesTask);

            if (requestVersion != _connectionLoadVersion ||
                SelectedConnection == null ||
                !SelectedConnection.Key.Equals(sessionKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            AllPrincipals.Clear();
            foreach (var p in await principalsTask)
            {
                AllPrincipals.Add(p);
            }
            ApplyPrincipalFilter();

            TargetDatabases.Clear();
            var dbs = await dbsTask;
            foreach (var db in dbs)
            {
                bool isCurrent = string.Equals(db, conn.Database, StringComparison.OrdinalIgnoreCase);
                TargetDatabases.Add(new SelectableDatabaseOption
                {
                    Name = db,
                    IsCurrent = isCurrent,
                    IsSelected = isCurrent,
                    SelectionChangedCallback = RebuildSqlPreview
                });
            }

            AllTablePrivileges.Clear();
            foreach (var t in await tablesTask)
            {
                AllTablePrivileges.Add(new TablePrivilegeItemViewModel
                {
                    TableName = t.FullName,
                    TableType = t.DisplayType,
                    Select = true,
                    ChangedCallback = RebuildSqlPreview
                });
            }
            ApplyTableFilter();

            StartNewUser();
        }
        catch (Exception ex)
        {
            if (requestVersion == _connectionLoadVersion)
            {
                StatusMessage = $"Failed to load users/databases: {ex.Message}";
                IsStatusOk = false;
            }
        }
        finally
        {
            if (requestVersion == _connectionLoadVersion)
            {
                IsLoading = false;
            }
        }
    }

    private void RebuildEngineRoleOptions(DatabaseType dbType)
    {
        EngineRoleOptions.Clear();
        IEnumerable<(string Name, string Desc)> items = dbType switch
        {
            DatabaseType.MSSQL => new[]
            {
                ("db_datareader", "Read all data (SELECT)"),
                ("db_datawriter", "Write all data (INSERT, UPDATE, DELETE)"),
                ("db_ddladmin", "Modify schema (CREATE, ALTER, DROP)"),
                ("db_securityadmin", "Manage roles & permissions"),
                ("db_backupoperator", "Backup database"),
                ("db_owner", "Full database owner control")
            },
            DatabaseType.PostgreSQL => new[]
            {
                ("CREATEDB", "Can create new databases"),
                ("CREATEROLE", "Can create and alter roles"),
                ("SUPERUSER", "Full cluster superuser"),
                ("BYPASSRLS", "Bypass row-level security"),
                ("REPLICATION", "Streaming replication privilege"),
                ("pg_read_all_data", "Read all tables/views (PG 14+)"),
                ("pg_write_all_data", "Write all tables (PG 14+)")
            },
            _ => Array.Empty<(string, string)>()
        };

        foreach (var (name, desc) in items)
        {
            EngineRoleOptions.Add(new SelectableEngineRoleOption
            {
                Name = name,
                Description = desc,
                SelectionChangedCallback = OnEngineRoleToggled
            });
        }
    }

    private void OnEngineRoleToggled()
    {
        if (_suppressRebuild) return;
        _suppressRebuild = true;
        SelectedPreset = DatabaseAccessPreset.Custom;
        _suppressRebuild = false;
        RebuildSqlPreview();
    }

    partial void OnPrincipalSearchFilterChanged(string value) => ApplyPrincipalFilter();
    partial void OnTableFilterTextChanged(string value) => ApplyTableFilter();

    private void ApplyPrincipalFilter()
    {
        string term = PrincipalSearchFilter?.Trim().ToLowerInvariant() ?? string.Empty;
        FilteredPrincipals.Clear();
        foreach (var p in AllPrincipals)
        {
            if (string.IsNullOrEmpty(term) ||
                p.Name.ToLowerInvariant().Contains(term) ||
                p.Host.ToLowerInvariant().Contains(term) ||
                p.RolesSummary.ToLowerInvariant().Contains(term))
            {
                FilteredPrincipals.Add(p);
            }
        }
    }

    private void ApplyTableFilter()
    {
        string term = TableFilterText?.Trim().ToLowerInvariant() ?? string.Empty;
        FilteredTablePrivileges.Clear();
        foreach (var t in AllTablePrivileges)
        {
            if (string.IsNullOrEmpty(term) || t.TableName.ToLowerInvariant().Contains(term))
            {
                FilteredTablePrivileges.Add(t);
            }
        }
    }

    [RelayCommand]
    public void StartNewUser()
    {
        _suppressRebuild = true;
        SelectedPrincipal = null;
        IsEditMode = false;
        AccountKind = DatabaseAccountKind.UserWithLogin;
        Username = string.Empty;
        Password = string.Empty;
        ConfirmPassword = string.Empty;
        Host = "%";
        ExistingGrantsSummary = string.Empty;
        HasExistingGrantsSummary = false;
        WithGrantOption = false;
        ScopeMode = PermissionScopeMode.EntireDatabase;
        ApplyPresetFlags(DatabaseAccessPreset.ReadOnly);
        _suppressRebuild = false;

        MobilePane = "Editor";
        RebuildSqlPreview();
    }

    partial void OnSelectedPrincipalChanged(DatabasePrincipalInfo? value)
    {
        if (_suppressRebuild || value == null) return;
        _ = LoadPrincipalForEditAsync(value);
    }

    private async Task LoadPrincipalForEditAsync(DatabasePrincipalInfo principal)
    {
        if (SelectedConnection == null) return;
        string connKey = SelectedConnection.Key;

        IsLoading = true;
        StatusMessage = null;
        IsStatusOk = null;
        try
        {
            var snapshot = await Task.Run(() =>
                DatabaseUserService.Instance.GetPrincipalPermissionsAsync(
                    principal.Name,
                    principal.Host,
                    connKey));

            if (!ReferenceEquals(SelectedPrincipal, principal) ||
                SelectedConnection == null ||
                !SelectedConnection.Key.Equals(connKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _suppressRebuild = true;
            try
            {
                IsEditMode = true;
                Username = principal.Name;
                Host = string.IsNullOrWhiteSpace(principal.Host) ? "%" : principal.Host;
                Password = string.Empty;
                ConfirmPassword = string.Empty;
                WithGrantOption = false;
                AccountKind = principal.PrincipalType.Equals("Role", StringComparison.OrdinalIgnoreCase) && SupportsRoleAccountKind
                    ? DatabaseAccountKind.RoleOnly
                    : DatabaseAccountKind.UserWithLogin;

                foreach (var dbOpt in TargetDatabases)
                {
                    dbOpt.IsSelected = dbOpt.IsCurrent;
                }

                ScopeMode = PermissionScopeMode.EntireDatabase;
                SelectedPreset = snapshot.InferredPreset;

                AllowSelect = snapshot.GrantedPrivileges.Contains("SELECT");
                AllowInsert = snapshot.GrantedPrivileges.Contains("INSERT");
                AllowUpdate = snapshot.GrantedPrivileges.Contains("UPDATE");
                AllowDelete = snapshot.GrantedPrivileges.Contains("DELETE");
                AllowExecute = snapshot.GrantedPrivileges.Contains("EXECUTE");
                AllowCreate = snapshot.GrantedPrivileges.Contains("CREATE");
                AllowAlter = snapshot.GrantedPrivileges.Contains("ALTER");
                AllowDrop = snapshot.GrantedPrivileges.Contains("DROP");
                AllowIndex = snapshot.GrantedPrivileges.Contains("INDEX");
                AllowReferences = snapshot.GrantedPrivileges.Contains("REFERENCES");

                foreach (var roleOpt in EngineRoleOptions)
                {
                    roleOpt.IsSelected = snapshot.AssignedRoles.Contains(roleOpt.Name, StringComparer.OrdinalIgnoreCase);
                }

                ExistingGrantsSummary = snapshot.RawGrantLines.Count > 0
                    ? string.Join(Environment.NewLine, snapshot.RawGrantLines)
                    : "No explicit grants detected in current database.";
                HasExistingGrantsSummary = true;
            }
            finally
            {
                _suppressRebuild = false;
            }

            MobilePane = "Editor";
            RebuildSqlPreview();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to load permissions for '{principal.DisplayName}': {ex.Message}";
            IsStatusOk = false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void SelectPreset(string presetName)
    {
        if (!Enum.TryParse<DatabaseAccessPreset>(presetName, ignoreCase: true, out var preset))
            return;

        _suppressRebuild = true;
        ApplyPresetFlags(preset);
        _suppressRebuild = false;
        RebuildSqlPreview();
    }

    private void ApplyPresetFlags(DatabaseAccessPreset preset)
    {
        SelectedPreset = preset;

        if (preset == DatabaseAccessPreset.Custom)
        {
            return;
        }

        foreach (var r in EngineRoleOptions) r.IsSelected = false;

        switch (preset)
        {
            case DatabaseAccessPreset.ReadOnly:
                AllowSelect = true;
                AllowInsert = AllowUpdate = AllowDelete = AllowExecute = false;
                AllowCreate = AllowAlter = AllowDrop = AllowIndex = AllowReferences = false;
                SelectEngineRoles("db_datareader");
                break;

            case DatabaseAccessPreset.ReadWrite:
                AllowSelect = AllowInsert = AllowUpdate = AllowDelete = true;
                AllowExecute = true;
                AllowCreate = AllowAlter = AllowDrop = AllowIndex = AllowReferences = false;
                SelectEngineRoles("db_datareader", "db_datawriter");
                break;

            case DatabaseAccessPreset.DeveloperDdl:
                AllowSelect = AllowInsert = AllowUpdate = AllowDelete = AllowExecute = true;
                AllowCreate = AllowAlter = AllowDrop = AllowIndex = AllowReferences = true;
                SelectEngineRoles("db_datareader", "db_datawriter", "db_ddladmin");
                break;

            case DatabaseAccessPreset.AdminOwner:
                AllowSelect = AllowInsert = AllowUpdate = AllowDelete = AllowExecute = true;
                AllowCreate = AllowAlter = AllowDrop = AllowIndex = AllowReferences = true;
                SelectEngineRoles("db_owner", "CREATEDB", "CREATEROLE");
                break;
        }
    }

    private void SelectEngineRoles(params string[] roleNames)
    {
        foreach (var r in EngineRoleOptions)
        {
            if (roleNames.Contains(r.Name, StringComparer.OrdinalIgnoreCase))
            {
                r.IsSelected = true;
            }
        }
    }

    [RelayCommand]
    public void SelectAccountKind(string kind)
    {
        if (IsEditMode) return;

        bool wantsRole = string.Equals(kind, "RoleOnly", StringComparison.OrdinalIgnoreCase);
        AccountKind = wantsRole && SupportsRoleAccountKind
            ? DatabaseAccountKind.RoleOnly
            : DatabaseAccountKind.UserWithLogin;
        RebuildSqlPreview();
    }

    [RelayCommand]
    public void SelectScopeMode(string scope)
    {
        ScopeMode = string.Equals(scope, "SpecificTables", StringComparison.OrdinalIgnoreCase)
            ? PermissionScopeMode.SpecificTables
            : PermissionScopeMode.EntireDatabase;
        RebuildSqlPreview();
    }

    [RelayCommand]
    public void SetHostPreset(string hostValue)
    {
        if (IsEditMode) return;

        if (!string.IsNullOrWhiteSpace(hostValue))
        {
            Host = hostValue.Trim();
        }
    }

    [RelayCommand]
    public void SelectAllDatabases()
    {
        _suppressRebuild = true;
        foreach (var db in TargetDatabases)
        {
            db.IsSelected = true;
        }
        _suppressRebuild = false;
        RebuildSqlPreview();
    }

    [RelayCommand]
    public void SelectCurrentDatabaseOnly()
    {
        _suppressRebuild = true;
        foreach (var db in TargetDatabases)
        {
            db.IsSelected = db.IsCurrent;
        }
        _suppressRebuild = false;
        RebuildSqlPreview();
    }

    [RelayCommand]
    public void SetAllTablesReadOnly()
    {
        _suppressRebuild = true;
        foreach (var tbl in AllTablePrivileges)
        {
            tbl.Select = true;
            tbl.Insert = tbl.Update = tbl.Delete = false;
        }
        _suppressRebuild = false;
        RebuildSqlPreview();
    }

    [RelayCommand]
    public void ClearAllTablePrivileges()
    {
        _suppressRebuild = true;
        foreach (var tbl in AllTablePrivileges)
        {
            tbl.Select = tbl.Insert = tbl.Update = tbl.Delete = false;
        }
        _suppressRebuild = false;
        RebuildSqlPreview();
    }

    [RelayCommand]
    public void TogglePasswordVisibility()
    {
        IsPasswordRevealed = !IsPasswordRevealed;
    }

    // Trigger SQL rebuild on field changes
    partial void OnUsernameChanged(string value) => RebuildSqlPreview();
    partial void OnPasswordChanged(string value) => RebuildSqlPreview();
    partial void OnHostChanged(string value) => RebuildSqlPreview();
    partial void OnTargetSchemaChanged(string value) => RebuildSqlPreview();
    partial void OnCreateServerLoginChanged(bool value) => RebuildSqlPreview();
    partial void OnIncludeDefaultPrivilegesChanged(bool value) => RebuildSqlPreview();
    partial void OnWithGrantOptionChanged(bool value) => RebuildSqlPreview();
    partial void OnReplaceExistingPermissionsChanged(bool value) => RebuildSqlPreview();

    partial void OnAllowSelectChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowInsertChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowUpdateChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowDeleteChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowExecuteChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowCreateChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowAlterChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowDropChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowIndexChanged(bool value) => OnPrivilegeFlagChanged();
    partial void OnAllowReferencesChanged(bool value) => OnPrivilegeFlagChanged();

    private void OnPrivilegeFlagChanged()
    {
        if (_suppressRebuild) return;
        _suppressRebuild = true;
        SelectedPreset = DatabaseAccessPreset.Custom;
        _suppressRebuild = false;
        RebuildSqlPreview();
    }

    private UserManagementRequest BuildRequest()
    {
        var selectedDbs = TargetDatabases
            .Where(d => d.IsSelected)
            .Select(d => d.Name)
            .ToList();

        return new UserManagementRequest
        {
            IsEditMode = IsEditMode,
            AccountKind = AccountKind,
            Username = Username?.Trim() ?? string.Empty,
            Password = Password ?? string.Empty,
            Host = string.IsNullOrWhiteSpace(Host) ? "%" : Host.Trim(),
            ActiveConnectionDatabase = SelectedConnection?.Database ?? string.Empty,
            TargetDatabases = selectedDbs,
            Preset = SelectedPreset,
            ScopeMode = ScopeMode,
            AllowSelect = AllowSelect,
            AllowInsert = AllowInsert,
            AllowUpdate = AllowUpdate,
            AllowDelete = AllowDelete,
            AllowExecute = AllowExecute,
            AllowCreate = AllowCreate,
            AllowAlter = AllowAlter,
            AllowDrop = AllowDrop,
            AllowIndex = AllowIndex,
            AllowReferences = AllowReferences,
            CreateServerLogin = CreateServerLogin,
            IncludeDefaultPrivileges = IncludeDefaultPrivileges,
            WithGrantOption = WithGrantOption,
            ReplaceExistingPermissions = ReplaceExistingPermissions,
            TargetSchema = TargetSchema?.Trim() ?? string.Empty,
            SelectedEngineRoles = EngineRoleOptions.Where(r => r.IsSelected).Select(r => r.Name).ToList(),
            TablePrivileges = AllTablePrivileges.Where(t => t.Select || t.Insert || t.Update || t.Delete).Select(t => t.ToSpec()).ToList()
        };
    }

    public void RebuildSqlPreview()
    {
        if (_suppressRebuild) return;
        if (!HasConnection)
        {
            GeneratedSqlPreview = "-- Connect to a database server (MSSQL, PostgreSQL, or MySQL) first.";
            return;
        }

        GeneratedSqlPreview = DatabaseUserService.Instance.BuildCreateOrUpdateSql(ActiveDatabaseType, BuildRequest());
    }

    [RelayCommand]
    public async Task ApplyAsync()
    {
        if (SelectedConnection == null || !IsSupportedEngine)
        {
            StatusMessage = "Select an active MSSQL, PostgreSQL, or MySQL connection first.";
            IsStatusOk = false;
            return;
        }

        if (string.IsNullOrWhiteSpace(Username))
        {
            StatusMessage = "Username or role name is required.";
            IsStatusOk = false;
            return;
        }

        if (!IsEditMode && IsUserAccountKind && string.IsNullOrEmpty(Password) &&
            !(IsMssql && !CreateServerLogin))
        {
            StatusMessage = "Please enter a password for the new user.";
            IsStatusOk = false;
            return;
        }

        if (IsUserAccountKind && !string.IsNullOrEmpty(Password) && Password != ConfirmPassword)
        {
            StatusMessage = "Password and Confirm Password do not match.";
            IsStatusOk = false;
            return;
        }

        string connKey = SelectedConnection.Key;
        bool wasCreateMode = !IsEditMode;

        IsExecuting = true;
        StatusMessage = null;
        IsStatusOk = null;

        try
        {
            string sql = DatabaseUserService.Instance.BuildCreateOrUpdateSql(ActiveDatabaseType, BuildRequest());
            GeneratedSqlPreview = sql;

            var result = await Task.Run(() =>
                DatabaseUserService.Instance.ExecuteUserScriptAsync(sql, connKey));

            StatusMessage = result.Message;
            IsStatusOk = result.Success;

            if (result.Success)
            {
                if (wasCreateMode)
                {
                    _suppressRebuild = true;
                    try
                    {
                        IsEditMode = true;
                        Password = string.Empty;
                        ConfirmPassword = string.Empty;
                    }
                    finally
                    {
                        _suppressRebuild = false;
                    }
                    RebuildSqlPreview();
                }

                await LoadPrincipalsOnlyAsync(connKey);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Operation failed: {ex.Message}";
            IsStatusOk = false;
        }
        finally
        {
            IsExecuting = false;
        }
    }

    private async Task LoadPrincipalsOnlyAsync(string sessionKey)
    {
        var list = await Task.Run(() => DatabaseUserService.Instance.GetPrincipalsAsync(sessionKey));
        AllPrincipals.Clear();
        foreach (var p in list)
        {
            AllPrincipals.Add(p);
        }
        ApplyPrincipalFilter();
    }

    [RelayCommand]
    public void RequestDeletePrincipal(DatabasePrincipalInfo? principal)
    {
        var target = principal ?? SelectedPrincipal;
        if (target == null || SelectedConnection == null || !IsSupportedEngine) return;

        string connKey = SelectedConnection.Key;
        string sql = DatabaseUserService.Instance.BuildDropUserSql(
            ActiveDatabaseType,
            target.Name,
            target.Host,
            isRole: target.PrincipalType.Equals("Role", StringComparison.OrdinalIgnoreCase),
            dropServerLogin: false,
            targetDatabases: TargetDatabases.Where(d => d.IsSelected).Select(d => d.Name),
            activeDatabase: SelectedConnection.Database);

        async void ExecuteDrop()
        {
            if (IsExecuting) return;
            IsExecuting = true;
            try
            {
                var res = await Task.Run(() =>
                    DatabaseUserService.Instance.ExecuteUserScriptAsync(sql, connKey));
                StatusMessage = res.Success ? $"Removed '{target.DisplayName}'." : res.Message;
                IsStatusOk = res.Success;
                if (res.Success)
                {
                    await LoadPrincipalsOnlyAsync(connKey);
                    StartNewUser();
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to delete '{target.DisplayName}': {ex.Message}";
                IsStatusOk = false;
            }
            finally
            {
                IsExecuting = false;
            }
        }

        if (RequestConfirmationCallback != null)
        {
            RequestConfirmationCallback.Invoke(
                "Delete Database User?",
                $"This will permanently drop '{target.DisplayName}' using:\n{sql}",
                target.DisplayName,
                ExecuteDrop);
        }
        else
        {
            ExecuteDrop();
        }
    }

    [RelayCommand]
    public void OpenSqlInEditor()
    {
        string sql = string.IsNullOrWhiteSpace(GeneratedSqlPreview)
            ? DatabaseUserService.Instance.BuildCreateOrUpdateSql(ActiveDatabaseType, BuildRequest())
            : GeneratedSqlPreview;

        string title = string.IsNullOrWhiteSpace(Username) ? "User Permissions.sql" : $"User_{Username.Trim()}.sql";
        OpenSqlInEditorCallback?.Invoke(title, sql);
        IsOpen = false;
    }

    [RelayCommand]
    public async Task CopySqlAsync()
    {
        if (string.IsNullOrWhiteSpace(GeneratedSqlPreview)) return;

        if (await ClipboardService.CopyTextAsync(GeneratedSqlPreview))
        {
            StatusMessage = "Generated SQL copied to clipboard.";
            IsStatusOk = true;
        }
    }
}
