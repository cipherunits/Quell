using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class SqlKeywordsAndCompletionTests
{
    [Fact]
    public void SqlKeywordsService_InitializesWithFallbackKeywordsAndRegex()
    {
        var svc = new SqlKeywordsService();

        Assert.Equal(DatabaseType.MSSQL, svc.CurrentDialect);
        Assert.NotEmpty(svc.Keywords);
        Assert.Contains("SELECT", svc.Keywords, StringComparer.OrdinalIgnoreCase);
        Assert.NotNull(svc.KeywordRegex);
        Assert.Matches(svc.KeywordRegex!, "select * from Users");
        Assert.DoesNotMatch(svc.KeywordRegex, "myselectable");
    }

    [Fact]
    public void SqlKeywordsService_UpdateAndClearActiveTables_WorksCorrectly()
    {
        var svc = new SqlKeywordsService();
        var tables = new[]
        {
            new TableMetadata { SchemaName = "dbo", TableName = "Users", TableType = "TABLE" },
            new TableMetadata { SchemaName = "dbo", TableName = "Orders", TableType = "TABLE" }
        };

        svc.UpdateActiveTables("SalesDb", tables);

        Assert.Equal("SalesDb", svc.ActiveDatabaseName);
        Assert.Equal(2, svc.ActiveTables.Count);

        svc.ClearActiveTables();

        Assert.Equal(string.Empty, svc.ActiveDatabaseName);
        Assert.Empty(svc.ActiveTables);
    }

    [Theory]
    [InlineData(DatabaseType.MSSQL)]
    [InlineData(DatabaseType.PostgreSQL)]
    [InlineData(DatabaseType.MySQL)]
    [InlineData(DatabaseType.SQLite)]
    public async Task SqlKeywordsService_LoadKeywordsFromDatabaseAsync_LoadsDialectKeywords(DatabaseType dialect)
    {
        await DatabaseStorageService.Instance.InitializeAsync();
        var svc = new SqlKeywordsService();

        await svc.LoadKeywordsFromDatabaseAsync(dialect);

        Assert.Equal(dialect, svc.CurrentDialect);
        Assert.NotEmpty(svc.Keywords);
        Assert.NotNull(svc.KeywordRegex);
        Assert.NotEmpty(svc.Snippets);
    }

    [Fact]
    public void SqlCompletionData_FlagsDescriptionAndToString_WorkCorrectly()
    {
        var kw = new SqlCompletionData("SELECT", "Select clause", priority: 2.0);
        Assert.True(kw.IsKeyword);
        Assert.False(kw.IsSnippet);
        Assert.False(kw.IsTable);
        Assert.Equal("SELECT", kw.InsertionText);
        Assert.Equal("SELECT", kw.ToString());
        Assert.Equal("Select clause", kw.Description);
        Assert.Equal(2.0, kw.Priority);
        Assert.Null(kw.Image);

        var snip = new SqlCompletionData("SEL*", "Snippet desc", isSnippet: true, insertionText: "SELECT * FROM ");
        Assert.True(snip.IsSnippet);
        Assert.False(snip.IsKeyword);
        Assert.Equal("SELECT * FROM ", snip.InsertionText);

        var table = new SqlCompletionData("Users", "Table desc", isTable: true, category: "TABLE");
        Assert.True(table.IsTable);
        Assert.False(table.IsKeyword);
        Assert.Equal("TABLE", table.Category);
    }

    [Fact]
    public void SqlCompletionData_Complete_NullTextAreaOrSegment_DoesNotThrow()
    {
        var data = new SqlCompletionData("SELECT", insertionText: "SELECT");
        var ex = Record.Exception(() =>
            data.Complete(null!, new TextSegment { StartOffset = 0, Length = 3 }, EventArgs.Empty));
        Assert.Null(ex);
    }

    [Fact]
    public void SqlKeywordColorizer_CanBeConstructed()
    {
        var colorizer = new SqlKeywordColorizer();
        Assert.NotNull(colorizer);
    }
}
