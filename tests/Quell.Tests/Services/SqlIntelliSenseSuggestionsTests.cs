using Microsoft.Data.Sqlite;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class SqlIntelliSenseSuggestionsTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_intellisense_suggestions");

    private static readonly List<string> StandardKeywords =
    [
        "SELECT", "FROM", "WHERE", "INSERT", "INSERT INTO", "UPDATE", "DELETE", "DELETE FROM",
        "JOIN", "INNER JOIN", "LEFT JOIN", "ON", "SET", "VALUES", "AND", "OR", "NOT", "IN",
        "IS", "NULL", "AS", "BY", "ORDER BY", "GROUP BY", "HAVING", "LIMIT", "UNION",
        "INT", "IDENTITY", "INDEX", "INTO", "EXISTS", "BETWEEN", "LIKE"
    ];

    private static readonly List<SqlSnippet> StandardSnippets =
    [
        new() { Keyword = "SELECT * FROM", Snippet = "SELECT * FROM ", Description = "Select all rows" },
        new() { Keyword = "INSERT INTO VALUES", Snippet = "INSERT INTO table (col) VALUES (val);", Description = "Insert row" },
        new() { Keyword = "UPDATE SET", Snippet = "UPDATE table SET col = val WHERE id = 1;", Description = "Update row" }
    ];

    private static readonly List<TableMetadata> SampleTables =
    [
        new() { SchemaName = "dbo", TableName = "Users", TableType = "TABLE" },
        new() { SchemaName = "dbo", TableName = "Profiles", TableType = "TABLE" },
        new() { SchemaName = "dbo", TableName = "Orders", TableType = "TABLE" },
        new() { SchemaName = "dbo", TableName = "Items", TableType = "TABLE" },
        new() { SchemaName = "sales", TableName = "Profiles", TableType = "TABLE" }
    ];

    private static readonly Dictionary<string, TableSchemaDetail> SampleSchemas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dbo.Users"] = new TableSchemaDetail(
            "dbo", "Users", "TABLE", DatabaseType.MSSQL,
            [
                new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "int", IsPrimaryKey = true },
                new ColumnMetadata { Ordinal = 2, Name = "Username", DataType = "nvarchar", MaxLength = 100 },
                new ColumnMetadata { Ordinal = 3, Name = "Email", DataType = "nvarchar", MaxLength = 255 }
            ],
            ["Id"], []),
        ["dbo.Profiles"] = new TableSchemaDetail(
            "dbo", "Profiles", "TABLE", DatabaseType.MSSQL,
            [
                new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "int", IsPrimaryKey = true },
                new ColumnMetadata { Ordinal = 2, Name = "DisplayName", DataType = "nvarchar", MaxLength = 120 },
                new ColumnMetadata { Ordinal = 3, Name = "Website", DataType = "nvarchar", MaxLength = 255 },
                new ColumnMetadata { Ordinal = 4, Name = "IsActive", DataType = "bit" },
                new ColumnMetadata { Ordinal = 5, Name = "IdentityNumber", DataType = "nvarchar", MaxLength = 50 },
                new ColumnMetadata
                {
                    Ordinal = 6, Name = "UserId", DataType = "int", IsForeignKey = true,
                    ForeignKey = new ForeignKeyRelation { ColumnName = "UserId", TargetTable = "Users", TargetColumn = "Id" }
                }
            ],
            ["Id"],
            [new ForeignKeyRelation { ColumnName = "UserId", TargetTable = "Users", TargetColumn = "Id" }]),
        ["sales.Profiles"] = new TableSchemaDetail(
            "sales", "Profiles", "TABLE", DatabaseType.MSSQL,
            [
                new ColumnMetadata { Ordinal = 1, Name = "SalesProfileId", DataType = "int", IsPrimaryKey = true },
                new ColumnMetadata { Ordinal = 2, Name = "Region", DataType = "nvarchar", MaxLength = 50 }
            ],
            ["SalesProfileId"], []),
        ["dbo.Orders"] = new TableSchemaDetail(
            "dbo", "Orders", "TABLE", DatabaseType.MSSQL,
            [
                new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "int", IsPrimaryKey = true },
                new ColumnMetadata { Ordinal = 2, Name = "OrderNumber", DataType = "nvarchar", MaxLength = 50 },
                new ColumnMetadata { Ordinal = 3, Name = "ProfileId", DataType = "int", IsForeignKey = true }
            ],
            ["Id"], [])
    };

    public void Dispose()
    {
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        SqlKeywordsService.Instance.ClearActiveTables();
        _temp.Dispose();
    }

    private static SqlSuggestionResult Run(
        string fullSql,
        string currentWord,
        bool showAll = false,
        int? caretOffset = null,
        IReadOnlyList<TableMetadata>? activeTables = null,
        Func<string, TableSchemaDetail?>? schemaLookup = null,
        bool isConnected = true,
        bool allowDemoFallback = false)
    {
        int caret = caretOffset ?? fullSql.Length;
        int start = Math.Max(0, caret - currentWord.Length);
        string textBefore = fullSql.Substring(0, start);
        return SqlIntelliSenseContext.BuildSuggestions(
            currentWord: currentWord,
            showAll: showAll,
            textBefore: textBefore,
            fullText: fullSql,
            caretOffset: caret,
            activeTables: activeTables ?? SampleTables,
            activeDatabaseName: "TestDb",
            keywords: StandardKeywords,
            snippets: StandardSnippets,
            cachedSchemaLookup: schemaLookup ?? (n => SampleSchemas.TryGetValue(n, out var s) ? s : null),
            isConnected: isConnected,
            allowDemoFallback: allowDemoFallback);
    }

    [Fact]
    public void ProfilesWhereId_SuggestsIdFirstWithPkBadge()
    {
        var result = Run("SELECT * FROM Profiles WHERE Id", "Id");

        Assert.Equal(SqlCompletionContext.Column, result.Context);
        Assert.NotEmpty(result.Items);
        Assert.Equal("Id", result.Items[0].Text);
        Assert.True(result.Items[0].IsColumn);
        Assert.Equal("PK", result.Items[0].Category);
        Assert.Contains("Profiles.Id", result.Items[0].Description?.ToString());
        Assert.Contains(result.Items, i => i.Text == "IdentityNumber" && i.IsColumn);
        Assert.Contains(result.Items, i => i.Text == "UserId" && i.IsColumn);
    }

    [Fact]
    public void ProfilesWhereLowercaseI_RanksPkIdAboveIsActiveAndKeywordsAndTables()
    {
        var result = Run("SELECT * FROM Profiles WHERE i", "i");

        Assert.Equal("Id", result.Items[0].Text);
        Assert.True(result.Items[0].IsColumn);
        Assert.Equal("PK", result.Items[0].Category);
        Assert.True(result.Items.FindIndex(x => x.Text == "IsActive") < result.Items.FindIndex(x => x.Text == "Items"));
        Assert.True(result.Items.FindIndex(x => x.Text == "IsActive") < result.Items.FindIndex(x => x.Text == "IN"));
    }

    [Fact]
    public void ProfilesWhereCtrlSpace_ShowsAllColumnsFirst()
    {
        var result = Run("SELECT * FROM Profiles WHERE ", "", showAll: true);

        Assert.Equal(SqlCompletionContext.Column, result.Context);
        Assert.Equal("Id", result.Items[0].Text);
        Assert.True(result.Items[0].IsColumn);
        Assert.All(result.Items.Take(6), item => Assert.True(item.IsColumn));
    }

    [Fact]
    public void MultilineProfilesWhereId_SuggestsIdFirst()
    {
        var sql = "SELECT *\r\nFROM Profiles\r\nWHERE Id";
        var result = Run(sql, "Id");

        Assert.Equal("Id", result.Items[0].Text);
        Assert.True(result.Items[0].IsColumn);
    }

    [Fact]
    public void SelectBeforeFrom_SuggestsColumnsFromTableLaterInStatement()
    {
        var sql = "SELECT Di FROM Profiles";
        var result = Run(sql, "Di", caretOffset: "SELECT Di".Length);

        Assert.Equal("DisplayName", result.Items[0].Text);
        Assert.True(result.Items[0].IsColumn);
    }

    [Fact]
    public void AliasDot_SuggestsOnlyQualifiedTableColumns()
    {
        var result = Run("SELECT * FROM Users u JOIN Profiles p ON u.Id = p.", "");

        Assert.True(result.QualifiedColumnsOnly);
        Assert.NotEmpty(result.Items);
        Assert.All(result.Items, i => Assert.True(i.IsColumn));
        Assert.Contains(result.Items, i => i.Text == "DisplayName");
        Assert.DoesNotContain(result.Items, i => i.Text == "Username");
        Assert.DoesNotContain(result.Items, i => i.IsKeyword || i.IsTable || i.IsSnippet);
    }

    [Fact]
    public void SchemaDot_SuggestsOnlyTablesInThatSchema()
    {
        var result = Run("SELECT * FROM sales.", "");

        Assert.True(result.HasSchemaDotContext);
        Assert.NotEmpty(result.Items);
        Assert.Single(result.Items);
        Assert.Equal("Profiles", result.Items[0].Text);
        Assert.True(result.Items[0].IsTable);

        var partial = Run("SELECT * FROM sales.Prof", "Prof");
        Assert.True(partial.HasSchemaDotContext);
        Assert.Single(partial.Items);
        Assert.Equal("Profiles", partial.Items[0].Text);

        var dboDot = Run("SELECT * FROM dbo.", "");
        Assert.True(dboDot.HasSchemaDotContext);
        Assert.All(dboDot.Items, i => Assert.True(i.IsTable));
        Assert.Contains(dboDot.Items, i => i.Text == "Profiles");
        Assert.DoesNotContain(dboDot.Items, i => i.Text == "sales.Profiles");
    }

    [Fact]
    public void SchemaQualifiedTable_SalesProfiles_DoesNotReturnDboProfilesColumns()
    {
        var result = Run("SELECT * FROM sales.Profiles WHERE S", "S");

        Assert.Equal("SalesProfileId", result.Items[0].Text);
        Assert.Contains("sales.Profiles.SalesProfileId", result.Items[0].Description?.ToString());
        Assert.DoesNotContain(result.Items, i => i.Text == "DisplayName");
    }

    [Fact]
    public void JoinedTablesDuplicateColumnName_DisambiguatesCategoryBadge()
    {
        var result = Run("SELECT * FROM Users u JOIN Profiles p ON u.Id = p.UserId WHERE Id", "Id");

        var idItems = result.Items.Where(i => i.IsColumn && i.Text == "Id").ToList();
        Assert.Equal(2, idItems.Count);
        Assert.Contains(idItems, i => i.Category.Contains("Users") && i.Category.Contains("PK"));
        Assert.Contains(idItems, i => i.Category.Contains("Profiles") && i.Category.Contains("PK"));
    }

    [Fact]
    public void AliasTypingInWhere_SuggestsStatementAliasNearTop()
    {
        var result = Run("SELECT * FROM Profiles p WHERE p", "p");

        Assert.Contains(result.Items.Take(3), i => i.Text == "p" && i.Category == "Alias");
    }

    [Fact]
    public void GeneralContextAfterFrom_RanksWhereAboveMatchingColumnWebsite()
    {
        var result = Run("SELECT * FROM Profiles W", "W");

        Assert.Equal(SqlCompletionContext.General, result.Context);
        Assert.Equal("WHERE", result.Items[0].Text);
        Assert.True(result.Items[0].IsKeyword);
        Assert.True(result.Items.FindIndex(i => i.Text == "WHERE") < result.Items.FindIndex(i => i.Text == "Website"));
    }

    [Fact]
    public void GeneralContextAfterOrder_RanksByAboveColumns()
    {
        var result = Run("SELECT * FROM Profiles ORDER B", "B");

        Assert.Equal(SqlCompletionContext.General, result.Context);
        Assert.Equal("BY", result.Items[0].Text);
    }

    [Fact]
    public void InsertColumnList_SuggestsTableColumnsFirst()
    {
        var result = Run("INSERT INTO Profiles (D", "D");

        Assert.Equal(SqlCompletionContext.Column, result.Context);
        Assert.Equal("DisplayName", result.Items[0].Text);
        Assert.True(result.Items[0].IsColumn);

        var secondCol = Run("INSERT INTO Profiles (Id, D", "D");
        Assert.Equal("DisplayName", secondCol.Items[0].Text);
    }

    [Fact]
    public void TableContextPartialWord_DoesNotSpamBackgroundSchemaLoads()
    {
        var result = Run("SELECT * FROM Pr", "Pr", schemaLookup: _ => null);

        Assert.Equal(SqlCompletionContext.Table, result.Context);
        Assert.Empty(result.MissingTablesToLoad);
        Assert.Equal("Profiles", result.Items[0].Text);
        Assert.True(result.Items[0].IsTable);
    }

    [Fact]
    public void TableContextExactActiveTable_PreloadsSchemaCacheWithoutSpam()
    {
        var result = Run("SELECT * FROM Profiles", "Profiles", schemaLookup: _ => null);

        Assert.Equal(SqlCompletionContext.Table, result.Context);
        Assert.Single(result.MissingTablesToLoad);
        Assert.Equal("dbo.Profiles", result.MissingTablesToLoad[0]);
    }

    [Fact]
    public void CteAndGhostTableInComments_DoNotTriggerBackgroundSchemaLoads()
    {
        var sql = """
            -- FROM GhostTable
            WITH ActiveProfiles AS (SELECT * FROM Profiles)
            SELECT * FROM ActiveProfiles WHERE Id
            """;
        var result = Run(sql, "Id", schemaLookup: _ => null);

        Assert.Contains("dbo.Profiles", result.MissingTablesToLoad);
        Assert.DoesNotContain(result.MissingTablesToLoad, t => t.Contains("ActiveProfiles", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(result.MissingTablesToLoad, t => t.Contains("GhostTable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MultiStatementSemicolon_SuggestsOnlyCurrentStatementColumns()
    {
        var sql = "SELECT * FROM Orders WHERE Id = 1; SELECT * FROM Profiles WHERE D";
        var result = Run(sql, "D");

        Assert.Equal("DisplayName", result.Items[0].Text);
        Assert.DoesNotContain(result.Items, i => i.Text == "OrderNumber");
    }

    [Fact]
    public void UncachedProfilesInWhere_FlagsSchemaLoadAndStillReturnsFallbackKeywords()
    {
        var result = Run("SELECT * FROM Profiles WHERE I", "I", schemaLookup: _ => null);

        Assert.Contains("dbo.Profiles", result.MissingTablesToLoad);
        Assert.NotEmpty(result.Items); // keywords/tables still available while schema loads
    }

    [Fact]
    public void UncachedAliasDot_FlagsSchemaLoadAndHidesUnrelatedKeywords()
    {
        var result = Run("SELECT * FROM Profiles p WHERE p.", "", schemaLookup: _ => null);

        Assert.True(result.QualifiedColumnsOnly);
        Assert.Contains("dbo.Profiles", result.MissingTablesToLoad);
        Assert.Empty(result.Items); // triggers Hide(), then SchemaLoaded re-opens
    }

    [Fact]
    public void OfflineDemoMode_SuggestsUsersColumnsWithoutConnection()
    {
        var result = Run(
            "SELECT * FROM Users WHERE I",
            "I",
            activeTables: [],
            schemaLookup: _ => null,
            isConnected: false,
            allowDemoFallback: true);

        Assert.Equal("Id", result.Items[0].Text);
        Assert.True(result.Items[0].IsColumn);
        Assert.Empty(result.MissingTablesToLoad);
    }

    [Fact]
    public void ComputeCommitInsertionText_AvoidsDoubleSpacesAndDelimiterSpaces()
    {
        var col = new SqlCompletionData("Id", isColumn: true);
        var snip = new SqlCompletionData("SEL", isSnippet: true, insertionText: "SELECT * FROM ");

        Assert.Equal("Id ", SqlIntelliSenseContext.ComputeCommitInsertionText(col, null));
        Assert.Equal("Id", SqlIntelliSenseContext.ComputeCommitInsertionText(col, ' '));
        Assert.Equal("Id", SqlIntelliSenseContext.ComputeCommitInsertionText(col, ','));
        Assert.Equal("Id", SqlIntelliSenseContext.ComputeCommitInsertionText(col, ')'));
        Assert.Equal("Id", SqlIntelliSenseContext.ComputeCommitInsertionText(col, ';'));
        Assert.Equal("SELECT * FROM ", SqlIntelliSenseContext.ComputeCommitInsertionText(snip, null));
    }

    [Fact]
    public async Task LiveSqliteEndToEnd_BuildSuggestions_FindsProfilesIdAfterSchemaLoad()
    {
        var dbPath = _temp.GetPath("e2e.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Profiles (
                    Id INTEGER PRIMARY KEY,
                    DisplayName TEXT NOT NULL,
                    Email TEXT
                );
                CREATE TABLE Orders (
                    Id INTEGER PRIMARY KEY,
                    ProfileId INTEGER,
                    FOREIGN KEY (ProfileId) REFERENCES Profiles(Id)
                );
                """;
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        var cfg = new DatabaseConnectionConfig { Id = 9950, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "e2e" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        var tables = await metadata.GetTablesAsync(cfg.ConnectionKey, forceRefresh: true);
        var sql = "SELECT * FROM Profiles WHERE Id";

        // Step 1: before schema is cached, BuildSuggestions requests Profiles schema load
        var before = SqlIntelliSenseContext.BuildSuggestions(
            "Id", false, "SELECT * FROM Profiles WHERE ", sql, sql.Length,
            tables, "e2e", StandardKeywords, StandardSnippets,
            n => metadata.TryGetCachedTableSchema(n, cfg.ConnectionKey),
            isConnected: true, allowDemoFallback: false);
        Assert.Contains("Profiles", before.MissingTablesToLoad);

        // Step 2: background loader fetches & caches schema
        Assert.NotNull(await metadata.GetTableSchemaAsync("Profiles", cfg.ConnectionKey));

        // Step 3: refresh yields Id as #1 PK column suggestion
        var after = SqlIntelliSenseContext.BuildSuggestions(
            "Id", false, "SELECT * FROM Profiles WHERE ", sql, sql.Length,
            tables, "e2e", StandardKeywords, StandardSnippets,
            n => metadata.TryGetCachedTableSchema(n, cfg.ConnectionKey),
            isConnected: true, allowDemoFallback: false);
        Assert.Empty(after.MissingTablesToLoad);
        Assert.Equal("Id", after.Items[0].Text);
        Assert.True(after.Items[0].IsColumn);
        Assert.Equal("PK", after.Items[0].Category);
    }

    [Fact]
    public async Task LiveSqlite_EmptySchemaIsNotCachedAndThreePartNameSucceeds()
    {
        var dbPath = _temp.GetPath("resilient.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE Profiles (Id INTEGER PRIMARY KEY, Bio TEXT);";
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        var cfg = new DatabaseConnectionConfig { Id = 9951, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "resilient" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        // Non-existent table must not be cached as empty
        Assert.Null(await metadata.GetTableSchemaAsync("NoSuchTable", cfg.ConnectionKey));
        Assert.Null(metadata.TryGetCachedTableSchema("NoSuchTable", cfg.ConnectionKey));

        // 3-part name resolves cleanly
        var detail = await metadata.GetTableSchemaAsync("[resilient].[main].[Profiles]", cfg.ConnectionKey);
        Assert.NotNull(detail);
        Assert.Contains(detail!.Columns, c => c.Name == "Id");
        Assert.Contains(detail.Columns, c => c.Name == "Bio");
    }
}
