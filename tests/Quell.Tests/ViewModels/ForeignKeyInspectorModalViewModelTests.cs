using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class ForeignKeyInspectorModalViewModelTests
{
    [Fact]
    public void ForeignKeyFieldItem_IsNullAndDisplayValue_WorkCorrectly()
    {
        var item = new ForeignKeyFieldItem { FieldName = "Email", FieldValue = "NULL" };
        Assert.True(item.IsNull);
        Assert.Equal("NULL", item.DisplayValue);

        item.FieldValue = "   ";
        Assert.True(item.IsNull);

        item.FieldValue = "alice@example.com";
        Assert.False(item.IsNull);
        Assert.Equal("alice@example.com", item.DisplayValue);
    }

    [Fact]
    public void PopulateFields_SkipsSyntheticColumnsAndSetsPkFkAndRawJson()
    {
        var vm = new ForeignKeyInspectorModalViewModel();
        var row = new QueryResultRow();
        row["ROW #"] = "1";
        row["ROWINDEX"] = "0";
        row["Id"] = "5";
        row["ParentId"] = "1";
        row["Title"] = "Developer";

        var schema = new TableSchemaMetadata(
            [("Id", "INT"), ("ParentId", "INT"), ("Title", "NVARCHAR(50)")],
            ["Id"],
            [new ForeignKeyRelation { ColumnName = "ParentId", TargetTable = "Groups", TargetColumn = "Id" }]);

        vm.PopulateFields(row, schema);

        Assert.Equal(3, vm.Fields.Count);
        Assert.DoesNotContain(vm.Fields, f => f.FieldName is "ROW #" or "ROWINDEX");
        Assert.True(vm.Fields.Single(f => f.FieldName == "Id").IsPrimaryKey);
        Assert.True(vm.Fields.Single(f => f.FieldName == "ParentId").IsForeignKey);
        Assert.Equal("NVARCHAR(50)", vm.Fields.Single(f => f.FieldName == "Title").DataType);
        Assert.Contains("\"Title\": \"Developer\"", vm.RawJson);
    }

    [Fact]
    public async Task OpenAsync_NullValue_ShortCircuitsWithoutFetching()
    {
        var vm = new ForeignKeyInspectorModalViewModel();
        var called = false;
        vm.FetchRecordCallback = (_, _, _) =>
        {
            called = true;
            return Task.FromResult<QueryResultRow?>(null);
        };

        await vm.OpenAsync("Users", "RoleId", "NULL", "Roles", "Id");

        Assert.True(vm.IsOpen);
        Assert.False(vm.RecordFound);
        Assert.False(called);
        Assert.Contains("NULL", vm.StatusMessage);
    }

    [Fact]
    public async Task OpenAsync_RecordFound_AndNotFound_AndNavigate_WorkCorrectly()
    {
        var vm = new ForeignKeyInspectorModalViewModel();
        var roleRow = new QueryResultRow();
        roleRow["Id"] = "2";
        roleRow["Name"] = "Admin";

        vm.FetchRecordCallback = (table, col, val) =>
            Task.FromResult(table == "Roles" && val == "2" ? roleRow : null);
        vm.FetchTableSchemaCallback = _ => Task.FromResult<TableSchemaMetadata?>(
            new TableSchemaMetadata([("Id", "INT"), ("Name", "TEXT")], ["Id"], []));

        await vm.OpenAsync("Users", "RoleId", "2", "Roles", "Id", DatabaseType.SQLite, "FK_Users_Roles");

        Assert.True(vm.IsOpen);
        Assert.True(vm.RecordFound);
        Assert.Same(roleRow, vm.ReferencedRow);
        Assert.Equal("FK_Users_Roles", vm.ConstraintName);
        Assert.Equal(2, vm.Fields.Count);

        (string Table, string Col, string? Val, string? Source)? nav = null;
        vm.NavigateToTableCallback = (t, c, v, s) =>
        {
            nav = (t, c, v, s);
            return Task.CompletedTask;
        };
        await vm.OpenInTableViewCommand.ExecuteAsync(null);
        Assert.Equal("Roles", nav?.Table);
        Assert.Equal("Id", nav?.Col);
        Assert.Equal("2", nav?.Val);
        Assert.False(vm.IsOpen);

        await vm.OpenAsync("Users", "RoleId", "999", "Roles", "Id");
        Assert.False(vm.RecordFound);
        Assert.Contains("No matching record found", vm.ErrorMessage);

        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }
}
