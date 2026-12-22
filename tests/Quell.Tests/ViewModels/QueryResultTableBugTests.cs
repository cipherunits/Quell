using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class QueryResultTableBugTests
{
    [Fact]
    public void BuildBatchDeleteQuery_EmptyCompositePkAndNullPk_GenerateSafeSql()
    {
        var vm = new QueryResultTableViewModel
        {
            CurrentTableName = "dbo.OrderItems",
            CurrentDatabaseType = DatabaseType.MSSQL
        };
        vm.SetTableMetadata(["OrderId", "LineNo"], []);

        // 1. Empty rows must not throw ArgumentOutOfRangeException
        Assert.Equal(string.Empty, vm.BuildBatchDeleteQuery(Array.Empty<QueryResultRow>()));

        // 2. Composite PK MUST emit per-row AND conditions, NEVER single-column WHERE [OrderId] IN (...)
        var r1 = new QueryResultRow();
        r1["OrderId"] = "10";
        r1["LineNo"] = "1";
        var r2 = new QueryResultRow();
        r2["OrderId"] = "10";
        r2["LineNo"] = "2";

        var compositeSql = vm.BuildBatchDeleteQuery([r1, r2]);
        Assert.DoesNotContain(" IN (", compositeSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("([OrderId] = 10 AND [LineNo] = 1)", compositeSql);
        Assert.Contains("([OrderId] = 10 AND [LineNo] = 2)", compositeSql);

        // 3. Single PK with a NULL value MUST NOT emit invalid IN (1, NULL)
        vm.SetTableMetadata(["Id"], []);
        var n1 = new QueryResultRow();
        n1["Id"] = "1";
        var n2 = new QueryResultRow();
        n2["Id"] = "NULL";
        var nullPkSql = vm.BuildBatchDeleteQuery([n1, n2]);
        Assert.DoesNotContain("IN (1, NULL)", nullPkSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[Id] IS NULL", nullPkSql);
    }

    [Fact]
    public void BuildWhereClause_CompletelyEmptyRow_NeverReturnsOneEqualsOne()
    {
        var vm = new QueryResultTableViewModel();
        vm.ClearMetadata();
        var emptyRow = new QueryResultRow();

        var where = vm.BuildWhereClause(emptyRow, DatabaseType.SQLite);
        Assert.Equal("1 = 0", where);
    }

    [Theory]
    [InlineData("Paid")]
    [InlineData("Valid")]
    [InlineData("Void")]
    [InlineData("Grid")]
    [InlineData("Solid")]
    [InlineData("Liquid")]
    public void FindIdColumn_DoesNotMatchEnglishWordsEndingInId(string columnName)
    {
        var row = new QueryResultRow();
        row[columnName] = "true";
        row["Title"] = "Demo";

        Assert.Equal(string.Empty, QueryResultTableViewModel.FindIdColumn(row));
    }

    [Theory]
    [InlineData("Id")]
    [InlineData("id")]
    [InlineData("user_id")]
    [InlineData("OrderId")]
    [InlineData("ProfileID")]
    public void FindIdColumn_MatchesRealIdentifierColumns(string columnName)
    {
        var row = new QueryResultRow();
        row[columnName] = "42";

        Assert.Equal(columnName, QueryResultTableViewModel.FindIdColumn(row));
    }

    [Fact]
    public void FormatConditionAndBatchDelete_QuoteNonFiniteNumbersAndLeadingZeroCodes()
    {
        var vm = new QueryResultTableViewModel
        {
            CurrentTableName = "Contacts",
            CurrentDatabaseType = DatabaseType.SQLite
        };
        vm.SetTableMetadata(["Code"], []);

        var rNaN = new QueryResultRow();
        rNaN["Code"] = "NaN";
        Assert.Equal("\"Code\" = 'NaN'", vm.BuildWhereClause(rNaN, DatabaseType.SQLite));

        var rInf = new QueryResultRow();
        rInf["Code"] = "Infinity";
        Assert.Equal("\"Code\" = 'Infinity'", vm.BuildWhereClause(rInf, DatabaseType.SQLite));

        var rPhone = new QueryResultRow();
        rPhone["Code"] = "00701";
        Assert.Equal("\"Code\" = '00701'", vm.BuildWhereClause(rPhone, DatabaseType.SQLite));

        var batchSql = vm.BuildBatchDeleteQuery([rNaN, rPhone]);
        Assert.Contains("'NaN'", batchSql);
        Assert.Contains("'00701'", batchSql);
    }

    [Fact]
    public void FormatIdentifier_EscapesEmbeddedDelimitersAndPreservesQuotedDots()
    {
        Assert.Equal("[col]]name]", QueryResultTableViewModel.FormatIdentifier("col]name", DatabaseType.MSSQL));
        Assert.Equal("[admin]]]", QueryResultTableViewModel.FormatIdentifier("admin]", DatabaseType.MSSQL));
        Assert.Equal("\"col\"\"name\"", QueryResultTableViewModel.FormatIdentifier("col\"name", DatabaseType.PostgreSQL));
        Assert.Equal("`col``name`", QueryResultTableViewModel.FormatIdentifier("col`name", DatabaseType.MySQL));
        Assert.Equal("\"my.table\"", QueryResultTableViewModel.FormatIdentifier("\"my.table\"", DatabaseType.PostgreSQL));
        Assert.Equal("[my.table]", QueryResultTableViewModel.FormatIdentifier("[my.table]", DatabaseType.MSSQL));
    }

    [Fact]
    public async Task ExecuteDeleteAsync_RemovesRowFromBackingListAndClearsSelectedRow()
    {
        var vm = new QueryResultTableViewModel { CurrentTableName = "Users", CurrentDatabaseType = DatabaseType.SQLite };
        vm.SetTableMetadata(["Id"], []);
        var r1 = new QueryResultRow(); r1["Id"] = "1"; r1["Name"] = "Alice";
        var r2 = new QueryResultRow(); r2["Id"] = "2"; r2["Name"] = "Bob";
        vm.SetResults(["Id", "Name"], [r1, r2], "1 ms");

        vm.SearchFilter = "Alice";
        Assert.Single(vm.Rows);
        vm.SelectedRow = r1;

        vm.ExecuteQueryCallback = _ => Task.FromResult(true);
        await vm.ExecuteDeleteAsync(r1, vm.BuildDeleteQuery(r1));

        Assert.Null(vm.SelectedRow);

        // Clearing filter MUST NOT resurrect deleted row r1
        vm.SearchFilter = "";
        Assert.Single(vm.Rows);
        Assert.Equal("Bob", vm.Rows[0]["Name"]);
        Assert.Equal(1, vm.TotalRows);
    }

    [Fact]
    public async Task ExecuteDropColumnsAsync_PreservesFilteredOutRowsAndCleansStaleMetadata()
    {
        var vm = new QueryResultTableViewModel { CurrentTableName = "Users", CurrentDatabaseType = DatabaseType.SQLite };
        var schema = new TableSchemaDetail(
            "main", "Users", "TABLE", DatabaseType.SQLite,
            [
                new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "INTEGER", IsPrimaryKey = true },
                new ColumnMetadata { Ordinal = 2, Name = "Name", DataType = "TEXT" },
                new ColumnMetadata { Ordinal = 3, Name = "DeptId", DataType = "INTEGER", IsForeignKey = true }
            ],
            ["Id"],
            [new ForeignKeyRelation { ColumnName = "DeptId", TargetTable = "Depts", TargetColumn = "Id" }]);
        vm.PrepareTableSchema(schema);

        var r1 = new QueryResultRow(); r1["Id"] = "1"; r1["Name"] = "Alice"; r1["DeptId"] = "10";
        var r2 = new QueryResultRow(); r2["Id"] = "2"; r2["Name"] = "Bob"; r2["DeptId"] = "20";
        vm.SetResults(["Id", "Name", "DeptId"], [r1, r2], "1 ms");

        vm.SearchFilter = "Alice";
        Assert.Single(vm.Rows);

        vm.ExecuteQueryCallback = _ => Task.FromResult(true);
        await vm.ExecuteDropColumnsAsync(["DeptId"], vm.BuildDropColumnsQuery(["DeptId"]));

        Assert.False(vm.IsColumnForeignKey("DeptId"));
        Assert.Null(vm.GetColumnMetadata("DeptId"));

        // Clearing filter MUST still show BOTH rows (Bob was not lost!)
        vm.SearchFilter = "";
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal(2, vm.TotalRows);
    }

    [Fact]
    public void ApplyFilter_PreservesTotalRowsPaginationStatusAndDynamicRowMatching()
    {
        var vm = new QueryResultTableViewModel();
        var r1 = new QueryResultRow(); r1["Title"] = "Alpha";
        var r2 = new QueryResultRow(); r2["Title"] = "Beta";
        vm.SetResults(["Title"], [r1, r2], "1 ms");

        // Dynamic rows should NOT match default "Active" or "0" from unused typed fields
        vm.SearchFilter = "Active";
        Assert.Empty(vm.Rows);
        Assert.Equal(2, vm.TotalRows);
        Assert.False(vm.ShowEmptyState);
        Assert.Contains("filtered", vm.PaginationStatusText, StringComparison.OrdinalIgnoreCase);

        vm.SearchFilter = "Alpha";
        Assert.Single(vm.Rows);
        Assert.Equal(2, vm.TotalRows);
        Assert.Contains("1 of 2", vm.PaginationStatusText);
    }

    [Fact]
    public void SetResults_ClearsStalePrimaryKeyColumnsWhenNotPresentInNewResultSet()
    {
        var vm = new QueryResultTableViewModel { CurrentTableName = "Users", CurrentDatabaseType = DatabaseType.MSSQL };
        vm.SetTableMetadata(["Id"], []);

        // New query result does NOT have column "Id"
        var logRow = new QueryResultRow();
        logRow["LogCode"] = "ERR-500";
        logRow["Message"] = "Timeout";
        vm.SetResults(["LogCode", "Message"], [logRow], "2 ms");

        Assert.False(vm.HasPrimaryKey);
        Assert.Empty(vm.PrimaryKeyColumns);

        var where = vm.BuildWhereClause(logRow, DatabaseType.MSSQL);
        Assert.DoesNotContain("[Id] = 0", where);
        Assert.Contains("[LogCode] = N'ERR-500'", where);
    }

    [Fact]
    public void PushNavigationState_AndNavigateBack_PreservesAllRowsAndClearsStaleSchema()
    {
        var vm = new QueryResultTableViewModel { CurrentTableName = "ParentTable" };
        var r1 = new QueryResultRow(); r1["Id"] = "1"; r1["Name"] = "Alice";
        var r2 = new QueryResultRow(); r2["Id"] = "2"; r2["Name"] = "Bob";
        vm.SetResults(["Id", "Name"], [r1, r2], "1 ms");

        // Filter down to 1 row before navigating away
        vm.SearchFilter = "Alice";
        Assert.Single(vm.Rows);
        vm.PushNavigationState("ParentTable -> ChildTable");

        // Child table has a schema
        var childSchema = new TableSchemaDetail(
            "dbo", "ChildTable", "TABLE", DatabaseType.MSSQL,
            [new ColumnMetadata { Ordinal = 1, Name = "ChildId", DataType = "INT", IsPrimaryKey = true }],
            ["ChildId"], []);
        vm.CurrentTableName = "ChildTable";
        vm.PrepareTableSchema(childSchema);
        var c1 = new QueryResultRow(); c1["ChildId"] = "99";
        vm.SetResults(["ChildId"], [c1], "1 ms");

        // Navigate back
        vm.NavigateBack();

        Assert.Equal("ParentTable", vm.CurrentTableName);
        Assert.Null(vm.CurrentTableSchema);
        Assert.Empty(vm.ColumnMetadataMap);

        // Clearing filter MUST restore both original rows of ParentTable
        vm.SearchFilter = "";
        Assert.Equal(2, vm.Rows.Count);
    }

    [Fact]
    public void DeleteSelectedRow_AndGenerateDeleteQuery_SingleFullRowSelected_DeletesRowNotAllColumns()
    {
        var vm = new QueryResultTableViewModel
        {
            CurrentTableName = "Users",
            CurrentDatabaseType = DatabaseType.SQLite
        };
        vm.SetTableMetadata(["Id"], []);
        var r1 = new QueryResultRow(); r1["Id"] = "1"; r1["Name"] = "Alice"; r1["Email"] = "a@b.com";
        vm.SetResults(["Id", "Name", "Email"], [r1], "1 ms");

        // Simulates clicking row header #1: 1 row selected, all 3 data columns spanned
        vm.GetSelectedRowsCallback = () => [r1];
        vm.GetSelectedColumnsCallback = () => ["Id", "Name", "Email"];

        string? generatedSql = null;
        vm.InsertQueryToEditorCallback = q => generatedSql = q;
        vm.GenerateDeleteQuery();

        Assert.NotNull(generatedSql);
        Assert.StartsWith("DELETE FROM", generatedSql!);
        Assert.DoesNotContain("DROP COLUMN", generatedSql!, StringComparison.OrdinalIgnoreCase);

        string? confirmTitle = null;
        string? confirmSql = null;
        vm.RequestConfirmation = (title, _, sql, _) =>
        {
            confirmTitle = title;
            confirmSql = sql;
        };
        vm.DeleteSelectedRow();

        Assert.Contains("Row", confirmTitle!, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("DELETE FROM", confirmSql!);
        Assert.DoesNotContain("DROP COLUMN", confirmSql!, StringComparison.OrdinalIgnoreCase);
    }
}
