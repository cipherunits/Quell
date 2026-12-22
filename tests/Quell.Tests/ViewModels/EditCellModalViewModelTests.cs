using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class EditCellModalViewModelTests
{
    [Theory]
    [InlineData("Alice", DatabaseType.MSSQL, "N'Alice'")]
    [InlineData("O'Brien", DatabaseType.MSSQL, "N'O''Brien'")]
    [InlineData("Alice", DatabaseType.PostgreSQL, "'Alice'")]
    [InlineData("سارا", DatabaseType.PostgreSQL, "N'سارا'")]
    [InlineData("Alice", DatabaseType.MySQL, "'Alice'")]
    [InlineData("سارا", DatabaseType.MySQL, "N'سارا'")]
    [InlineData("سارا", DatabaseType.SQLite, "'سارا'")]
    [InlineData("NULL", DatabaseType.MSSQL, "NULL")]
    [InlineData(null, DatabaseType.PostgreSQL, "NULL")]
    public void FormatLiteral_FormatsPerDialect(string? value, DatabaseType type, string expected)
    {
        Assert.Equal(expected, EditCellModalViewModel.FormatLiteral(value, type));
    }

    [Theory]
    [InlineData("42", DatabaseType.MSSQL, "42")]
    [InlineData("-7", DatabaseType.PostgreSQL, "-7")]
    [InlineData("3.14", DatabaseType.MySQL, "3.14")]
    [InlineData("hello", DatabaseType.MSSQL, "N'hello'")]
    [InlineData("NULL", DatabaseType.SQLite, "NULL")]
    [InlineData(null, DatabaseType.SQLite, "NULL")]
    [InlineData("", DatabaseType.SQLite, "''")]
    public void FormatLiteralOrNumber_FormatsNumbersNullsAndStrings(string? value, DatabaseType type, string expected)
    {
        Assert.Equal(expected, EditCellModalViewModel.FormatLiteralOrNumber(value, type));
    }

    [Fact]
    public void BuildUpdateQuery_UsesPrimaryKeysAndFormatsIdentifierPerDialect()
    {
        var row = new QueryResultRow();
        row["Id"] = "10";
        row["Name"] = "Alice";

        var mssql = EditCellModalViewModel.BuildUpdateQuery("dbo.Users", "Name", "Bob", row, DatabaseType.MSSQL, ["Id"]);
        Assert.Equal("UPDATE [dbo].[Users]\nSET [Name] = N'Bob'\nWHERE [Id] = 10;", mssql);

        var pg = EditCellModalViewModel.BuildUpdateQuery("public.users", "Name", "Bob", row, DatabaseType.PostgreSQL, ["Id"]);
        Assert.Equal("UPDATE \"public\".\"users\"\nSET \"Name\" = 'Bob'\nWHERE \"Id\" = 10;", pg);

        var mysql = EditCellModalViewModel.BuildUpdateQuery("shop.users", "Name", "Bob", row, DatabaseType.MySQL, ["Id"]);
        Assert.Equal("UPDATE `shop`.`users`\nSET `Name` = 'Bob'\nWHERE `Id` = 10;", mysql);

        var sqlite = EditCellModalViewModel.BuildUpdateQuery("Users", "Name", "NULL", row, DatabaseType.SQLite, ["Id"]);
        Assert.Equal("UPDATE \"Users\"\nSET \"Name\" = NULL\nWHERE \"Id\" = 10;", sqlite);
    }

    [Fact]
    public void BuildBatchUpdateQuery_HandlesMultipleRowsAndColumns()
    {
        var r1 = new QueryResultRow();
        r1["Id"] = "1";
        r1["Name"] = "A";
        r1["Role"] = "Dev";

        var r2 = new QueryResultRow();
        r2["Id"] = "2";
        r2["Name"] = "B";
        r2["Role"] = "QA";

        var sql = EditCellModalViewModel.BuildBatchUpdateQuery("Users", ["Name", "Role"], "Updated", [r1, r2], DatabaseType.SQLite, ["Id"]);

        Assert.Equal("UPDATE \"Users\"\nSET \"Name\" = 'Updated', \"Role\" = 'Updated'\nWHERE \"Id\" IN (1, 2);", sql);
    }

    [Fact]
    public async Task OpenExecuteAndCopy_SingleAndBatch_UpdateRowsAndInvokeCallbacks()
    {
        var vm = new EditCellModalViewModel();
        var row = new QueryResultRow();
        row["Id"] = "7";
        row["Name"] = "Alice";

        string? executedSql = null;
        string? insertedSql = null;
        var updatedCalled = false;

        vm.ExecuteQueryDetailedCallback = sql =>
        {
            executedSql = sql;
            return Task.FromResult<(bool, string?)>((true, "1 row updated"));
        };
        vm.InsertQueryToEditorCallback = sql => insertedSql = sql;
        vm.OnUpdatedCallback = _ => updatedCalled = true;

        vm.Open(row, "Name", "Users", DatabaseType.SQLite, ["Id"]);
        Assert.True(vm.IsOpen);
        Assert.False(vm.IsBatchEdit);
        Assert.Equal("Alice", vm.OldValue);

        vm.NewValue = "Alicia";
        Assert.Contains("SET \"Name\" = 'Alicia'", vm.GeneratedQuery);

        vm.CopyQueryToEditorCommand.Execute(null);
        Assert.Equal(vm.GeneratedQuery, insertedSql);
        Assert.False(vm.IsOpen);

        vm.Open(row, "Name", "Users", DatabaseType.SQLite, ["Id"]);
        vm.NewValue = "Alicia";
        await vm.ExecuteAndSaveCommand.ExecuteAsync(null);

        Assert.Contains("WHERE \"Id\" = 7", executedSql);
        Assert.Equal("Alicia", row["Name"]);
        Assert.True(updatedCalled);
        Assert.Null(vm.IsSuccess);
        Assert.False(vm.IsOpen);

        // Batch edit failure leaves row untouched
        var r2 = new QueryResultRow();
        r2["Id"] = "8";
        r2["Name"] = "Bob";
        vm.ExecuteQueryDetailedCallback = _ => Task.FromResult<(bool, string?)>((false, "Constraint error"));
        vm.OpenBatch([row, r2], ["Name", "ROW #"], "Users", DatabaseType.SQLite, ["Id"]);
        Assert.True(vm.IsBatchEdit);
        Assert.Equal(2, vm.BatchRowCount);
        Assert.Equal(2, vm.BatchCellCount);

        vm.NewValue = "Blocked";
        await vm.ExecuteAndSaveCommand.ExecuteAsync(null);
        Assert.False(vm.IsSuccess);
        Assert.Equal("Alicia", row["Name"]);
        Assert.Equal("Bob", r2["Name"]);
        Assert.True(vm.IsOpen);

        vm.CancelCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }
}
