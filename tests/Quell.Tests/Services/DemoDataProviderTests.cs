using Quell.Services.DemoData;

namespace Quell.Tests.Services;

public class DemoDataProviderTests
{
    [Fact]
    public void GetSampleTableNames_ContainsExpectedTables()
    {
        var names = DemoDataProvider.GetSampleTableNames();

        Assert.Equal(4, names.Count);
        Assert.Contains("Users", names);
        Assert.Contains("Orders", names);
        Assert.Contains("Products", names);
        Assert.Contains("Roles", names);
    }

    [Theory]
    [InlineData("dbo.Users", "Users")]
    [InlineData("[dbo].[Orders]", "Orders")]
    [InlineData("`public`.`Roles`", "Roles")]
    [InlineData("\"main\".\"Users\"", "Users")]
    [InlineData("  Users  ", "Users")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void NormalizeTableName_StripsSchemaAndQuotes(string? input, string expected)
    {
        Assert.Equal(expected, DemoDataProvider.NormalizeTableName(input));
    }

    [Theory]
    [InlineData("Users", true)]
    [InlineData("dbo.Users", true)]
    [InlineData("[dbo].[Roles]", true)]
    [InlineData("Orders", true)]
    [InlineData("Courses", true)]
    [InlineData("Departments", true)]
    [InlineData("NonExistentTable", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSampleTableName_ReturnsExpectedResult(string? tableName, bool expected)
    {
        Assert.Equal(expected, DemoDataProvider.IsSampleTableName(tableName));
    }

    [Fact]
    public void GetDefaultUsersDataset_HasColumnsRowsPksAndFks()
    {
        var dataset = DemoDataProvider.GetDefaultUsersDataset();

        Assert.Equal("Users", dataset.TableName);
        Assert.NotEmpty(dataset.Columns);
        Assert.NotEmpty(dataset.Rows);
        Assert.NotEmpty(dataset.PrimaryKeys);
        Assert.NotEmpty(dataset.ForeignKeys);
    }

    [Theory]
    [InlineData("Users")]
    [InlineData("Orders")]
    [InlineData("Roles")]
    [InlineData("Courses")]
    [InlineData("Departments")]
    [InlineData("CustomUnknown")]
    public void GetSampleTable_ReturnsNonEmptyDataset(string tableName)
    {
        var (dataset, _) = DemoDataProvider.GetSampleTable(tableName);

        Assert.NotEmpty(dataset.Columns);
        Assert.NotEmpty(dataset.Rows);
    }

    [Fact]
    public void GetSampleTable_WithMatchingFilter_ReturnsMatchedRow()
    {
        var (dataset, matched) = DemoDataProvider.GetSampleTable("Roles", "TITLE", "Developer");

        Assert.Equal("Roles", dataset.TableName);
        Assert.NotNull(matched);
        Assert.Equal("Developer", matched!["TITLE"]);
    }

    [Fact]
    public void GetSampleTable_WithNonMatchingFilter_OnKnownTable_ReturnsNullMatchedRow()
    {
        var (_, matched) = DemoDataProvider.GetSampleTable("Roles", "TITLE", "NonExistentRoleXYZ");

        Assert.Null(matched);
    }

    [Fact]
    public void GetSampleRow_FindsRowByColumnAndValue()
    {
        var row = DemoDataProvider.GetSampleRow("Roles", "TITLE", "Developer");

        Assert.NotNull(row);
        Assert.Equal("Developer", row!["TITLE"]);
    }

    [Fact]
    public void GetSampleTableMetadata_ReturnsColumnsPksAndFks()
    {
        var meta = DemoDataProvider.GetSampleTableMetadata("Users");

        Assert.NotEmpty(meta.Columns);
        Assert.NotEmpty(meta.PrimaryKeys);
        Assert.NotEmpty(meta.ForeignKeys);
    }

    [Theory]
    [InlineData("Users")]
    [InlineData("Orders")]
    [InlineData("Products")]
    [InlineData("Roles")]
    [InlineData("OtherTable")]
    public void GetSampleSchemaColumns_ReturnsPopulatedColumns(string tableName)
    {
        var cols = DemoDataProvider.GetSampleSchemaColumns(tableName);

        Assert.NotEmpty(cols);
        Assert.All(cols, c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Name));
            Assert.False(string.IsNullOrWhiteSpace(c.DataType));
        });
    }

    [Fact]
    public void GetSampleImportColumns_ReturnsExpectedRequiredAndPkColumns()
    {
        var cols = DemoDataProvider.GetSampleImportColumns();

        Assert.NotEmpty(cols);
        Assert.Contains(cols, c => c.IsPrimaryKey);
        Assert.Contains(cols, c => c.IsRequired);
    }

    [Fact]
    public void GetSampleDiagramTables_ContainsRelatedTables()
    {
        var tables = DemoDataProvider.GetSampleDiagramTables();

        Assert.True(tables.Count >= 3);
        Assert.Contains(tables, t => t.Columns.Any(c => c.IsPrimaryKey));
        Assert.Contains(tables, t => t.Columns.Any(c => c.IsForeignKey));
    }
}
