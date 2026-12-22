using Quell.Models;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class ExpandedCoverageViewModelTests
{
    [Fact]
    public void SettingsModalViewModel_AllCategoriesBundlesModelsPresetsColorsAndBrushes_WorkCorrectly()
    {
        var vm = new SettingsModalViewModel();

        // Categories
        foreach (var cat in new[] { "Appearance", "Table", "Customization", "Shortcuts", "Performance", "Terminal" })
        {
            vm.SelectCategoryCommand.Execute(cat);
            Assert.Equal(cat, vm.SelectedCategory);
        }
        Assert.True(vm.IsTerminalCategory);

        // Themes & keyword colors
        foreach (var theme in new[] { "Light", "Dark", "System" })
            vm.SelectThemeCommand.Execute(theme);
        Assert.True(vm.IsSystemTheme);

        foreach (var color in new[] { "Blue", "Green", "Purple", "Amber", "Rose", "Cyan" })
            vm.SelectKeywordColorCommand.Execute(color);
        Assert.True(vm.IsCyanKeyword);
        Assert.NotNull(vm.CurrentKeywordBrush);

        // Panel bundles
        foreach (var bundle in new[] { "slate", "midnight", "monokai", "solarized", "emerald", "violet", "paper", "default" })
            vm.ApplyPanelBundleCommand.Execute(bundle);

        // Panel individual color commands
        vm.SelectEditorBackgroundCommand.Execute("#1E293B");
        vm.SelectEditorForegroundCommand.Execute("#F8FAFC");
        vm.SelectSidebarBackgroundCommand.Execute("#0F172A");
        vm.SelectSidebarHeaderBackgroundCommand.Execute("#111827");
        vm.SelectSidebarItemHoverBackgroundCommand.Execute("#1F2937");
        vm.SelectSidebarTextColorCommand.Execute("#E2E8F0");
        vm.SelectSidebarBorderColorCommand.Execute("#334155");
        vm.SelectButtonAccentColorCommand.Execute("#2563EB");
        vm.SelectButtonBackgroundColorCommand.Execute("#1D4ED8");
        vm.SelectButtonTextColorCommand.Execute("#FFFFFF");
        vm.SelectButtonBorderColorCommand.Execute("#3B82F6");
        vm.SelectBorderColorCommand.Execute("#475569");
        vm.SelectSplitterColorCommand.Execute("#64748B");
        vm.SelectTerminalBackgroundCommand.Execute("#09090B");
        vm.SelectTerminalForegroundCommand.Execute("#FAFAFA");
        vm.ToggleLineNumbersCommand.Execute(null);
        Assert.False(vm.EditorShowLineNumbers);

        // Load & apply Color Maker across all targets
        foreach (var target in vm.ColorMakerTargets)
        {
            vm.ColorMakerSelectedTarget = target;
            vm.LoadIntoColorMakerCommand.Execute(target);
            vm.SetColorMakerHexCommand.Execute("#3B82F6");
            vm.ApplyColorMakerToTargetCommand.Execute(null);
        }
        Assert.Equal("RGB(59, 130, 246)", vm.ColorMakerRgbText);
        Assert.NotNull(vm.ColorMakerPreviewBrush);

        // Read preview brushes to ensure zero null/parse exceptions
        Assert.NotNull(vm.PreviewEditorBackgroundBrush);
        Assert.NotNull(vm.PreviewEditorForegroundBrush);
        Assert.NotNull(vm.PreviewSidebarBackgroundBrush);
        Assert.NotNull(vm.PreviewButtonAccentBrush);
        Assert.NotNull(vm.PreviewTerminalBackgroundBrush);
        Assert.NotNull(vm.PreviewTableBackgroundBrush);

        // Table UI models, presets, striping, grid modes, color selectors, sizing
        foreach (var model in new[] { "excelclassic", "excelmodern", "minimalistflat", "compactdata", "highcontrast", "default" })
            vm.ApplyTableUiModelCommand.Execute(model);

        foreach (var preset in new[] { "excel", "darkpro", "compact", "comfortable", "highcontrast", "default" })
            vm.ApplyTablePresetCommand.Execute(preset);

        foreach (var mode in new[] { "Rows", "Columns", "None" })
            vm.SetTableStripingModeCommand.Execute(mode);
        Assert.True(vm.IsNoStriping);

        foreach (var grid in new[] { "All", "Horizontal", "Vertical", "None" })
            vm.SetTableGridLinesModeCommand.Execute(grid);
        Assert.True(vm.IsGridNone);

        vm.ToggleTableGridLinesCommand.Execute(null);
        vm.ToggleTableAlternatingRowsCommand.Execute(null);
        vm.IncreaseTableRowHeightCommand.Execute(null);
        vm.DecreaseTableRowHeightCommand.Execute(null);
        vm.IncreaseTableCellFontSizeCommand.Execute(null);
        vm.DecreaseTableCellFontSizeCommand.Execute(null);

        vm.SelectTableBackgroundCommand.Execute("#111111");
        vm.SelectTableAlternatingRowColorCommand.Execute("#222222");
        vm.SelectTableCellTextColorCommand.Execute("#EEEEEE");
        vm.SelectTableHeaderBackgroundCommand.Execute("#333333");
        vm.SelectTableHeaderTextColorCommand.Execute("#FFFFFF");
        vm.SelectTableGutterBackgroundCommand.Execute("#444444");
        vm.TableGutterTextColor = "#DDDDDD";
        vm.SelectTableGridLinesColorCommand.Execute("#555555");
        vm.SelectTableSelectionColorCommand.Execute("#2563EB");

        vm.ResetPanelCustomizationCommand.Execute(null);
        vm.ResetTableCustomizationCommand.Execute(null);

        // Shortcuts category filters & cancel edit & reset all
        foreach (var scCat in new[] { "All", "Query & Execution", "File & Editor", "Panels & View" })
            vm.FilterShortcutsByCategoryCommand.Execute(scCat);
        Assert.True(vm.IsPanelsShortcutsCategory);

        var item = new ShortcutItem { Id = "S1", Name = "Format", Category = "File & Editor", DefaultGesture = "Ctrl+K", CurrentGesture = "Ctrl+L" };
        vm.Shortcuts.Add(item);
        vm.StartEditShortcutCommand.Execute(item);
        Assert.True(item.IsEditing);
        vm.CancelEditShortcutCommand.Execute(item);
        Assert.False(item.IsEditing);

        vm.SelectRenderingModeCommand.Execute("GPU");
        Assert.True(vm.IsGpuRenderingMode);
        vm.SelectRenderingModeCommand.Execute("Auto");
        Assert.True(vm.IsAutoRenderingMode);
        Assert.False(string.IsNullOrWhiteSpace(vm.EffectiveModeDescription));

        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task UserManagementModalViewModel_AllEnginesPresetsRolesAndDelete_WorkCorrectly()
    {
        var vm = new UserManagementModalViewModel();

        // Unsupported SQLite
        vm.SelectedConnection = new ConnectionSessionOption { Key = "sq", DisplayName = "local.db", DatabaseType = DatabaseType.SQLite, Database = "main" };
        Assert.True(vm.IsUnsupportedEngine);
        Assert.False(vm.IsSupportedEngine);

        // MSSQL presets & account kinds
        vm.SelectedConnection = new ConnectionSessionOption { Key = "ms", DisplayName = "Sales", DatabaseType = DatabaseType.MSSQL, Database = "Sales" };
        Assert.True(vm.IsMssql);
        Assert.True(vm.SupportsRoleAccountKind);
        vm.Username = "analyst";
        vm.Password = "Str0ng!1";
        vm.ConfirmPassword = "Str0ng!1";

        foreach (var preset in new[] { "ReadOnly", "ReadWrite", "DeveloperDdl", "AdminOwner", "Custom" })
        {
            vm.SelectPresetCommand.Execute(preset);
            vm.RebuildSqlPreview();
            Assert.NotEmpty(vm.GeneratedSqlPreview);
        }

        vm.SelectAccountKindCommand.Execute("RoleOnly");
        Assert.True(vm.IsRoleAccountKind);
        Assert.False(vm.ShowPasswordInputs);

        vm.SelectAccountKindCommand.Execute("UserWithLogin");
        Assert.True(vm.IsUserAccountKind);
        Assert.True(vm.ShowPasswordInputs);

        // Databases, engine roles & table privileges
        vm.TargetDatabases.Add(new SelectableDatabaseOption { Name = "Sales", IsCurrent = true, IsSelected = false });
        vm.TargetDatabases.Add(new SelectableDatabaseOption { Name = "Archive", IsCurrent = false, IsSelected = false });
        vm.SelectAllDatabasesCommand.Execute(null);
        Assert.All(vm.TargetDatabases, d => Assert.True(d.IsSelected));
        vm.SelectCurrentDatabaseOnlyCommand.Execute(null);
        Assert.True(vm.TargetDatabases[0].IsSelected);
        Assert.False(vm.TargetDatabases[1].IsSelected);

        vm.AllTablePrivileges.Add(new TablePrivilegeItemViewModel { TableName = "dbo.Users", TableType = "TABLE" });
        vm.AllTablePrivileges.Add(new TablePrivilegeItemViewModel { TableName = "dbo.Orders", TableType = "TABLE" });
        vm.SetAllTablesReadOnlyCommand.Execute(null);
        Assert.All(vm.AllTablePrivileges, t => Assert.True(t.Select && !t.Insert));
        vm.ClearAllTablePrivilegesCommand.Execute(null);
        Assert.All(vm.AllTablePrivileges, t => Assert.False(t.Select || t.Insert || t.Update || t.Delete));

        vm.TableFilterText = "Order";
        Assert.Single(vm.FilteredTablePrivileges);

        // Validation: missing username
        vm.Username = "   ";
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.False(vm.IsStatusOk);

        // Validation: missing password on new login user
        vm.Username = "new_user";
        vm.Password = "";
        vm.ConfirmPassword = "";
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.False(vm.IsStatusOk);

        // Toggle password visibility
        vm.TogglePasswordVisibilityCommand.Execute(null);
        Assert.True(vm.IsPasswordRevealed);

        // RequestDeletePrincipal confirmation callback
        string? confirmTitle = null;
        vm.RequestConfirmationCallback = (title, _, _, _) => confirmTitle = title;
        vm.RequestDeletePrincipalCommand.Execute(new DatabasePrincipalInfo { Name = "old_user" });
        Assert.NotNull(confirmTitle);

        // MySQL
        vm.SelectedConnection = new ConnectionSessionOption { Key = "my", DisplayName = "shop", DatabaseType = DatabaseType.MySQL, Database = "shop" };
        Assert.True(vm.IsMySql);
        vm.SetHostPresetCommand.Execute("%");
        Assert.Equal("%", vm.Host);
        vm.RebuildSqlPreview();
        Assert.Contains("new_user", vm.GeneratedSqlPreview);
    }

    [Fact]
    public async Task QueryResultTableViewModel_DeleteDropCopyAndMetadataHelpers_FullCoverage()
    {
        var vm = new QueryResultTableViewModel();
        var r1 = new QueryResultRow();
        r1["Id"] = "1";
        r1["OrderId"] = "100";
        r1["Name"] = "Alice";
        r1["Email"] = "alice@example.com";

        var r2 = new QueryResultRow();
        r2["Id"] = "2";
        r2["OrderId"] = "101";
        r2["Name"] = "Bob";
        r2["Email"] = "NULL";

        var schema = new TableSchemaDetail(
            "dbo",
            "Orders",
            "TABLE",
            DatabaseType.MSSQL,
            [
                new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "INT", IsPrimaryKey = true, IsNullable = false, IsIdentity = true },
                new ColumnMetadata { Ordinal = 2, Name = "OrderId", DataType = "INT", IsPrimaryKey = true, IsNullable = false },
                new ColumnMetadata { Ordinal = 3, Name = "Name", DataType = "NVARCHAR", MaxLength = 100, IsNullable = true },
                new ColumnMetadata { Ordinal = 4, Name = "Email", DataType = "VARCHAR", MaxLength = 200, IsForeignKey = true }
            ],
            ["Id", "OrderId"],
            [new ForeignKeyRelation { ColumnName = "Email", TargetTable = "Users", TargetColumn = "Email" }]);

        vm.CurrentTableName = "dbo.Orders";
        vm.CurrentDatabaseType = DatabaseType.MSSQL;
        vm.IsConnectedToDatabase = true;
        vm.PrepareTableSchema(schema);
        vm.SetResults(["Id", "OrderId", "Name", "Email"], [r1, r2], "4 ms");

        // Composite PK WHERE clause
        var compositeWhere = vm.BuildWhereClause(r1, DatabaseType.MSSQL);
        Assert.Contains("[Id] = 1", compositeWhere);
        Assert.Contains("[OrderId] = 100", compositeWhere);

        // Tooltips for PK / FK / regular
        Assert.Contains("Primary", vm.GetColumnHeaderTooltip("Id"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FK -> Users", vm.GetColumnHeaderTooltip("Email"), StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(vm.GetColumnHeaderTooltip("Name")));

        // Copy callbacks
        var copiedCell = 0;
        var copiedRow = 0;
        vm.CopySelection = () => { copiedCell++; return "val"; };
        vm.CopyFocusedRow = () => { copiedRow++; return "row"; };
        vm.CopyCellCommand.Execute(null);
        vm.CopyRowCommand.Execute(null);
        Assert.Equal(1, copiedCell);
        Assert.Equal(1, copiedRow);

        // Edit modal integration
        vm.SelectedRow = r1;
        vm.OpenEditCell(r1, "Name");
        Assert.True(vm.EditCellModal.IsOpen);
        vm.EditCellModal.CancelCommand.Execute(null);

        // Generated SQL helpers
        var insertedQueries = new List<string>();
        vm.InsertQueryToEditorCallback = q => insertedQueries.Add(q);
        vm.GetSelectedColumnsCallback = () => ["Name"];
        vm.SelectedRow = r1;
        vm.GenerateUpdateQuery();
        Assert.True(vm.EditCellModal.IsOpen);
        vm.EditCellModal.CancelCommand.Execute(null);
        vm.GenerateDeleteQuery();
        Assert.Contains(insertedQueries, q => q.Contains("DELETE FROM"));

        // Single delete & drop columns execution
        var ran = new List<string>();
        vm.ExecuteQueryCallback = sql => { ran.Add(sql); return Task.FromResult(true); };
        await vm.ExecuteDeleteAsync(r2, vm.BuildDeleteQuery(r2));
        Assert.Single(vm.Rows);

        await vm.ExecuteDropColumnsAsync(["Name"], vm.BuildDropColumnsQuery(["Name"]));
        Assert.NotNull(vm.LastColumns);
        Assert.DoesNotContain("Name", vm.LastColumns!);
        Assert.Contains(ran, s => s.Contains("DROP COLUMN [Name]"));

        // Confirm callback on DeleteRow / DeleteColumns
        var confirmCalls = 0;
        vm.RequestConfirmation = (_, _, _, onConfirm) => { confirmCalls++; onConfirm(); };
        vm.DeleteRow(r1);
        vm.DeleteRows([r1]);
        vm.DeleteColumns(["Email"]);
        Assert.Equal(3, confirmCalls);

        // Cancel & Refresh & DismissMessage
        var cancelled = false;
        vm.CancelQueryCallback = () => cancelled = true;
        vm.CancelQueryCommand.Execute(null);
        Assert.True(cancelled);

        var refreshed = false;
        vm.RefreshCallback = () => { refreshed = true; return Task.CompletedTask; };
        await vm.Refresh();
        Assert.True(refreshed);

        vm.LastQueryMessage = "msg";
        vm.HasLastQueryMessage = true;
        vm.DismissMessageCommand.Execute(null);
        Assert.False(vm.HasLastQueryMessage);

        // Fallback WHERE clause with no PK / no ID / all empty must safely return 1 = 0 (never 1 = 1)
        vm.ClearMetadata();
        var emptyRow = new QueryResultRow();
        Assert.Equal("1 = 0", vm.BuildWhereClause(emptyRow, DatabaseType.SQLite));

        // Multi-row multi-col paste
        vm.CurrentTableName = "Users";
        vm.SetTableMetadata(["Id"], []);
        var p1 = new QueryResultRow();
        p1["Id"] = "1";
        p1["A"] = "old1";
        p1["B"] = "old2";
        var p2 = new QueryResultRow();
        p2["Id"] = "2";
        p2["A"] = "old3";
        p2["B"] = "old4";
        vm.SetResults(["Id", "A", "B"], [p1, p2], "1 ms");
        vm.GetClipboardTextCallback = () => Task.FromResult<string?>("n1\tn2\nn3\tn4");
        vm.ResolvePasteTargetsCallback = (_, _) =>
        [
            new PasteCellSlot(p1, "A", 0, 0),
            new PasteCellSlot(p1, "B", 0, 1),
            new PasteCellSlot(p2, "A", 1, 0),
            new PasteCellSlot(p2, "B", 1, 1)
        ];
        await vm.PasteCellCommand.ExecuteAsync(null);
        Assert.Equal("n1", p1["A"]);
        Assert.Equal("n4", p2["B"]);
    }

    [Fact]
    public void TerminalViewModel_AndSessionBadges_CoverAllBranches()
    {
        var badges = new Dictionary<string, string>
        {
            ["PowerShell"] = "PowerShell",
            ["Cmd"] = "CMD",
            ["GitBash"] = "Bash",
            ["Bash"] = "Bash",
            ["Zsh"] = "Zsh",
            ["Database"] = "DB CLI"
        };
        foreach (var (icon, _) in badges)
        {
            var s = new TerminalSessionViewModel { IconKey = icon, Title = icon };
            Assert.False(string.IsNullOrWhiteSpace(s.ShellBadge));
        }

        var vm = new TerminalViewModel();
        vm.InitializeShells();

        // UpdateConnectionContext across all 4 DB types
        vm.UpdateConnectionContext(new DatabaseConnectionConfig { DatabaseType = DatabaseType.MSSQL, Database = "master", Server = "localhost" });
        Assert.True(vm.HasActiveConnection);
        vm.UpdateConnectionContext(new DatabaseConnectionConfig { DatabaseType = DatabaseType.MySQL, Database = "shop", Server = "localhost" });
        vm.UpdateConnectionContext(new DatabaseConnectionConfig { DatabaseType = DatabaseType.SQLite, FilePath = @"C:\db\local.db" });
        vm.UpdateConnectionContext(new DatabaseConnectionConfig { DatabaseType = DatabaseType.PostgreSQL, Database = "pg", Server = "localhost" });

        // LaunchDatabaseCli with config creates DB session (or error state if CLI missing)
        vm.LaunchDatabaseCliCommand.Execute(new DatabaseConnectionConfig { DatabaseType = DatabaseType.PostgreSQL, Database = "pg", Server = "localhost" });
        Assert.NotNull(vm.ActiveSession);

        // SendTextToActiveTerminal auto-creates session if empty
        vm.CloseSessionCommand.Execute(vm.ActiveSession);
        Assert.Null(vm.ActiveSession);
        vm.SendTextToActiveTerminal("SELECT 1;");
        Assert.NotNull(vm.ActiveSession);

        // Trigger restart event on active session
        vm.ActiveSession!.RestartSessionCommand.Execute(null);
        Assert.NotNull(vm.ActiveSession);
    }

    [Fact]
    public async Task SidebarTreeNodes_TableAndConnectionCommands_InvokeAllCallbacks()
    {
        var dbNode = new DatabaseConnectionTreeNode(new ConnectionRecord
        {
            Id = 99,
            Server = "srv",
            Port = 5432,
            DatabaseName = "app",
            DatabaseType = DatabaseType.PostgreSQL
        });

        var refreshed = false;
        var deleted = false;
        var disconnected = false;
        dbNode.RefreshAction = _ => { refreshed = true; return Task.CompletedTask; };
        dbNode.DeleteAction = _ => { deleted = true; return Task.CompletedTask; };
        dbNode.DisconnectAction = _ => { disconnected = true; return Task.CompletedTask; };

        await dbNode.RefreshCommand.ExecuteAsync(null);
        await dbNode.DeleteCommand.ExecuteAsync(null);
        await dbNode.DisconnectCommand.ExecuteAsync(null);
        Assert.True(refreshed && deleted && disconnected);

        Assert.Equal("DISCONNECTED", dbNode.StatusBadgeText);
        dbNode.IsConnected = true;
        Assert.Equal("CONNECTED", dbNode.StatusBadgeText);
        dbNode.IsActive = true;
        Assert.Equal("ACTIVE", dbNode.StatusBadgeText);

        var tbl = new TableTreeNode(new TableMetadata { SchemaName = "public", TableName = "orders", TableType = "TABLE", RowCount = 50 }, dbNode);
        var executed = false;
        var opened = false;
        var viewed = false;
        var diagrammed = false;
        var truncated = false;
        string? scriptMode = null;

        tbl.ExecuteAction = _ => { executed = true; return Task.CompletedTask; };
        tbl.OpenTableDataAction = _ => { opened = true; return Task.CompletedTask; };
        tbl.ViewStructureAction = _ => { viewed = true; return Task.CompletedTask; };
        tbl.ShowInDiagramAction = _ => { diagrammed = true; return Task.CompletedTask; };
        tbl.TruncateTableAction = _ => { truncated = true; return Task.CompletedTask; };
        tbl.GenerateScriptAction = (_, m) => { scriptMode = m; return Task.CompletedTask; };

        await tbl.ExecuteTop100Command.ExecuteAsync(null);
        await tbl.OpenTableDataCommand.ExecuteAsync(null);
        await tbl.ViewStructureCommand.ExecuteAsync(null);
        await tbl.ShowInDiagramCommand.ExecuteAsync(null);
        await tbl.TruncateTableCommand.ExecuteAsync(null);
        await tbl.GenerateScriptCommand.ExecuteAsync("CREATE");

        Assert.True(executed && opened && viewed && diagrammed && truncated);
        Assert.Equal("CREATE", scriptMode);

        tbl.UpdateMetadata(new TableMetadata { SchemaName = "public", TableName = "orders", TableType = "TABLE", RowCount = 2000 });
        Assert.True(tbl.HasRowCount);
        Assert.Equal("2k", tbl.Table.FormattedRowCount);

        var folder = new FolderTreeNode("Tables", dbNode);
        var before = folder.IsExpanded;
        folder.ToggleExpandCommand.Execute(null);
        Assert.Equal(!before, folder.IsExpanded);

        dbNode.UpdateRecord(new ConnectionRecord { Id = 99, Server = "srv2", Port = 5433, DatabaseName = "app2", DatabaseType = DatabaseType.MySQL });
        Assert.Equal("srv2", dbNode.Server);
        Assert.Equal(5433, dbNode.Port);
        Assert.Equal(DatabaseType.MySQL, dbNode.DatabaseType);
    }

    [Fact]
    public async Task SidebarViewModel_MoreSavedQueryAndHistoryWorkflows_WorkCorrectly()
    {
        await DatabaseStorageService.Instance.InitializeAsync();
        var vm = new SidebarViewModel();

        // Cancel flows
        vm.BeginCreateFolderCommand.Execute(null);
        vm.CancelCreateFolderCommand.Execute(null);
        Assert.False(vm.IsCreatingFolder);

        vm.BeginCreateSavedQueryCommand.Execute(null);
        vm.CancelCreateSavedQueryCommand.Execute(null);
        Assert.False(vm.IsCreatingSavedQuery);

        // QuickSaveQueryAsync
        await vm.QuickSaveQueryAsync("SELECT * FROM Users WHERE Active = 1;", "Query 1.sql");
        Assert.Contains(vm.UnfiledSavedQueries, q => q.QueryText.Contains("Active = 1"));

        var saved = vm.UnfiledSavedQueries.First(q => q.QueryText.Contains("Active = 1"));
        vm.SelectSavedQueryItemCommand.Execute(saved);
        Assert.Same(saved, vm.SelectedSavedQuery);

        (string Title, string Sql)? openedTab = null;
        vm.OpenQueryInNewTab = (title, sql) => openedTab = (title, sql);
        vm.OpenSavedQueryInNewTabCommand.Execute(saved);
        Assert.Equal(saved.QueryText, openedTab?.Sql);

        // History workflows
        await DatabaseStorageService.Instance.SaveQueryHistoryAsync("SELECT 999;", "2 ms", 1, "Success", "db1");
        await vm.RefreshHistoryAsync();
        var entry = vm.GroupedHistoryItems.SelectMany(g => g.Items).First(h => h.QueryText == "SELECT 999;");
        vm.SelectHistoryEntryCommand.Execute(entry);
        Assert.Same(entry, vm.SelectedHistoryEntry);

        vm.OpenHistoryInTabCommand.Execute(entry);
        Assert.Equal("SELECT 999;", openedTab?.Sql);

        string? rerun = null;
        vm.ExecuteQueryInEditor = sql => { rerun = sql; return Task.CompletedTask; };
        await vm.RunHistoryAgainCommand.ExecuteAsync(entry);
        Assert.Equal("SELECT 999;", rerun);

        await vm.SaveHistoryEntryCommand.ExecuteAsync(entry);
        Assert.True(vm.IsSavedQueriesTab);

        // Cleanup created saved queries
        foreach (var q in vm.UnfiledSavedQueries.Where(x => x.QueryText is "SELECT 999;" or "SELECT * FROM Users WHERE Active = 1;").ToList())
            await vm.DeleteSavedQueryItemCommand.ExecuteAsync(q);
    }
}
