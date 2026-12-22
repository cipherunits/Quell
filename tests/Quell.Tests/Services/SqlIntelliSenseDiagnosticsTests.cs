using Microsoft.Data.Sqlite;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class SqlIntelliSenseDiagnosticsTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_intellisense_diag");

    public void Dispose()
    {
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        SqlKeywordsService.Instance.ClearActiveTables();
        _temp.Dispose();
    }

    [Theory]
    [InlineData("INSERT INTO Profiles (", SqlCompletionContext.Column)]
    [InlineData("INSERT INTO Profiles (Id, ", SqlCompletionContext.Column)]
    [InlineData("INSERT INTO Profiles (Id, Display", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles ORDER ", SqlCompletionContext.General)]
    [InlineData("SELECT * FROM Profiles GROUP ", SqlCompletionContext.General)]
    [InlineData("SELECT * FROM Profiles WHERE Id IS ", SqlCompletionContext.General)]
    [InlineData("SELECT * FROM Profiles WHERE Id IS NOT ", SqlCompletionContext.General)]
    [InlineData("SELECT * FROM Profiles WHERE Bio = 'test WHERE ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles -- FROM Other\nWHERE ", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles /* FROM Other */ WHERE ", SqlCompletionContext.Column)]
    public void DetectContext_EdgeCases_MatchesExpectedSqlPosition(string textBefore, SqlCompletionContext expected)
    {
        Assert.Equal(expected, SqlIntelliSenseContext.DetectContext(textBefore));
    }

    [Fact]
    public void ExtractTableReferences_IgnoresCommentsAndStringLiterals()
    {
        var sql = """
            -- old query: SELECT * FROM GhostCommentTable
            /* block: JOIN GhostBlockTable ON 1=1 */
            SELECT * FROM Profiles WHERE Bio = 'copied from GhostStringTable' AND Id
            """;

        var refs = SqlIntelliSenseContext.ExtractTableReferences(sql);

        Assert.Single(refs);
        Assert.Equal("Profiles", refs[0].TableName);
    }

    [Fact]
    public void ExtractTableReferences_DoesNotCaptureTableHintWithAsAlias()
    {
        var refs = SqlIntelliSenseContext.ExtractTableReferences("SELECT * FROM Profiles WITH (NOLOCK) WHERE Id");

        var prof = Assert.Single(refs);
        Assert.Equal("Profiles", prof.TableName);
        Assert.Null(prof.Alias);
    }

    [Fact]
    public void ExtractTableReferences_HandlesDeleteWithoutFromAndTopClause()
    {
        var deleteRefs = SqlIntelliSenseContext.ExtractTableReferences("DELETE Profiles WHERE Id = 1");
        Assert.Contains(deleteRefs, r => r.TableName.Equals("Profiles", StringComparison.OrdinalIgnoreCase));

        var deleteTopRefs = SqlIntelliSenseContext.ExtractTableReferences("DELETE TOP (10) FROM Profiles WHERE Id = 1");
        Assert.Contains(deleteTopRefs, r => r.TableName.Equals("Profiles", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExtractTableReferences_DoesNotSplitCommaInsideFunctionCallInFromClause()
    {
        var refs = SqlIntelliSenseContext.ExtractTableReferences("SELECT * FROM dbo.MyFunc(1, 2) AS f, Profiles p WHERE p.");

        Assert.Contains(refs, r => r.TableName == "Profiles" && r.Alias == "p");
        Assert.DoesNotContain(refs, r => r.TableName == "2");
    }

    [Fact]
    public void ResolveColumns_MultiSchemaSameBareName_DoesNotCrossSchemas()
    {
        var activeTables = new List<TableMetadata>
        {
            new() { SchemaName = "Auth", TableName = "Profiles", TableType = "TABLE" },
            new() { SchemaName = "dbo", TableName = "Profiles", TableType = "TABLE" }
        };

        var authSchema = new TableSchemaDetail(
            "Auth", "Profiles", "TABLE", DatabaseType.MSSQL,
            [new ColumnMetadata { Ordinal = 1, Name = "AuthSecret", DataType = "nvarchar" }],
            [], []);

        var dboSchema = new TableSchemaDetail(
            "dbo", "Profiles", "TABLE", DatabaseType.MSSQL,
            [new ColumnMetadata { Ordinal = 1, Name = "DisplayName", DataType = "nvarchar" }],
            [], []);

        TableSchemaDetail? Lookup(string name) => name.ToLowerInvariant() switch
        {
            "auth.profiles" => authSchema,
            "dbo.profiles" => dboSchema,
            "profiles" => authSchema, // simulate bare cache entry from another schema
            _ => null
        };

        // Explicit dbo.Profiles must resolve dbo.Profiles, NOT Auth.Profiles
        var refs = new List<SqlTableReference> { new("dbo.Profiles") };
        var cols = SqlIntelliSenseContext.ResolveColumns(refs, activeTables, Lookup, allowDemoFallback: false, out var missing);
        Assert.Empty(missing);
        Assert.Contains(cols, c => c.ColumnName == "DisplayName");
        Assert.DoesNotContain(cols, c => c.ColumnName == "AuthSecret");

        // When dbo.Profiles is NOT cached, must NOT bleed Auth.Profiles from bare "Profiles" lookup
        TableSchemaDetail? MissingDboLookup(string name) => name.ToLowerInvariant() switch
        {
            "auth.profiles" => authSchema,
            "profiles" => authSchema,
            _ => null
        };

        var colsMissing = SqlIntelliSenseContext.ResolveColumns(refs, activeTables, MissingDboLookup, allowDemoFallback: false, out var missingDbo);
        Assert.Empty(colsMissing);
        Assert.Contains("dbo.Profiles", missingDbo);
    }

    [Fact]
    public async Task DatabaseMetadataService_TryGetCachedTableSchema_DoesNotLeakDifferentSchema()
    {
        var dbPath = _temp.GetPath("multi.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE Profiles (Id INTEGER PRIMARY KEY, Name TEXT);";
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        var cfg = new DatabaseConnectionConfig { Id = 9910, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "multi" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        // Cache bare "Profiles" (main schema)
        Assert.NotNull(await metadata.GetTableSchemaAsync("Profiles", cfg.ConnectionKey));

        // Asking for an explicit different schema MUST NOT return main.Profiles
        Assert.Null(metadata.TryGetCachedTableSchema("other_schema.Profiles", cfg.ConnectionKey));
    }

    [Fact]
    public async Task DatabaseMetadataService_GetTableSchemaAsync_ParsesThreePartNames()
    {
        var dbPath = _temp.GetPath("threepart.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE Profiles (Id INTEGER PRIMARY KEY, DisplayName TEXT);";
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        var cfg = new DatabaseConnectionConfig { Id = 9915, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "threepart" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        var detail = await metadata.GetTableSchemaAsync("[MyDb].[main].[Profiles]", cfg.ConnectionKey);
        Assert.NotNull(detail);
        Assert.Equal("Profiles", detail!.TableName);
        Assert.Contains(detail.Columns, c => c.Name == "Id");
    }

    [Fact]
    public async Task DatabaseSessionService_DisconnectAllAndSetActiveSession_SyncActiveTables()
    {
        var db1 = _temp.GetPath("db1.db");
        var db2 = _temp.GetPath("db2.db");
        foreach (var (p, t) in new[] { (db1, "Profiles"), (db2, "Orders") })
        {
            using var conn = new SqliteConnection($"Data Source={p}");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE TABLE {t} (Id INTEGER PRIMARY KEY);";
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var cfg1 = new DatabaseConnectionConfig { Id = 9921, DatabaseType = DatabaseType.SQLite, FilePath = db1, Database = "db1" };
        var cfg2 = new DatabaseConnectionConfig { Id = 9922, DatabaseType = DatabaseType.SQLite, FilePath = db2, Database = "db2" };

        Assert.True((await session.ConnectAsync(cfg1)).Success);
        await session.GetTablesAsync(cfg1.ConnectionKey);
        Assert.Contains(SqlKeywordsService.Instance.ActiveTables, t => t.TableName == "Profiles");

        Assert.True((await session.ConnectAsync(cfg2)).Success);
        // cfg2 has no cached tables yet, so ActiveTables must NOT still contain db1's Profiles
        Assert.True(session.SetActiveSession(cfg2.ConnectionKey) || session.ActiveSession?.Key == cfg2.ConnectionKey);
        Assert.DoesNotContain(SqlKeywordsService.Instance.ActiveTables, t => t.TableName == "Profiles");

        // Now populate db2 tables, then switch back to db1 and back to db2
        await session.GetTablesAsync(cfg2.ConnectionKey);
        Assert.Contains(SqlKeywordsService.Instance.ActiveTables, t => t.TableName == "Orders");

        Assert.True(session.SetActiveSession(cfg1.ConnectionKey));
        Assert.Contains(SqlKeywordsService.Instance.ActiveTables, t => t.TableName == "Profiles");
        Assert.DoesNotContain(SqlKeywordsService.Instance.ActiveTables, t => t.TableName == "Orders");

        await session.DisconnectAllAsync();
        Assert.Empty(SqlKeywordsService.Instance.ActiveTables);
    }

    [Theory]
    [InlineData("SELECT * FROM [", SqlCompletionContext.Table)]
    [InlineData("SELECT * FROM \"", SqlCompletionContext.Table)]
    [InlineData("SELECT * FROM `", SqlCompletionContext.Table)]
    [InlineData("SELECT * FROM [dbo].[", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles WHERE [", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Profiles p WHERE p.[", SqlCompletionContext.Column)]
    [InlineData("SELECT * FROM Users INNER JOIN [", SqlCompletionContext.Table)]
    public void DetectContext_BracketedAndQuotedIdentifiers_DetectedAccurately(string textBefore, SqlCompletionContext expected)
    {
        Assert.Equal(expected, SqlIntelliSenseContext.DetectContext(textBefore));
    }

    [Theory]
    [InlineData("SELECT * FROM [dbo].[", "dbo")]
    [InlineData("SELECT * FROM dbo.[", "dbo")]
    [InlineData("SELECT * FROM [DevVidansDb].[dbo].[", "DevVidansDb.dbo")]
    [InlineData("SELECT * FROM Profiles p WHERE p.[", "p")]
    [InlineData("SELECT * FROM \"public\".\"", "public")]
    public void GetQualifierBeforeWord_HandlesOpeningBracketOrQuoteAfterDot(string textBefore, string expected)
    {
        Assert.Equal(expected, SqlIntelliSenseContext.GetQualifierBeforeWord(textBefore));
    }

    [Fact]
    public void BuildSuggestions_BracketedTableAndSchemaDot_SuggestsTablesFirstNotKeywords()
    {
        var tables = new List<TableMetadata>
        {
            new() { SchemaName = "dbo", TableName = "Profiles", TableType = "BASE TABLE" },
            new() { SchemaName = "dbo", TableName = "Users", TableType = "BASE TABLE" },
            new() { SchemaName = "dbo", TableName = "Orders", TableType = "BASE TABLE" },
            new() { SchemaName = "sales", TableName = "Invoices", TableType = "BASE TABLE" }
        };
        var keywords = new List<string> { "SELECT", "FROM", "WHERE", "UPDATE", "UNION", "ORDER BY", "ON", "OR", "PRIMARY", "PROCEDURE" };

        // SELECT * FROM [U -> Users MUST beat UPDATE and UNION
        var bracketed = SqlIntelliSenseContext.BuildSuggestions(
            currentWord: "U",
            showAll: false,
            textBefore: "SELECT * FROM [",
            fullText: "SELECT * FROM [U",
            caretOffset: "SELECT * FROM [U".Length,
            activeTables: tables,
            activeDatabaseName: "DevVidansDb",
            keywords: keywords,
            snippets: [],
            cachedSchemaLookup: _ => null,
            isConnected: true,
            allowDemoFallback: false);

        Assert.Equal(SqlCompletionContext.Table, bracketed.Context);
        Assert.NotEmpty(bracketed.Items);
        Assert.Equal("Users", bracketed.Items[0].Text);
        Assert.True(bracketed.Items[0].IsTable);

        // SELECT * FROM [dbo].[P -> Profiles ONLY (schema-dot tables, NO keywords!)
        var bracketedSchema = SqlIntelliSenseContext.BuildSuggestions(
            currentWord: "P",
            showAll: false,
            textBefore: "SELECT * FROM [dbo].[",
            fullText: "SELECT * FROM [dbo].[P",
            caretOffset: "SELECT * FROM [dbo].[P".Length,
            activeTables: tables,
            activeDatabaseName: "DevVidansDb",
            keywords: keywords,
            snippets: [],
            cachedSchemaLookup: _ => null,
            isConnected: true,
            allowDemoFallback: false);

        Assert.True(bracketedSchema.HasSchemaDotContext);
        Assert.Single(bracketedSchema.Items);
        Assert.Equal("Profiles", bracketedSchema.Items[0].Text);
        Assert.True(bracketedSchema.Items[0].IsTable);

        // 3-part name: SELECT * FROM [DevVidansDb].[dbo].[P
        var threePartSchema = SqlIntelliSenseContext.BuildSuggestions(
            currentWord: "P",
            showAll: false,
            textBefore: "SELECT * FROM [DevVidansDb].[dbo].[",
            fullText: "SELECT * FROM [DevVidansDb].[dbo].[P",
            caretOffset: "SELECT * FROM [DevVidansDb].[dbo].[P".Length,
            activeTables: tables,
            activeDatabaseName: "DevVidansDb",
            keywords: keywords,
            snippets: [],
            cachedSchemaLookup: _ => null,
            isConnected: true,
            allowDemoFallback: false);

        Assert.True(threePartSchema.HasSchemaDotContext);
        Assert.Single(threePartSchema.Items);
        Assert.Equal("Profiles", threePartSchema.Items[0].Text);
        Assert.True(threePartSchema.Items[0].IsTable);
    }

    [Fact]
    public void BuildSuggestions_EmptyWordAfterFromSpace_SuggestsAllDatabaseTablesFirst()
    {
        var tables = new List<TableMetadata>
        {
            new() { SchemaName = "dbo", TableName = "Profiles", TableType = "BASE TABLE" },
            new() { SchemaName = "dbo", TableName = "Users", TableType = "BASE TABLE" },
            new() { SchemaName = "dbo", TableName = "EventSponsors", TableType = "BASE TABLE" }
        };
        var keywords = new List<string> { "SELECT", "FROM", "WHERE", "JOIN", "INNER JOIN", "TOP", "DISTINCT" };

        var res = SqlIntelliSenseContext.BuildSuggestions(
            currentWord: "",
            showAll: false,
            textBefore: "SELECT * FROM ",
            fullText: "SELECT * FROM ",
            caretOffset: "SELECT * FROM ".Length,
            activeTables: tables,
            activeDatabaseName: "DevVidansDb",
            keywords: keywords,
            snippets: [],
            cachedSchemaLookup: _ => null,
            isConnected: true,
            allowDemoFallback: false);

        Assert.Equal(SqlCompletionContext.Table, res.Context);
        Assert.True(res.Items.Count >= 3);
        Assert.All(res.Items.Take(3), item => Assert.True(item.IsTable));
        Assert.Contains(res.Items.Take(3), item => item.Text == "Profiles");
        Assert.Contains(res.Items.Take(3), item => item.Text == "Users");
        Assert.Contains(res.Items.Take(3), item => item.Text == "EventSponsors");
    }

    [Fact]
    public void BuildSuggestions_EmptyWordAfterWhereSpace_SuggestsAllReferencedTableColumnsFirst()
    {
        var tables = new List<TableMetadata>
        {
            new() { SchemaName = "dbo", TableName = "Profiles", TableType = "BASE TABLE" }
        };
        var profileSchema = new TableSchemaDetail(
            "dbo", "Profiles", "BASE TABLE", DatabaseType.MSSQL,
            [
                new ColumnMetadata { Ordinal = 1, Name = "Id", DataType = "int", IsPrimaryKey = true },
                new ColumnMetadata { Ordinal = 2, Name = "DisplayName", DataType = "nvarchar", MaxLength = 100 },
                new ColumnMetadata { Ordinal = 3, Name = "PhoneNumber", DataType = "nvarchar", MaxLength = 30 }
            ],
            ["Id"], []);

        var res = SqlIntelliSenseContext.BuildSuggestions(
            currentWord: "",
            showAll: false,
            textBefore: "SELECT * FROM Profiles WHERE ",
            fullText: "SELECT * FROM Profiles WHERE ",
            caretOffset: "SELECT * FROM Profiles WHERE ".Length,
            activeTables: tables,
            activeDatabaseName: "DevVidansDb",
            keywords: ["SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "EXISTS"],
            snippets: [],
            cachedSchemaLookup: n => n.Contains("Profiles", StringComparison.OrdinalIgnoreCase) ? profileSchema : null,
            isConnected: true,
            allowDemoFallback: false);

        Assert.Equal(SqlCompletionContext.Column, res.Context);
        Assert.Equal("Id", res.Items[0].Text);
        Assert.All(res.Items.Take(3), item => Assert.True(item.IsColumn));
    }

    [Fact]
    public void ShouldAutoTriggerOnDelimiter_TriggersTablesAfterFromSpaceAndColumnsAfterWhereSpace()
    {
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(' ', "SELECT * FROM ", "SELECT * FROM ", "SELECT * FROM ".Length, hasTables: true));
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(' ', "SELECT * FROM Users INNER JOIN ", "SELECT * FROM Users INNER JOIN ", "SELECT * FROM Users INNER JOIN ".Length, hasTables: true));
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter('[', "SELECT * FROM [", "SELECT * FROM [", "SELECT * FROM [".Length, hasTables: true));
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter('[', "SELECT * FROM [dbo].[", "SELECT * FROM [dbo].[", "SELECT * FROM [dbo].[".Length, hasTables: true));
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(' ', "SELECT * FROM Profiles WHERE ", "SELECT * FROM Profiles WHERE ", "SELECT * FROM Profiles WHERE ".Length, hasTables: true));
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(' ', "SELECT * FROM Profiles WHERE Id = 1 AND ", "SELECT * FROM Profiles WHERE Id = 1 AND ", "SELECT * FROM Profiles WHERE Id = 1 AND ".Length, hasTables: true));
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter('(', "INSERT INTO Profiles (", "INSERT INTO Profiles (", "INSERT INTO Profiles (".Length, hasTables: true));
        Assert.True(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(',', "SELECT Id,", "SELECT Id, FROM Profiles", "SELECT Id,".Length, hasTables: true));

        // Should NOT pop up annoyingly on space after general words or after table name
        Assert.False(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(' ', "SELECT * FROM Profiles ", "SELECT * FROM Profiles ", "SELECT * FROM Profiles ".Length, hasTables: true));
        Assert.False(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(' ', "SELECT ", "SELECT ", "SELECT ".Length, hasTables: true));
        Assert.False(SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(';', "SELECT * FROM Profiles;", "SELECT * FROM Profiles;", "SELECT * FROM Profiles;".Length, hasTables: true));
    }

    [Fact]
    public void ComputeCommitInsertionText_ClosesOpeningBracketOrQuoteCleanly()
    {
        var table = new SqlCompletionData("Profiles", isTable: true);
        Assert.Equal("Profiles] ", SqlIntelliSenseContext.ComputeCommitInsertionText(table, nextChar: null, prevChar: '['));
        Assert.Equal("Profiles", SqlIntelliSenseContext.ComputeCommitInsertionText(table, nextChar: ']', prevChar: '['));
        Assert.Equal("Profiles\" ", SqlIntelliSenseContext.ComputeCommitInsertionText(table, nextChar: null, prevChar: '"'));
        Assert.Equal("Profiles` ", SqlIntelliSenseContext.ComputeCommitInsertionText(table, nextChar: null, prevChar: '`'));
    }

    [Fact]
    public async Task LiveSqlite_BulkPreloadIntelliSenseColumns_ResolvesAllTablesInstantlyWithoutFullSchemaCache()
    {
        var dbPath = _temp.GetPath("bulk_preload.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Profiles (Id INTEGER PRIMARY KEY, DisplayName TEXT NOT NULL, PhoneNumber TEXT);
                CREATE TABLE EventSponsors (SponsorId INTEGER PRIMARY KEY, CompanyName TEXT);
                """;
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        var cfg = new DatabaseConnectionConfig { Id = 9960, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "bulk_preload" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        // Preload columns for IntelliSense across the whole DB
        int loadedTables = await metadata.PreloadIntelliSenseColumnsAsync(cfg.ConnectionKey);
        Assert.Equal(2, loadedTables);

        // IntelliSense lookup resolves columns immediately
        var profCols = metadata.TryGetCachedIntelliSenseSchema("Profiles", cfg.ConnectionKey);
        Assert.NotNull(profCols);
        Assert.Contains(profCols!.Columns, c => c.Name == "Id" && c.IsPrimaryKey);
        Assert.Contains(profCols.Columns, c => c.Name == "PhoneNumber");

        var sponsorCols = metadata.TryGetCachedIntelliSenseSchema("EventSponsors", cfg.ConnectionKey);
        Assert.NotNull(sponsorCols);
        Assert.Contains(sponsorCols!.Columns, c => c.Name == "SponsorId" && c.IsPrimaryKey);

        // Full schema cache remains clean so Diagram/FK inspector still fetches full FK/index details
        Assert.Null(metadata.TryGetCachedTableSchema("Profiles", cfg.ConnectionKey));
    }

    [Fact]
    public async Task LiveSqlite_ConnectAsyncAndGetTablesAsync_ImmediatelyCachesTablesAndKeywords()
    {
        var dbPath = _temp.GetPath("real_dialect.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE Profiles (Id INTEGER PRIMARY KEY, DisplayName TEXT);";
            cmd.ExecuteNonQuery();
        }

        await DatabaseStorageService.Instance.InitializeAsync();
        await SqlKeywordsService.Instance.LoadKeywordsFromDatabaseAsync(DatabaseType.MSSQL);

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        var cfg = new DatabaseConnectionConfig { Id = 9961, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "real_dialect" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        var tables = await metadata.GetTablesAsync(cfg.ConnectionKey, forceRefresh: true);
        Assert.Contains(tables, t => t.TableName == "Profiles");
        Assert.Contains(session.GetActiveCachedTables(), t => t.TableName == "Profiles");
        Assert.Contains(SqlKeywordsService.Instance.ActiveTables, t => t.TableName == "Profiles");

        await metadata.PreloadIntelliSenseColumnsAsync(cfg.ConnectionKey);

        // Test with REAL full MSSQL keywords & snippets loaded from SQLite!
        var tableRes = SqlIntelliSenseContext.BuildSuggestions(
            "P", false, "SELECT * FROM ", "SELECT * FROM P", "SELECT * FROM P".Length,
            session.GetActiveCachedTables(), cfg.Database,
            SqlKeywordsService.Instance.Keywords, SqlKeywordsService.Instance.Snippets,
            n => metadata.TryGetCachedIntelliSenseSchema(n, cfg.ConnectionKey),
            isConnected: session.IsConnected, allowDemoFallback: false);

        Assert.Equal("Profiles", tableRes.Items[0].Text);
        Assert.True(tableRes.Items[0].IsTable);

        var colRes = SqlIntelliSenseContext.BuildSuggestions(
            "Id", false, "SELECT * FROM Profiles WHERE ", "SELECT * FROM Profiles WHERE Id", "SELECT * FROM Profiles WHERE Id".Length,
            session.GetActiveCachedTables(), cfg.Database,
            SqlKeywordsService.Instance.Keywords, SqlKeywordsService.Instance.Snippets,
            n => metadata.TryGetCachedIntelliSenseSchema(n, cfg.ConnectionKey),
            isConnected: session.IsConnected, allowDemoFallback: false);

        Assert.Equal("Id", colRes.Items[0].Text);
        Assert.True(colRes.Items[0].IsColumn);
        Assert.Equal("PK", colRes.Items[0].Category);
    }

    [Fact]
    public void BuildSuggestions_ExecAndDeleteWithoutFrom_SuggestRoutinesAndTablesProperly()
    {
        var tables = new List<TableMetadata>
        {
            new() { SchemaName = "dbo", TableName = "Profiles", TableType = "BASE TABLE" },
            new() { SchemaName = "dbo", TableName = "Forms", TableType = "BASE TABLE" }
        };
        var routines = new List<TableMetadata>
        {
            new() { SchemaName = "dbo", TableName = "sp_GetUserProfiles", TableType = "PROCEDURE" }
        };
        var keywords = new List<string> { "SELECT", "FROM", "WHERE", "DELETE", "EXEC", "PRIMARY" };

        var execRes = SqlIntelliSenseContext.BuildSuggestions(
            "sp_", false, "EXEC ", "EXEC sp_", "EXEC sp_".Length,
            tables, "DevVidansDb", keywords, [], _ => null, isConnected: true, allowDemoFallback: false,
            activeRoutines: routines);
        Assert.Equal("sp_GetUserProfiles", execRes.Items[0].Text);
        Assert.Equal("PROC", execRes.Items[0].Category);

        var deleteP = SqlIntelliSenseContext.BuildSuggestions(
            "P", false, "DELETE ", "DELETE P", "DELETE P".Length,
            tables, "DevVidansDb", keywords, [], _ => null, isConnected: true, allowDemoFallback: false);
        Assert.Equal("Profiles", deleteP.Items[0].Text);
        Assert.True(deleteP.Items[0].IsTable);

        var deleteF = SqlIntelliSenseContext.BuildSuggestions(
            "F", false, "DELETE ", "DELETE F", "DELETE F".Length,
            tables, "DevVidansDb", keywords, [], _ => null, isConnected: true, allowDemoFallback: false);
        Assert.Equal("FROM", deleteF.Items[0].Text);
        Assert.True(deleteF.Items[0].IsKeyword);
    }

    [Fact]
    public void ExtractJustCompletedTableName_IdentifiesQualifiedAndBracketedTables()
    {
        Assert.Equal("Profiles", SqlIntelliSenseContext.ExtractJustCompletedTableName("SELECT * FROM Profiles "));
        Assert.Equal("dbo.Profiles", SqlIntelliSenseContext.ExtractJustCompletedTableName("SELECT * FROM [dbo].[Profiles] "));
        Assert.Null(SqlIntelliSenseContext.ExtractJustCompletedTableName("SELECT * FROM Profiles WHERE "));
    }

    [Fact]
    public async Task LiveSqlite_WarmSessionAndEmptyDbPreload_FireEventsAndMarkPreloaded()
    {
        var dbPath = _temp.GetPath("events_test.db");
        using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE Profiles (Id INTEGER PRIMARY KEY, Name TEXT);";
            cmd.ExecuteNonQuery();
        }

        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        var cfg = new DatabaseConnectionConfig { Id = 9970, DatabaseType = DatabaseType.SQLite, FilePath = dbPath, Database = "events_test" };
        Assert.True((await session.ConnectAsync(cfg)).Success);

        string? tablesEventKey = null;
        string? colsEventKey = null;
        void OnTables(string k) => tablesEventKey = k;
        void OnCols(string k) => colsEventKey = k;

        session.TablesCached += OnTables;
        metadata.IntelliSenseColumnsLoaded += OnCols;
        try
        {
            await metadata.WarmSessionForIntelliSenseAsync(cfg.ConnectionKey);
        }
        finally
        {
            session.TablesCached -= OnTables;
            metadata.IntelliSenseColumnsLoaded -= OnCols;
        }

        Assert.Equal(cfg.ConnectionKey, tablesEventKey);
        Assert.Equal(cfg.ConnectionKey, colsEventKey);
        Assert.True(metadata.HasPreloadedIntelliSenseColumns(cfg.ConnectionKey));
        Assert.NotEmpty(metadata.TryGetCachedTables(cfg.ConnectionKey));

        // Empty DB also marks preloaded so it won't loop
        var emptyPath = _temp.GetPath("empty_preload.db");
        using (var conn = new SqliteConnection($"Data Source={emptyPath}"))
        {
            conn.Open();
        }
        var emptyCfg = new DatabaseConnectionConfig { Id = 9971, DatabaseType = DatabaseType.SQLite, FilePath = emptyPath, Database = "empty_preload" };
        Assert.True((await session.ConnectAsync(emptyCfg)).Success);
        Assert.Equal(0, await metadata.PreloadIntelliSenseColumnsAsync(emptyCfg.ConnectionKey));
        Assert.True(metadata.HasPreloadedIntelliSenseColumns(emptyCfg.ConnectionKey));
    }
}
