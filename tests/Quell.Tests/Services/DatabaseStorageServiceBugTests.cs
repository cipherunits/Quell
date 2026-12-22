using Microsoft.Data.Sqlite;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class DatabaseStorageServiceBugTests
{
    [Fact]
    public async Task SaveSettingAsync_BeforeInitializeAsync_IsNotOverwrittenByDefaultSeed()
    {
        _ = DatabaseStorageService.Instance;
        using var scope = new EnvDbPathScope("pre_init_setting.db");
        var storage = new DatabaseStorageService();

        // Save BEFORE InitializeAsync has been called
        await storage.SaveSettingAsync("Theme", "Dark");

        // Subsequent read (and fresh instance against same DB) must both see Dark, not seeded Light
        Assert.Equal("Dark", await storage.GetThemeAsync());

        var fresh = new DatabaseStorageService();
        Assert.Equal("Dark", await fresh.GetThemeAsync());
    }

    [Fact]
    public async Task SaveSettingAsync_NullValue_CoalescesToEmptyAndDoesNotThrowOrPoisonCache()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        await storage.SaveSettingAsync("NullTestKey", null!);
        Assert.Equal(string.Empty, await storage.GetSettingAsync("NullTestKey", "fallback"));

        var fresh = new DatabaseStorageService();
        Assert.Equal(string.Empty, await fresh.GetSettingAsync("NullTestKey", "fallback"));
    }

    [Fact]
    public async Task GetSettingAsync_MissingKey_DoesNotCacheCallerDefaultValue()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        Assert.Equal("DefaultOne", await storage.GetSettingAsync("AbsentKey_999", "DefaultOne"));
        Assert.Equal("DefaultTwo", await storage.GetSettingAsync("AbsentKey_999", "DefaultTwo"));
    }

    [Fact]
    public async Task SaveConnectionAsync_DuplicateWithNulls_PreservesDefaultServerAndDatabase()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        int id1 = await storage.SaveConnectionAsync(null!, 1433, null!, null!, "sa", DatabaseType.MSSQL, "pw1");
        int id2 = await storage.SaveConnectionAsync(null!, 1433, null!, null!, "sa", DatabaseType.MSSQL, "pw2");

        Assert.Equal(id1, id2);
        var loaded = await storage.GetConnectionByIdAsync(id1);
        Assert.NotNull(loaded);
        Assert.Equal("localhost", loaded!.Server);
        Assert.Equal("master", loaded.DatabaseName);
        Assert.Equal("SQL Server Authentication", loaded.AuthType);
    }

    [Fact]
    public async Task GetRecentConnectionsAsync_SortsByLastConnectedAtDescending()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        int idOlder = await storage.SaveConnectionAsync("srv-old", 5432, "db_old", "Password", "u", DatabaseType.PostgreSQL);
        int idNewer = await storage.SaveConnectionAsync("srv-new", 5432, "db_new", "Password", "u", DatabaseType.PostgreSQL);

        // Give the older ID a strictly newer LastConnectedAt timestamp (as happens on reconnect)
        await using (var conn = new SqliteConnection($"Data Source={scope.DbPath}"))
        {
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Connections SET LastConnectedAt = '2099-01-01 00:00:00' WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", idOlder);
            await cmd.ExecuteNonQueryAsync();
        }

        var recent = await storage.GetRecentConnectionsAsync(forceReload: true);
        Assert.True(recent.Count >= 2);
        Assert.Equal(idOlder, recent[0].Id);
        Assert.Equal(idNewer, recent[1].Id);
    }

    [Fact]
    public async Task SaveOrUpdateSavedQueryAsync_TrimsFolderNameConsistently()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        int id = await storage.SaveOrUpdateSavedQueryAsync(new SavedQueryRecord
        {
            Title = "Trimmed Folder Query",
            QueryText = "SELECT 1;",
            FolderName = "  Analytics  "
        });

        var saved = (await storage.GetSavedQueriesAsync()).Single(q => q.Id == id);
        Assert.Equal("Analytics", saved.FolderName);
    }

    [Fact]
    public async Task CustomizationGetters_ParseMixedCaseBooleanSettingsCorrectly()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        await storage.SaveSettingsBatchAsync(new Dictionary<string, string>
        {
            ["EditorShowLineNumbers"] = "False",
            ["TableShowGridLines"] = "FALSE",
            ["TableShowAlternatingRowColors"] = "False",
            ["TableShowFormulaBar"] = "FALSE",
            ["TableShowExcelColumnLetters"] = "False",
            ["TableShowColumnDataTypes"] = "True",
            ["TableShowExcelStatusStats"] = "FALSE"
        });

        var panel = await storage.GetPanelCustomizationAsync();
        Assert.False(panel.EditorShowLineNumbers);

        var table = await storage.GetTableCustomizationAsync();
        Assert.False(table.ShowGridLines);
        Assert.False(table.ShowAlternatingRowColors);
        Assert.False(table.ShowFormulaBar);
        Assert.False(table.ShowExcelColumnLetters);
        Assert.True(table.ShowColumnDataTypes);
        Assert.False(table.ShowExcelStatusStats);
    }

    [Fact]
    public async Task ExecuteArbitraryQueryAsync_HandlesDuplicateColumnsMultiStatementsDmlCountAndBlobs()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        // 1. Duplicate column names
        var dup = await storage.ExecuteArbitraryQueryAsync("SELECT 1 AS X, 2 AS X;");
        Assert.True(dup.Success);
        Assert.Equal(2, dup.ColumnNames.Count);
        Assert.NotEqual(dup.ColumnNames[0], dup.ColumnNames[1]);
        Assert.Equal("1", dup.Rows[0][dup.ColumnNames[0]]);
        Assert.Equal("2", dup.Rows[0][dup.ColumnNames[1]]);

        // 2. Multi-statement script where trailing SELECT returns rows + BLOB hex formatting
        var multi = await storage.ExecuteArbitraryQueryAsync(
            "CREATE TABLE BlobTest (Id INTEGER PRIMARY KEY, Payload BLOB);" +
            "INSERT INTO BlobTest VALUES (1, X'DEADBEEF');" +
            "SELECT Id, Payload FROM BlobTest;");
        Assert.True(multi.Success);
        Assert.Single(multi.Rows);
        Assert.Equal("0xDEADBEEF", multi.Rows[0]["Payload"]);

        // 3. Standalone DML returns affected row count
        var dml = await storage.ExecuteArbitraryQueryAsync("INSERT INTO BlobTest VALUES (2, X'0102'), (3, X'0304');");
        Assert.True(dml.Success);
        Assert.Equal(2, dml.RowCount);
    }
}
