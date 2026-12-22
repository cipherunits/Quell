using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class QueryResultTableViewModelTests
{
    [Fact]
    public void QueryResultRow_IndexerSetRawValueAndNotifications_WorkCorrectly()
    {
        var row = new QueryResultRow();
        var props = new List<string?>();
        row.PropertyChanged += (_, e) => props.Add(e.PropertyName);

        row["Id"] = "42";
        row["Name"] = "Alice";
        row["Email"] = "alice@example.com";
        row["Role"] = "Admin";

        Assert.Equal(42, row.Id);
        Assert.Equal("Alice", row.Name);
        Assert.Equal("alice@example.com", row.Email);
        Assert.Equal("Admin", row.Role);
        Assert.Equal("Alice", row["name"]);
        Assert.Contains("Item[]", props);

        row.SetRawValue("Status", "Inactive");
        Assert.Equal("Inactive", row.Status);
        Assert.Equal("Inactive", row["Status"]);
    }

    [Theory]
    [InlineData(0, "?")]
    [InlineData(1, "A")]
    [InlineData(26, "Z")]
    [InlineData(27, "AA")]
    [InlineData(28, "AB")]
    public void ToExcelColumnName_ReturnsExpectedLetters(int index, string expected)
    {
        Assert.Equal(expected, QueryResultTableViewModel.ToExcelColumnName(index));
    }

    [Theory]
    [InlineData("dbo.Users", DatabaseType.MSSQL, "[dbo].[Users]")]
    [InlineData("public.users", DatabaseType.PostgreSQL, "\"public\".\"users\"")]
    [InlineData("shop.orders", DatabaseType.MySQL, "`shop`.`orders`")]
    [InlineData("Users", DatabaseType.SQLite, "\"Users\"")]
    public void FormatIdentifier_FormatsPerDialect(string name, DatabaseType type, string expected)
    {
        Assert.Equal(expected, QueryResultTableViewModel.FormatIdentifier(name, type));
    }

    [Fact]
    public void NormalizePastedValue_AndParseClipboardTsv_HandleQuotesAndNewlines()
    {
        Assert.Equal("NULL", QueryResultTableViewModel.NormalizePastedValue("null"));
        Assert.Equal("hello", QueryResultTableViewModel.NormalizePastedValue("hello"));
        Assert.Equal("", QueryResultTableViewModel.NormalizePastedValue(""));

        var matrix = QueryResultTableViewModel.ParseClipboardTsv("a\t\"b\tc\"\r\n1\t\"line1\nline2\"\n");
        Assert.Equal(2, matrix.Count);
        Assert.Equal(["a", "b\tc"], matrix[0]);
        Assert.Equal(["1", "line1\nline2"], matrix[1]);

        Assert.Equal([[""]], QueryResultTableViewModel.ParseClipboardTsv(""));
    }

    [Fact]
    public void SetResultsFilterMetadataAndNavigation_WorkHeadless()
    {
        var vm = new QueryResultTableViewModel();
        var r1 = new QueryResultRow();
        r1["Id"] = "1";
        r1["Name"] = "Alice";
        r1["RoleId"] = "10";

        var r2 = new QueryResultRow();
        r2["Id"] = "2";
        r2["Name"] = "Bob";
        r2["RoleId"] = "20";

        var schema = new TableSchemaDetail(
            "dbo",
            "Users",
            "TABLE",
            DatabaseType.SQLite,
            [
                new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "INTEGER", IsPrimaryKey = true, IsNullable = false, IsIdentity = true },
                new ColumnMetadata { Ordinal = 2, Name = "Name", DataType = "TEXT", IsNullable = false },
                new ColumnMetadata { Ordinal = 3, Name = "RoleId", DataType = "INTEGER", IsForeignKey = true }
            ],
            ["Id"],
            [new ForeignKeyRelation { ColumnName = "RoleId", TargetTable = "Roles", TargetColumn = "Id" }]);

        vm.CurrentTableName = "Users";
        vm.SetTableSchema(schema);
        vm.SetResults(["Id", "Name", "RoleId"], [r1, r2], "5 ms");

        Assert.Equal(2, vm.TotalRows);
        Assert.True(vm.HasRows);
        Assert.True(vm.HasPrimaryKey);
        Assert.Equal("Id", vm.PrimaryKeyColumnName);
        Assert.True(vm.IsColumnPrimaryKey("id"));
        Assert.True(vm.IsColumnForeignKey("roleid"));
        Assert.Equal("Roles", vm.GetForeignKeyRelation("RoleId")?.TargetTable);
        Assert.Equal("INTEGER", vm.GetColumnDataType("id"));
        Assert.False(vm.IsColumnNullable("Name"));
        Assert.True(vm.IsColumnIdentity("Id"));
        Assert.False(string.IsNullOrWhiteSpace(vm.GetColumnHeaderTooltip("Id")));

        vm.UpdateActiveCellInfo("B1", "Name", "Alice", null);
        Assert.True(vm.HasActiveCell);
        Assert.Equal("B1", vm.ActiveCellReference);
        Assert.Equal("Alice", vm.ActiveCellFormulaText);
        vm.ClearActiveCellInfo();
        Assert.False(vm.HasActiveCell);

        vm.SearchFilter = "Bob";
        Assert.Single(vm.Rows);
        Assert.Equal("Bob", vm.Rows[0]["Name"]);
        vm.SearchFilter = "";
        Assert.Equal(2, vm.Rows.Count);

        vm.PushNavigationState("Users");
        Assert.True(vm.CanNavigateBack);
        vm.CurrentTableName = "Roles";
        vm.SetResults(["Id", "Title"], [], "2 ms");
        vm.NavigateBackCommand.Execute(null);
        Assert.Equal("Users", vm.CurrentTableName);
        Assert.Equal(2, vm.Rows.Count);
        Assert.False(vm.CanNavigateBack);

        vm.ClearMetadata();
        Assert.False(vm.HasPrimaryKey);
        Assert.Empty(vm.ForeignKeyRelations);
    }

    [Fact]
    public async Task BuildAndExecuteDeleteDropAndPaste_WorkWithCallbacks()
    {
        var vm = new QueryResultTableViewModel();
        var r1 = new QueryResultRow();
        r1["Id"] = "1";
        r1["Name"] = "Alice";
        var r2 = new QueryResultRow();
        r2["Id"] = "2";
        r2["Name"] = "Bob";

        vm.CurrentTableName = "Users";
        vm.SetTableMetadata(["Id"], []);
        vm.SetResults(["Id", "Name"], [r1, r2], "1 ms");
        vm.CurrentDatabaseType = DatabaseType.SQLite;
        vm.IsConnectedToDatabase = true;

        Assert.Equal("\"Id\" = 1", vm.BuildWhereClause(r1, DatabaseType.SQLite));
        Assert.Equal("DELETE FROM \"Users\" WHERE \"Id\" = 1;", vm.BuildDeleteQuery(r1));
        Assert.Equal("DELETE FROM \"Users\" WHERE \"Id\" IN (1, 2);", vm.BuildBatchDeleteQuery([r1, r2]));
        Assert.Contains("DROP COLUMN \"Name\"", vm.BuildDropColumnsQuery(["Name"]));
        Assert.Equal("Id", QueryResultTableViewModel.FindIdColumn(r1));

        var executedSql = new List<string>();
        vm.ExecuteQueryCallback = sql =>
        {
            executedSql.Add(sql);
            return Task.FromResult(true);
        };

        var batchDeleteSql = vm.BuildBatchDeleteQuery([r1]);
        await vm.ExecuteBatchDeleteAsync([r1], batchDeleteSql);
        Assert.Single(vm.Rows);
        Assert.Contains(executedSql, s => s.Contains("DELETE FROM \"Users\" WHERE \"Id\" IN (1);"));

        vm.GetClipboardTextCallback = () => Task.FromResult<string?>("UpdatedBob");
        vm.ResolvePasteTargetsCallback = (_, _) => [new PasteCellSlot(r2, "Name", 0, 0)];
        await vm.PasteCellCommand.ExecuteAsync(null);
        Assert.Equal("UpdatedBob", r2["Name"]);
        Assert.Contains(executedSql, s => s.Contains("UPDATE \"Users\"") && s.Contains("SET \"Name\" = 'UpdatedBob'"));

        vm.ApplyTableCustomization(new TableCustomizationRecord { UiModel = "MinimalistFlat", ShowFormulaBar = false, StripingMode = "Columns", GridLinesMode = "None" });
        Assert.Equal("MinimalistFlat", vm.UiModel);
        Assert.False(vm.IsFormulaBarVisible);

        vm.IsConnectedToDatabase = false;
        vm.ResetToSampleData();
        Assert.NotEmpty(vm.Rows);
        vm.LoadSampleReferencedTable("Roles", "TITLE", "Developer");
        Assert.Equal("Roles", vm.CurrentTableName);
    }
}
