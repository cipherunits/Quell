using Microsoft.Data.Sqlite;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class SqlIntelliSenseContextTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_intellisense");

    public void Dispose()
    {
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        _temp.Dispose();
    }

    [Fact]
    public void SqlCompletionData_IsColumn_SetsFlagsAndDefaults()
    {
        var col = new SqlCompletionData("Id", isColumn: true);
        Assert.True(col.IsColumn);
        Assert.False(col.IsKeyword);
        Assert.False(col.IsTable);
        Assert.False(col.IsSnippet);
        Assert.Equal("Column", col.Category);
        Assert.Contains("Column:", col.Description?.ToString());
        Assert.Contains("[Column]", col.Content.ToString());
    }

    [Theory]
    [InlineData("SELECT * FROM ", SqlCompletionContext.Table)]
    [InlineData("SELECT * FROM Users INNER JOIN ", SqlCompletionContext.Table)]
    [InlineData("SELECT * FROM Users, ", SqlCompletionContext.Table)]
    [InlineData("INSERT INTO ", SqlCompletionContext.Table)]
    [InlineData("UPDATE ", SqlCompletionContext.Table)]
    [InlineData("SELECT * FROM Profiles WHERE ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles WHERE Id = 1 AND ", SqlCompletionContext.Column)]
    [InlineData("SELECT ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles ORDER BY ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles GROUP BY ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles HAVING ", SqlCompletionContext.Column)]
    [InlineData("UPDATE Profiles SET ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Users u JOIN Orders o ON ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles p WHERE p.", SqlCompletionContext.Column)]
    public void DetectContext_IdentifiesTableAndColumnPositions(string textBefore, SqlCompletionContext expected)
    {
        Assert.Equal(expected, SqlIntelliSenseContext.DetectContext(textBefore));
    }

    [Theory]
    [InlineData("SELECT * FROM Profiles p WHERE p.", "p")]
    [InlineData("SELECT * FROM Profiles WHERE Profiles.", "Profiles")]
    [InlineData("SELECT * FROM dbo.Profiles WHERE dbo.Profiles.", "dbo.Profiles")]
    [InlineData("SELECT * FROM [dbo].[Profiles] WHERE [Profiles].", "Profiles")]
    [InlineData("SELECT * FROM Profiles WHERE ", null)]
    public void GetQualifierBeforeWord_ExtractsQualifierOrReturnsNull(string textBefore, string? expected)
    {
        Assert.Equal(expected, SqlIntelliSenseContext.GetQualifierBeforeWord(textBefore));
    }

    [Fact]
    public void ExtractCurrentStatement_IsolatesStatementContainingCaretAndIgnoresQuotedSemicolons()
    {
        var sql = "SELECT * FROM Roles WHERE Name = 'a;b'; -- comment;\nSELECT * FROM Profiles WHERE Id";
        int caret = sql.Length;

        var stmt = SqlIntelliSenseContext.ExtractCurrentStatement(sql, caret);
        Assert.Contains("FROM Profiles", stmt);
        Assert.DoesNotContain("FROM Roles", stmt);

        int firstCaret = sql.IndexOf("Roles", StringComparison.Ordinal) + 2;
        var firstStmt = SqlIntelliSenseContext.ExtractCurrentStatement(sql, firstCaret);
        Assert.Contains("FROM Roles", firstStmt);
        Assert.Contains("'a;b'", firstStmt);
        Assert.DoesNotContain("Profiles", firstStmt);
    }

    [Fact]
    public void ExtractTableReferences_ParsesFromJoinAliasesQuotedNamesAndCommaLists()
    {
        var sql = "SELECT * FROM [dbo].[Profiles] AS p INNER JOIN \"public\".\"Users\" u ON p.UserId = u.Id";
        var refs = SqlIntelliSenseContext.ExtractTableReferences(sql);

        Assert.Contains(refs, r => r.TableName == "dbo.Profiles" && r.Alias == "p");
        Assert.Contains(refs, r => r.TableName == "public.Users" && r.Alias == "u");

        var commaRefs = SqlIntelliSenseContext.ExtractTableReferences("SELECT * FROM Profiles, Roles r WHERE r.Id = 1");
        Assert.Contains(commaRefs, r => r.TableName == "Profiles");
        Assert.Contains(commaRefs, r => r.TableName == "Roles" && r.Alias == "r");

        // Must NOT capture SQL keywords like WHERE as an alias
        var noAliasRefs = SqlIntelliSenseContext.ExtractTableReferences("SELECT * FROM Profiles WHERE Id");
        var prof = Assert.Single(noAliasRefs);
        Assert.Equal("Profiles", prof.TableName);
        Assert.Null(prof.Alias);
    }

    [Fact]
    public void MatchQualifierTables_ResolvesAliasFullNameAndActiveTableFallback()
    {
        var refs = new List<SqlTableReference>
        {
            new("dbo.Profiles", "p"),
            new("dbo.Users", "u")
        };
        var active = new List<TableMetadata>
        {
            new() { SchemaName = "dbo", TableName = "Profiles", TableType = "TABLE" },
            new() { SchemaName = "dbo", TableName = "Roles", TableType = "TABLE" }
        };

        Assert.Equal("dbo.Profiles", Assert.Single(SqlIntelliSenseContext.MatchQualifierTables(refs, "p", active)).TableName);
        Assert.Equal("dbo.Profiles", Assert.Single(SqlIntelliSenseContext.MatchQualifierTables(refs, "Profiles", active)).TableName);
        Assert.Equal("dbo.Roles", Assert.Single(SqlIntelliSenseContext.MatchQualifierTables(refs, "Roles", active)).TableName);
    }

    [Fact]
    public async Task LiveSqlite_ProfilesWhereId_ResolvesCachedSchemaColumnsWithPkAndFk()
    {
        var dbPath = _temp.GetPath("profiles.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Users (Id INTEGER PRIMARY KEY, Username TEXT NOT NULL);
                CREATE TABLE Profiles (
                    Id INTEGER PRIMARY KEY,
                    DisplayName TEXT NOT NULL,
                    Bio TEXT,
                    UserId INTEGER NOT NULL,
                    FOREIGN KEY (UserId) REFERENCES Users(Id)
                );
                """;
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        await session.DisconnectAllAsync();
        metadata.ClearAllCaches();

        var cfg = new DatabaseConnectionConfig { Id = 9901, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "profiles" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        var tables = await metadata.GetTablesAsync(cfg.ConnectionKey, forceRefresh: true);
        // Before caching Profiles schema, ResolveColumns flags it as missing for background load
        var stmt = "SELECT * FROM Profiles WHERE Id";
        var refs = SqlIntelliSenseContext.ExtractTableReferences(stmt);
        var beforeCols = SqlIntelliSenseContext.ResolveColumns(
            refs,
            tables,
            name => metadata.TryGetCachedTableSchema(name, cfg.ConnectionKey),
            allowDemoFallback: false,
            out var missingBefore);

        Assert.Empty(beforeCols);
        Assert.Contains("Profiles", missingBefore);

        // Once cached (via sidebar expand or background fetch), Id / DisplayName / Bio / UserId resolve instantly
        Assert.NotNull(await metadata.GetTableSchemaAsync("Profiles", cfg.ConnectionKey));
        var cached = metadata.TryGetCachedTableSchema("Profiles", cfg.ConnectionKey);
        Assert.NotNull(cached);

        var afterCols = SqlIntelliSenseContext.ResolveColumns(
            refs,
            tables,
            name => metadata.TryGetCachedTableSchema(name, cfg.ConnectionKey),
            allowDemoFallback: false,
            out var missingAfter);

        Assert.Empty(missingAfter);
        Assert.Contains(afterCols, c => c.ColumnName == "Id" && c.IsPrimaryKey);
        Assert.Contains(afterCols, c => c.ColumnName == "DisplayName");
        Assert.Contains(afterCols, c => c.ColumnName == "UserId" && c.IsForeignKey && c.ForeignKeyTarget == "Users.Id");
    }

    [Fact]
    public void OfflineDemoFallback_RespectsFlag()
    {
        var refs = new List<SqlTableReference> { new("Users") };
        var demoCols = SqlIntelliSenseContext.ResolveColumns(refs, [], _ => null, allowDemoFallback: true, out var missingDemo);
        Assert.NotEmpty(demoCols);
        Assert.Contains(demoCols, c => c.ColumnName == "Id");
        Assert.Empty(missingDemo);

        var liveCols = SqlIntelliSenseContext.ResolveColumns(refs, [], _ => null, allowDemoFallback: false, out var missingLive);
        Assert.Empty(liveCols);
        Assert.Contains("Users", missingLive);
    }
}
