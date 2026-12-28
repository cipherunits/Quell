using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Quell.Components;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.Services.DryRun;
using Quell.Tests.Components;
using Quell.ViewModels;
using Quell.Views;

namespace Quell.Tests.ViewModels;

/// <summary>
/// Comprehensive end-to-end and UI-runtime regression tests for executing SQL queries,
/// clearing/replacing queries in the editor, and reliably displaying query results in the
/// Avalonia DataGrid across sequential runs, zero-row results, errors, filters, multi-statement
/// batches, duplicate/special column names, tabs, and concurrent re-executions.
/// </summary>
[Collection("GlobalState")]
public sealed class QueryExecutionAndResultDisplayTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_query_exec");
    private readonly string _dbPath;

    public QueryExecutionAndResultDisplayTests()
    {
        _dbPath = _temp.GetPath("query_exec.db");
        TestDatabaseFactory.CreateSampleRelationalSqliteDb(_dbPath);
    }

    public void Dispose()
    {
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        SqlKeywordsService.Instance.ClearActiveTables();
        _temp.Dispose();
    }

    private async Task<(MainViewModel Vm, string SessionKey)> CreateConnectedMainViewModelAsync()
    {
        await DatabaseSessionService.Instance.DisconnectAllAsync();
        DatabaseMetadataService.Instance.ClearAllCaches();
        SqlKeywordsService.Instance.ClearActiveTables();

        var cfg = new DatabaseConnectionConfig
        {
            Id = 7101,
            DatabaseType = DatabaseType.SQLite,
            FilePath = _dbPath,
            Database = "query_exec"
        };

        var connRes = await DatabaseSessionService.Instance.ConnectAsync(cfg);
        Assert.True(connRes.Success, connRes.Message);

        var vm = new MainViewModel
        {
            SuppressDryRunSuggestion = true
        };
        vm.SelectedTargetDatabase = new TargetDatabaseItem
        {
            ConnectionId = cfg.Id,
            Key = cfg.ConnectionKey,
            DatabaseType = DatabaseType.SQLite,
            DisplayName = "query_exec.db",
            Server = _dbPath,
            DatabaseName = "query_exec",
            IsConnected = true
        };

        return (vm, cfg.ConnectionKey);
    }

    private static void RealizeAndLayout(Control control, double width = 1200, double height = 750)
    {
        if (control is TemplatedControl tc)
        {
            tc.ApplyTemplate();
        }
        if (control is ContentControl cc)
        {
            cc.Presenter?.UpdateChild();
        }
        if (control is ScrollViewer sv)
        {
            sv.Presenter?.UpdateChild();
        }
        foreach (var child in control.GetVisualChildren().OfType<Control>().ToList())
        {
            RealizeAndLayout(child, width, height);
        }

        control.Measure(new Size(width, height));
        control.Arrange(new Rect(0, 0, width, height));
    }

    private static List<string> ReadVisibleGridCellTexts(DataGrid grid)
    {
        var texts = new List<string>();
        foreach (var row in grid.GetVisualDescendants().OfType<DataGridRow>())
        {
            foreach (var tb in row.GetVisualDescendants().OfType<TextBlock>())
            {
                if (!string.IsNullOrEmpty(tb.Text))
                {
                    texts.Add(tb.Text);
                }
            }
        }
        return texts;
    }

    private static QueryResultRow MakeRow(int idx, params (string Key, string Val)[] pairs)
    {
        var row = new QueryResultRow { RowIndex = idx };
        foreach (var (k, v) in pairs)
        {
            row.SetRawValue(k, v);
        }
        return row;
    }

    [Fact]
    public async Task RunQuery_ClearEditor_RunDifferentTablesSequentially_UpdatesColumnsRowsAndMetadata()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        // Query 1: Users (single PK + FK)
        vm.Editor.SelectedTab!.Text = "SELECT Id, Username, Email, RoleId FROM Users ORDER BY Id;";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal("Results", vm.Footer.SelectedTab);
        Assert.True(vm.Footer.IsVisible);
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);
        Assert.Equal(["Id", "Username", "Email", "RoleId"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Users", vm.SampleQueryResult.CurrentTableName);
        Assert.True(vm.SampleQueryResult.IsColumnPrimaryKey("Id"));
        Assert.True(vm.SampleQueryResult.IsColumnForeignKey("RoleId"));
        Assert.Equal("alice", vm.SampleQueryResult.Rows[0]["Username"]);
        Assert.Equal("NULL", vm.SampleQueryResult.Rows[1]["Email"]);

        // Clear query completely, then run Query 2: OrderItems (composite PK, no FK)
        vm.Editor.SelectedTab.Text = string.Empty;
        vm.Editor.SelectedTab.Text = "SELECT OrderId, LineNo, ProductName, Qty FROM OrderItems ORDER BY LineNo;";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);
        Assert.Equal(["OrderId", "LineNo", "ProductName", "Qty"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("OrderItems", vm.SampleQueryResult.CurrentTableName);
        Assert.True(vm.SampleQueryResult.IsColumnPrimaryKey("OrderId"));
        Assert.True(vm.SampleQueryResult.IsColumnPrimaryKey("LineNo"));
        Assert.False(vm.SampleQueryResult.IsColumnForeignKey("RoleId"));
        Assert.Equal("Widget", vm.SampleQueryResult.Rows[0]["ProductName"]);
        Assert.Equal("Gadget", vm.SampleQueryResult.Rows[1]["ProductName"]);

        // Clear again and run Query 3: Roles (single column projection)
        vm.Editor.SelectedTab.Text = "   ";
        vm.Editor.SelectedTab.Text = "SELECT Name FROM Roles ORDER BY Id;";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["Name"], vm.SampleQueryResult.LastColumns);
        Assert.False(vm.SampleQueryResult.HasPrimaryKey);
        Assert.Equal("Admin", vm.SampleQueryResult.Rows[0]["Name"]);
        Assert.Equal("User", vm.SampleQueryResult.Rows[1]["Name"]);
    }

    [Fact]
    public async Task RunQuery_WithActiveSearchFilterFromFirstQuery_ClearsFilterAndShowsSecondQueryResults()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        // Query 1: Users + filter to 'alice'
        vm.Editor.SelectedTab!.Text = "SELECT Id, Username FROM Users ORDER BY Id;";
        await vm.ExecuteQuery();
        vm.SampleQueryResult.SearchFilter = "alice";
        Assert.Single(vm.SampleQueryResult.Rows);
        Assert.False(vm.SampleQueryResult.ShowNoFilterMatchesState);

        // Filter that matches nothing sets ShowNoFilterMatchesState (not blank void)
        vm.SampleQueryResult.SearchFilter = "nonexistent-value";
        Assert.Empty(vm.SampleQueryResult.Rows);
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);
        Assert.False(vm.SampleQueryResult.HasRows);
        Assert.False(vm.SampleQueryResult.ShowEmptyState);
        Assert.True(vm.SampleQueryResult.ShowNoFilterMatchesState);

        // User deletes Query 1 and executes Query 2 on Roles without clearing the search box manually
        vm.Editor.SelectedTab.Text = string.Empty;
        vm.Editor.SelectedTab.Text = "SELECT Id, Name FROM Roles ORDER BY Id;";
        await vm.ExecuteQuery();

        Assert.Equal(string.Empty, vm.SampleQueryResult.SearchFilter);
        Assert.Equal(2, vm.SampleQueryResult.Rows.Count);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.False(vm.SampleQueryResult.ShowNoFilterMatchesState);
        Assert.Equal("Admin", vm.SampleQueryResult.Rows[0]["Name"]);
        Assert.Equal("User", vm.SampleQueryResult.Rows[1]["Name"]);
    }

    [Fact]
    public async Task RunQuery_ClearSearchFilterCommand_RestoresFilteredOutRows()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        vm.Editor.SelectedTab!.Text = "SELECT Id, Username FROM Users ORDER BY Id;";
        await vm.ExecuteQuery();

        vm.SampleQueryResult.SearchFilter = "zzz_missing";
        Assert.True(vm.SampleQueryResult.ShowNoFilterMatchesState);
        Assert.Empty(vm.SampleQueryResult.Rows);

        vm.SampleQueryResult.ClearSearchFilterCommand.Execute(null);
        Assert.False(vm.SampleQueryResult.ShowNoFilterMatchesState);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(2, vm.SampleQueryResult.Rows.Count);
    }

    [Fact]
    public async Task RunQuery_ZeroRowSelect_ThenNextQueryWithRows_ShowsZeroRowFeedbackAndRecovers()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        // Query 1: 2 rows
        vm.Editor.SelectedTab!.Text = "SELECT Id, Username FROM Users ORDER BY Id;";
        await vm.ExecuteQuery();
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);
        Assert.True(vm.SampleQueryResult.HasRows);

        // Query 2: Valid SELECT returning 0 rows
        vm.Editor.SelectedTab.Text = string.Empty;
        vm.Editor.SelectedTab.Text = "SELECT Id, Username FROM Users WHERE Id = -999;";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.Equal(0, vm.SampleQueryResult.TotalRows);
        Assert.False(vm.SampleQueryResult.HasRows);
        Assert.True(vm.SampleQueryResult.ShowEmptyState);
        Assert.Equal(["Id", "Username"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Query Returned 0 Rows", vm.SampleQueryResult.EmptyStateTitle);
        Assert.Contains("Id, Username", vm.SampleQueryResult.EmptyStateSubtitle);
        Assert.True(vm.SampleQueryResult.HasLastQueryMessage);
        Assert.Contains("0 rows", vm.SampleQueryResult.LastQueryMessage);

        // Query 3: Clear and run another SELECT returning rows
        vm.Editor.SelectedTab.Text = string.Empty;
        vm.Editor.SelectedTab.Text = "SELECT Id, Name FROM Roles ORDER BY Id;";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.False(vm.SampleQueryResult.ShowEmptyState);
        Assert.False(vm.SampleQueryResult.HasLastQueryMessage);
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);
        Assert.Equal(["Id", "Name"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Admin", vm.SampleQueryResult.Rows[0]["Name"]);
    }

    [Fact]
    public async Task RunQuery_SqlError_ThenClearAndRunValidQuery_DisplaysErrorAndRecovers()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        // Query 1: valid
        vm.Editor.SelectedTab!.Text = "SELECT Id, Username FROM Users;";
        await vm.ExecuteQuery();
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);

        // Query 2: syntax/table error
        vm.Editor.SelectedTab.Text = "SELECT * FROM NonExistentTable_999;";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["Error", "TargetDatabase"], vm.SampleQueryResult.LastColumns);
        Assert.Contains("NonExistentTable_999", vm.SampleQueryResult.Rows[0]["Error"], StringComparison.OrdinalIgnoreCase);

        // Query 3: clear and run valid query again
        vm.Editor.SelectedTab.Text = string.Empty;
        vm.Editor.SelectedTab.Text = "SELECT ProductName, Qty FROM OrderItems ORDER BY LineNo;";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["ProductName", "Qty"], vm.SampleQueryResult.LastColumns);
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);
        Assert.Equal("Widget", vm.SampleQueryResult.Rows[0]["ProductName"]);
    }

    [Fact]
    public async Task RunQuery_DmlCommandThenSelect_DisplaysStatusThenUpdatedRows()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        // Query 1: INSERT statement (non-tabular)
        vm.Editor.SelectedTab!.Text = "INSERT INTO Roles (Name, Description) VALUES ('Auditor', 'Read-only auditor');";
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["Status", "Message", "TargetDatabase"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Success", vm.SampleQueryResult.Rows[0]["Status"]);
        Assert.Contains("1 row(s) affected", vm.SampleQueryResult.Rows[0]["Message"]);

        // Query 2: clear and SELECT the newly inserted row
        vm.Editor.SelectedTab.Text = string.Empty;
        vm.Editor.SelectedTab.Text = "SELECT Name, Description FROM Roles WHERE Name = 'Auditor';";
        await vm.ExecuteQuery();

        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Single(vm.SampleQueryResult.Rows);
        Assert.Equal(["Name", "Description"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Auditor", vm.SampleQueryResult.Rows[0]["Name"]);
        Assert.Equal("Read-only auditor", vm.SampleQueryResult.Rows[0]["Description"]);
    }

    [Fact]
    public async Task RunQuery_MultiStatementBatches_ReturnFinalSelectResultSet()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        // Batch 1: DDL + DML + SELECT
        vm.Editor.SelectedTab!.Text = """
            CREATE TEMP TABLE TempBatch (Code TEXT, Amount INT);
            INSERT INTO TempBatch VALUES ('A1', 42);
            SELECT Code, Amount FROM TempBatch;
            """;
        await vm.ExecuteQuery();

        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["Code", "Amount"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("A1", vm.SampleQueryResult.Rows[0]["Code"]);
        Assert.Equal("42", vm.SampleQueryResult.Rows[0]["Amount"]);

        // Batch 2: Multiple SELECT statements -> final SELECT result set is displayed
        vm.Editor.SelectedTab.Text = "SELECT 1 AS FirstResult; SELECT 'SecondValue' AS FinalResult;";
        await vm.ExecuteQuery();

        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["FinalResult"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("SecondValue", vm.SampleQueryResult.Rows[0]["FinalResult"]);
    }

    [Fact]
    public async Task RunQuery_DuplicateAndEmptyColumnNames_DisambiguatesAndPreservesAllValues()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        // JOIN with duplicate 'Id' column
        vm.Editor.SelectedTab!.Text = "SELECT u.Id, u.Username, r.Id, r.Name FROM Users u JOIN Roles r ON u.RoleId = r.Id ORDER BY u.Id;";
        await vm.ExecuteQuery();

        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(2, vm.SampleQueryResult.TotalRows);
        Assert.Equal(["Id", "Username", "Id (2)", "Name"], vm.SampleQueryResult.LastColumns);

        // Distinct values under identical aliases must NEVER overwrite one another
        vm.Editor.SelectedTab.Text = "SELECT 10 AS Id, 20 AS Id, 30 AS id;";
        await vm.ExecuteQuery();

        var cols = vm.SampleQueryResult.LastColumns!;
        Assert.Equal(["Id", "Id (2)", "id (3)"], cols);
        Assert.Equal("10", vm.SampleQueryResult.Rows[0][cols[0]]);
        Assert.Equal("20", vm.SampleQueryResult.Rows[0][cols[1]]);
        Assert.Equal("30", vm.SampleQueryResult.Rows[0][cols[2]]);

        // Unit check for unnamed/whitespace columns
        var unique = DatabaseSessionService.BuildUniqueColumnNames(4, i => i switch
        {
            0 => "",
            1 => "   ",
            2 => "Column1",
            _ => "col"
        });
        Assert.Equal(["Column1", "Column2", "Column1 (2)", "col"], unique);
    }

    [Fact]
    public async Task RunQuery_AcrossMultipleTabsAndClosedTabs_ExecutesActiveTabQueryOnly()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        var tab1 = vm.Editor.Tabs[0];
        var tab2 = vm.Editor.Tabs[1];
        tab1.Text = "SELECT Id, Username FROM Users ORDER BY Id;";
        tab2.Text = "SELECT Id, Name FROM Roles ORDER BY Id;";

        vm.Editor.SelectTab(tab1);
        await vm.ExecuteQuery();
        Assert.Equal(["Id", "Username"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("alice", vm.SampleQueryResult.Rows[0]["Username"]);

        // Switch to Tab 2 and run
        vm.Editor.SelectTab(tab2);
        await vm.ExecuteQuery();
        Assert.Equal(["Id", "Name"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Admin", vm.SampleQueryResult.Rows[0]["Name"]);

        // Close Tab 2 -> Tab 1 becomes active -> clear Tab 1 -> enter OrderItems query -> run
        vm.Editor.CloseTab(tab2);
        Assert.Same(tab1, vm.Editor.SelectedTab);
        tab1.Text = string.Empty;
        tab1.Text = "SELECT ProductName FROM OrderItems ORDER BY LineNo;";
        await vm.ExecuteQuery();

        Assert.Equal(["ProductName"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Widget", vm.SampleQueryResult.Rows[0]["ProductName"]);
    }

    [Fact]
    public async Task RunQuery_DisconnectedDemoMode_RunClearAndSwitchBetweenSampleAndUnknownTables()
    {
        await DatabaseSessionService.Instance.DisconnectAllAsync();
        var vm = new MainViewModel { SuppressDryRunSuggestion = true };
        vm.SelectedTargetDatabase = null;

        vm.Editor.SelectedTab!.Text = "SELECT * FROM dbo.Users;";
        await vm.ExecuteQuery();
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal("Sample DB", vm.SampleQueryResult.TargetDatabaseName);

        vm.Editor.SelectedTab.Text = string.Empty;
        vm.Editor.SelectedTab.Text = "SELECT * FROM Roles;";
        await vm.ExecuteQuery();
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal("Roles", vm.SampleQueryResult.CurrentTableName);

        vm.Editor.SelectedTab.Text = "SELECT * FROM CustomPrivateTable;";
        await vm.ExecuteQuery();
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["Status", "Message"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Not Connected", vm.SampleQueryResult.Rows[0]["Status"]);
    }

    [Fact]
    public async Task RunQuery_ConcurrentCommandExecution_AllowsSupersedingInFlightQuery()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        Assert.True(vm.ExecuteQueryCommand.CanExecute(null));

        vm.Editor.SelectedTab!.Text = "SELECT Id, Username FROM Users ORDER BY Id;";
        var firstTask = vm.ExecuteQueryCommand.ExecuteAsync(null);

        // Command MUST remain executable while a previous query is still unwinding/running
        Assert.True(vm.ExecuteQueryCommand.CanExecute(null));

        vm.Editor.SelectedTab.Text = "SELECT Id, Name FROM Roles ORDER BY Id;";
        var secondTask = vm.ExecuteQueryCommand.ExecuteAsync(null);

        await Task.WhenAll(firstTask, secondTask);

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Equal(["Id", "Name"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("Admin", vm.SampleQueryResult.Rows[0]["Name"]);
    }

    [Fact]
    public async Task RunQuery_WithLeadingCommentsAndSpecialColumnAliases_ExecutesCleanly()
    {
        var (vm, _) = await CreateConnectedMainViewModelAsync();

        vm.Editor.SelectedTab!.Text = """
            -- Header comment mentioning FROM FakeTable
            /* Block comment */
            SELECT COUNT(*) AS [Total's (Rows)], SUM(Qty) AS "Total Qty" FROM OrderItems;
            """;
        await vm.ExecuteQuery();

        Assert.False(vm.SampleQueryResult.IsLoading);
        Assert.True(vm.SampleQueryResult.HasRows);
        Assert.Single(vm.SampleQueryResult.Rows);
        Assert.Equal(["Total's (Rows)", "Total Qty"], vm.SampleQueryResult.LastColumns);
        Assert.Equal("2", vm.SampleQueryResult.Rows[0]["Total's (Rows)"]);
        Assert.Equal("4", vm.SampleQueryResult.Rows[0]["Total Qty"]);
    }

    [Fact]
    public void EditorComponent_AvaloniaEdit_ClearDeleteReplaceSelection_NeverExecutesStaleQuery()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var editorVm = new EditorViewModel();
            var editor = new EditorComponent { DataContext = editorVm };
            var codeEditor = editor.FindControl<TextEditor>("CodeEditor")!;

            // 1. Select all -> delete via ReplaceSelectionWithText -> type Query 2
            codeEditor.Document.Text = "SELECT * FROM Users;";
            codeEditor.SelectAll();
            Assert.Equal("SELECT * FROM Users;", editorVm.SelectedTab!.SelectedText);

            codeEditor.TextArea.Selection.ReplaceSelectionWithText(string.Empty);
            codeEditor.Document.Text = "SELECT * FROM Roles;";
            Assert.Equal(string.Empty, editorVm.SelectedTab.SelectedText);
            Assert.Equal("SELECT * FROM Roles;", editorVm.GetQueryToExecute());

            // 2. Select all -> remove directly from TextDocument -> write Query 3
            codeEditor.SelectAll();
            Assert.Equal("SELECT * FROM Roles;", editorVm.SelectedTab.SelectedText);
            codeEditor.Document.Remove(0, codeEditor.Document.TextLength);
            codeEditor.Document.Insert(0, "SELECT * FROM OrderItems;");
            Assert.Equal(string.Empty, editorVm.SelectedTab.SelectedText);
            Assert.Equal("SELECT * FROM OrderItems;", editorVm.GetQueryToExecute());

            // 3. Two queries in editor: selecting only the second executes only the second
            string multiSql = "SELECT * FROM Users;\nSELECT * FROM Roles;";
            codeEditor.Document.Text = multiSql;
            int secondStart = multiSql.IndexOf("SELECT * FROM Roles;", StringComparison.Ordinal);
            codeEditor.Select(secondStart, "SELECT * FROM Roles;".Length);
            Assert.Equal("SELECT * FROM Roles;", editorVm.GetQueryToExecute());

            // Clearing selection reverts to executing full text
            codeEditor.SelectionLength = 0;
            Assert.Equal(multiSql, editorVm.GetQueryToExecute());

            editor.DataContext = null;
        });
    }

    [Fact]
    public void QueryResultTableComponent_RealDataGrid_RowsToZeroRowsToRows_AndColumnSchemaChanges_AlwaysRender()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel { SuppressDryRunSuggestion = true };
            var window = new MainWindow { DataContext = vm };
            var rootGrid = window.FindControl<Grid>("WindowRootGrid")!;
            RealizeAndLayout(rootGrid);

            var tableComp = rootGrid.GetVisualDescendants().OfType<QueryResultTableComponent>().Single();
            var grid = tableComp.FindControl<DataGrid>("ResultsDataGrid")!;

            // Query 1: 3 columns (PK + FK) and 2 rows
            var schema1 = new TableSchemaDetail(
                "main", "Users", "TABLE", DatabaseType.SQLite,
                [
                    new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "INTEGER", IsPrimaryKey = true },
                    new ColumnMetadata { Ordinal = 2, Name = "Username", DataType = "TEXT" },
                    new ColumnMetadata { Ordinal = 3, Name = "RoleId", DataType = "INTEGER", IsForeignKey = true }
                ],
                ["Id"],
                [new ForeignKeyRelation { ColumnName = "RoleId", TargetTable = "Roles", TargetColumn = "Id" }]);
            vm.SampleQueryResult.CurrentTableName = "Users";
            vm.SampleQueryResult.PrepareTableSchema(schema1);
            var q1r1 = MakeRow(1, ("Id", "1"), ("Username", "alice"), ("RoleId", "1"));
            var q1r2 = MakeRow(2, ("Id", "2"), ("Username", "bob"), ("RoleId", "2"));
            vm.SampleQueryResult.SetResults(["Id", "Username", "RoleId"], [q1r1, q1r2], "4 ms");
            RealizeAndLayout(rootGrid);

            Assert.True(grid.IsVisible);
            Assert.Equal(4, grid.Columns.Count);
            var q1Texts = ReadVisibleGridCellTexts(grid);
            Assert.Contains("alice", q1Texts);
            Assert.Contains("bob", q1Texts);

            // User selects a cell on the rightmost column and sorts by Username
            grid.SelectedItem = q1r1;
            grid.CurrentColumn = grid.Columns[3];
            if (grid.CollectionView is DataGridCollectionView cv)
            {
                cv.SortDescriptions.Add(DataGridSortDescription.FromPath("['Username']", System.ComponentModel.ListSortDirection.Descending));
            }

            // Query 2: Returns 0 rows (hides DataGrid & puts realized rows into recycle path)
            vm.SampleQueryResult.ClearMetadata();
            vm.SampleQueryResult.SetResults(["Id", "Username"], Array.Empty<QueryResultRow>(), "1 ms");
            RealizeAndLayout(rootGrid);
            Assert.False(grid.IsVisible);
            Assert.True(vm.SampleQueryResult.ShowEmptyState);

            // Query 3: Different columns & rows after 0-row result — regression guard for
            // DataGridCellCollection.get_Item ArgumentOutOfRangeException
            vm.SampleQueryResult.SetResults(["ProductName", "Qty"], [
                MakeRow(1, ("ProductName", "Widget"), ("Qty", "3")),
                MakeRow(2, ("ProductName", "Gadget"), ("Qty", "1"))
            ], "2 ms");
            RealizeAndLayout(rootGrid);

            Assert.True(grid.IsVisible);
            Assert.Equal(3, grid.Columns.Count);
            Assert.Equal(2, vm.SampleQueryResult.TotalRows);
            var q3Texts = ReadVisibleGridCellTexts(grid);
            Assert.Contains("Widget", q3Texts);
            Assert.Contains("Gadget", q3Texts);
            Assert.DoesNotContain("alice", q3Texts);

            // Query 4: 0 rows -> immediately followed by Query 5 WITHOUT an intermediate layout pass
            vm.SampleQueryResult.SetResults(["A", "B", "C"], Array.Empty<QueryResultRow>(), "1 ms");
            vm.SampleQueryResult.SetResults(["Code", "Total's (Rows)", "Status"], [
                MakeRow(1, ("Code", "OK-99"), ("Total's (Rows)", "7"), ("Status", "Active"))
            ], "1 ms");
            RealizeAndLayout(rootGrid);

            Assert.True(grid.IsVisible);
            Assert.Equal(4, grid.Columns.Count);
            var q5Texts = ReadVisibleGridCellTexts(grid);
            Assert.Contains("OK-99", q5Texts);
            Assert.Contains("Active", q5Texts);

            // Query 6: 50 rows scrolled to end (heavy row recycling) -> Query 7 with different schema
            var fiftyRows = Enumerable.Range(1, 50)
                .Select(i => MakeRow(i, ("Id", i.ToString()), ("Title", $"Item-{i}"), ("Group", $"G{i % 3}")))
                .ToList();
            vm.SampleQueryResult.SetResults(["Id", "Title", "Group"], fiftyRows, "5 ms");
            RealizeAndLayout(rootGrid);
            grid.ScrollIntoView(fiftyRows[^1], grid.Columns[1]);
            RealizeAndLayout(rootGrid);

            vm.SampleQueryResult.SetResults(["Alpha", "Beta", "Gamma", "Delta"], [
                MakeRow(1, ("Alpha", "A1"), ("Beta", "B1"), ("Gamma", "C1"), ("Delta", "D1")),
                MakeRow(2, ("Alpha", "A2"), ("Beta", "B2"), ("Gamma", "C2"), ("Delta", "D2"))
            ], "2 ms");
            RealizeAndLayout(rootGrid);

            Assert.True(grid.IsVisible);
            Assert.Equal(5, grid.Columns.Count);
            var q7Texts = ReadVisibleGridCellTexts(grid);
            Assert.Contains("A1", q7Texts);
            Assert.Contains("D2", q7Texts);

            window.DataContext = null;
        });
    }

    [Fact]
    public void QueryResultTableComponent_RealDataGrid_FilteredToZeroOrHiddenFooterTab_ThenNewQuery_RendersCleanly()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel { SuppressDryRunSuggestion = true };
            var window = new MainWindow { DataContext = vm };
            var rootGrid = window.FindControl<Grid>("WindowRootGrid")!;
            RealizeAndLayout(rootGrid);

            var grid = rootGrid.GetVisualDescendants().OfType<QueryResultTableComponent>().Single()
                .FindControl<DataGrid>("ResultsDataGrid")!;

            // Query 1 renders normally
            vm.SampleQueryResult.SetResults(["Id", "Name"], [
                MakeRow(1, ("Id", "1"), ("Name", "Alice")),
                MakeRow(2, ("Id", "2"), ("Name", "Bob"))
            ], "2 ms");
            RealizeAndLayout(rootGrid);
            Assert.True(grid.IsVisible);

            // Filter matches 0 rows -> DataGrid hidden, NoFilterMatchesState visible
            vm.SampleQueryResult.SearchFilter = "no_match_zzz";
            RealizeAndLayout(rootGrid);
            Assert.False(grid.IsVisible);
            Assert.True(vm.SampleQueryResult.ShowNoFilterMatchesState);

            // Clearing filter and setting new query results restores DataGrid with new columns
            vm.SampleQueryResult.SearchFilter = string.Empty;
            vm.SampleQueryResult.SetResults(["Code"], [MakeRow(1, ("Code", "FRESH-1"))], "1 ms");
            RealizeAndLayout(rootGrid);
            Assert.True(grid.IsVisible);
            Assert.Contains("FRESH-1", ReadVisibleGridCellTexts(grid));

            // Switch footer to Schema tab (hides Results tab), update results, switch back
            vm.ShowSchemaPropertiesFooter();
            RealizeAndLayout(rootGrid);

            vm.SampleQueryResult.SetResults(["Key", "Val", "Note"], [
                MakeRow(1, ("Key", "K1"), ("Val", "V1"), ("Note", "AfterSchemaSwitch"))
            ], "1 ms");
            vm.ShowQueryResultFooter();
            RealizeAndLayout(rootGrid);

            Assert.True(grid.IsVisible);
            Assert.Contains("AfterSchemaSwitch", ReadVisibleGridCellTexts(grid));

            window.DataContext = null;
        });
    }

    [Fact]
    public void ImpactPreviewComponent_RealDataGrid_SequentialReportsWithZeroRowsAndDifferentColumns_RenderCleanly()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new ImpactPreviewViewModel();
            var comp = new ImpactPreviewComponent { DataContext = vm };
            var hostWindow = new Window { Content = comp };
            RealizeAndLayout(comp, 900, 400);

            var diffGrid = comp.FindControl<DataGrid>("DiffDataGrid")!;

            // Report 1: 2 columns, 1 diff row
            var report1 = new BlastRadiusReport
            {
                Success = true,
                Sql = "UPDATE Users SET Name = 'B' WHERE Id = 1;",
                TargetTable = "Users",
                ImpactedTables =
                [
                    new TableImpactSummary
                    {
                        TableName = "Users",
                        IsPrimaryTarget = true,
                        AffectedRowCount = 1,
                        Columns = ["Id", "Name"],
                        DiffRows =
                        [
                            new DryRunDiffRow
                            {
                                RowIndex = 1,
                                DiffKind = DryRunRowDiffKind.Modified,
                                PrimaryKeyDisplay = "Id=1",
                                Cells = new Dictionary<string, DryRunDiffCell>(StringComparer.OrdinalIgnoreCase)
                                {
                                    ["Id"] = new DryRunDiffCell { ColumnName = "Id", BeforeValue = "1", AfterValue = "1", IsChanged = false },
                                    ["Name"] = new DryRunDiffCell { ColumnName = "Name", BeforeValue = "A", AfterValue = "B", IsChanged = true }
                                }
                            }
                        ]
                    }
                ]
            };
            vm.LoadReport(report1);
            RealizeAndLayout(comp, 900, 400);
            Assert.Equal(4, diffGrid.Columns.Count); // CHANGE + ROW KEY + 2 cols

            // Report 2: 0 diff rows
            var report2 = new BlastRadiusReport
            {
                Success = true,
                Sql = "DELETE FROM Users WHERE Id = -1;",
                TargetTable = "Users",
                ImpactedTables =
                [
                    new TableImpactSummary
                    {
                        TableName = "Users",
                        IsPrimaryTarget = true,
                        AffectedRowCount = 0,
                        Columns = ["Id", "Name"],
                        DiffRows = []
                    }
                ]
            };
            vm.LoadReport(report2);
            RealizeAndLayout(comp, 900, 400);

            // Report 3: Different columns & rows after 0-row report
            var report3 = new BlastRadiusReport
            {
                Success = true,
                Sql = "DELETE FROM OrderItems WHERE OrderId = 100;",
                TargetTable = "OrderItems",
                ImpactedTables =
                [
                    new TableImpactSummary
                    {
                        TableName = "OrderItems",
                        IsPrimaryTarget = true,
                        AffectedRowCount = 1,
                        Columns = ["OrderId", "LineNo", "ProductName"],
                        DiffRows =
                        [
                            new DryRunDiffRow
                            {
                                RowIndex = 1,
                                DiffKind = DryRunRowDiffKind.Deleted,
                                PrimaryKeyDisplay = "100/1",
                                Cells = new Dictionary<string, DryRunDiffCell>(StringComparer.OrdinalIgnoreCase)
                                {
                                    ["OrderId"] = new DryRunDiffCell { ColumnName = "OrderId", BeforeValue = "100", AfterValue = "", IsChanged = true },
                                    ["LineNo"] = new DryRunDiffCell { ColumnName = "LineNo", BeforeValue = "1", AfterValue = "", IsChanged = true },
                                    ["ProductName"] = new DryRunDiffCell { ColumnName = "ProductName", BeforeValue = "Widget", AfterValue = "", IsChanged = true }
                                }
                            }
                        ]
                    }
                ]
            };
            vm.LoadReport(report3);
            RealizeAndLayout(comp, 900, 400);
            Assert.Equal(5, diffGrid.Columns.Count); // CHANGE + ROW KEY + 3 cols
            Assert.Contains("Widget", ReadVisibleGridCellTexts(diffGrid));

            comp.DataContext = null;
            hostWindow.Content = null;
        });
    }

    [Fact]
    public void QueryResultTableViewModel_SetResults_FiresLifecycleEventsInOrder_AndUpdatesEmptyStateText()
    {
        var vm = new QueryResultTableViewModel();
        Assert.Equal("No Query Results", vm.EmptyStateTitle);
        Assert.Contains("Execute a query", vm.EmptyStateSubtitle);

        var sequence = new List<string>();
        vm.ResultsUpdating += () => sequence.Add("Updating");
        vm.ColumnsChanged += _ => sequence.Add("ColumnsChanged");
        vm.ResultsUpdated += () => sequence.Add("Updated");

        vm.SetResults(["Id", "Username", "Email"], Array.Empty<QueryResultRow>(), "3 ms");

        Assert.Equal(["Updating", "ColumnsChanged", "Updated"], sequence);
        Assert.True(vm.ShowEmptyState);
        Assert.Equal("Query Returned 0 Rows", vm.EmptyStateTitle);
        Assert.Contains("Id, Username, Email", vm.EmptyStateSubtitle);
        Assert.Contains("3 ms", vm.EmptyStateSubtitle);
    }

    [Fact]
    public async Task DatabaseStorageService_InitializeAsync_FromUiThreadSynchronizationContext_DoesNotDeadlock()
    {
        using var scope = new EnvDbPathScope("ui_init_deadlock_guard.db");
        var storage = new DatabaseStorageService();

        Task? initTask = null;
        AvaloniaUiTestHost.Run(() =>
        {
            // Invoked on the STA Avalonia UI thread without a running DispatcherFrame pump
            initTask = storage.InitializeAsync();
        });

        Assert.NotNull(initTask);
        var completed = await Task.WhenAny(initTask!, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(initTask, completed);
        await initTask!;
    }

    [Fact]
    public void MainWindow_WhenModalIsOpen_BlocksF5ExecutionAndAllowsEscapeToClose()
    {
        AvaloniaUiTestHost.Run(() =>
        {
            var vm = new MainViewModel { SuppressDryRunSuggestion = true };
            var window = new MainWindow { DataContext = vm };

            vm.ConnectModal.IsOpen = true;
            vm.SampleQueryResult.LastExecutedQuery = string.Empty;

            var f5Args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.F5
            };
            window.RaiseEvent(f5Args);

            // F5 must NOT trigger query execution while a modal dialog is open
            Assert.False(f5Args.Handled);
            Assert.False(vm.SampleQueryResult.IsLoading);
            Assert.Equal(string.Empty, vm.SampleQueryResult.LastExecutedQuery);

            var escArgs = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape
            };
            window.RaiseEvent(escArgs);

            Assert.True(escArgs.Handled);
            Assert.False(vm.ConnectModal.IsOpen);

            window.DataContext = null;
        });
    }
}
