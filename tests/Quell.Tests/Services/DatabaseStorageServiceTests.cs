using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class DatabaseStorageServiceTests
{
    [Fact]
    public void ConnectionRecord_ComputedPropertiesAndClone_WorkCorrectly()
    {
        var rec = new ConnectionRecord
        {
            Id = 5,
            Server = "db.internal",
            Port = 5432,
            DatabaseName = "sales",
            DatabaseType = DatabaseType.PostgreSQL,
            IsActive = true
        };

        Assert.Equal(DatabaseType.PostgreSQL.GetBadgeColor(), rec.BadgeColor);
        Assert.Equal("ACTIVE", rec.StatusBadgeText);
        Assert.Equal("#10B981", rec.StatusBadgeColor);
        Assert.False(string.IsNullOrWhiteSpace(rec.DisplayTitle));

        var clone = rec.Clone();
        clone.Server = "other";
        clone.IsActive = false;

        Assert.Equal("db.internal", rec.Server);
        Assert.True(rec.IsActive);
        Assert.Equal("SAVED", clone.StatusBadgeText);
    }

    [Fact]
    public void DatabaseTypeHandler_RoundTripsValues()
    {
        var handler = new DatabaseTypeHandler();

        Assert.Equal(DatabaseType.PostgreSQL, handler.Parse("PostgreSQL"));
        Assert.Equal(DatabaseType.MySQL, handler.Parse("mariadb"));
        Assert.Equal(DatabaseType.SQLite, handler.Parse("sqlite"));
        Assert.Equal(DatabaseType.MSSQL, handler.Parse(null!));
        Assert.Equal(DatabaseType.MSSQL, handler.Parse("unknown"));
    }

    [Fact]
    public void ResolveDatabasePath_RespectsQuellDbPathEnvVar()
    {
        using var scope = new EnvDbPathScope("custom_path.db");
        var resolved = DatabaseStorageService.ResolveDatabasePath();
        Assert.Equal(scope.DbPath, resolved);
    }

    [Fact]
    public async Task InitializeWithProgressAsync_SeedsSchemaDialectsAndSampleData()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        var reports = new List<(double Progress, string Status)>();
        await storage.InitializeWithProgressAsync((p, s) => reports.Add((p, s)));

        Assert.True(File.Exists(scope.DbPath));
        var dialects = await storage.GetSupportedDialectsAsync();
        Assert.Contains("MSSQL", dialects);
        Assert.Contains("PostgreSQL", dialects);
        Assert.Contains("MySQL", dialects);
        Assert.Contains("SQLite", dialects);

        var mssqlKeywords = await storage.GetKeywordsAsync("MSSQL");
        Assert.Contains("SELECT", mssqlKeywords, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("TOP", mssqlKeywords, StringComparer.OrdinalIgnoreCase);

        var pgSnippets = await storage.GetSnippetsAsync("PostgreSQL");
        Assert.NotEmpty(pgSnippets);

        var results = await storage.GetQueryResultsAsync();
        Assert.True(results.Count >= 5);

        var tables = await storage.GetLocalTablesAsync();
        Assert.Contains(tables, t => t.TableName.Equals("QueryHistory", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(tables, t => t.TableName.Equals("AppSettings", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteArbitraryQueryAsync_HandlesSelectMutationAndErrors()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        var createRes = await storage.ExecuteArbitraryQueryAsync("CREATE TABLE TestNotes (Id INTEGER PRIMARY KEY, Body TEXT);");
        Assert.True(createRes.Success);

        var insRes = await storage.ExecuteArbitraryQueryAsync("INSERT INTO TestNotes (Id, Body) VALUES (1, 'Hello'), (2, NULL);");
        Assert.True(insRes.Success);

        var selRes = await storage.ExecuteArbitraryQueryAsync("SELECT Id, Body FROM TestNotes ORDER BY Id;");
        Assert.True(selRes.Success);
        Assert.Equal(2, selRes.RowCount);
        Assert.Equal(["Id", "Body"], selRes.ColumnNames);
        Assert.Equal("Hello", selRes.Rows[0]["Body"]);
        Assert.Equal("NULL", selRes.Rows[1]["Body"]);

        var errRes = await storage.ExecuteArbitraryQueryAsync("SELECT * FROM DefinitelyMissingTable_XYZ;");
        Assert.False(errRes.Success);
        Assert.False(string.IsNullOrWhiteSpace(errRes.Message));
    }

    [Fact]
    public async Task QueryHistory_SaveFetchAndClear_WorksEndToEnd()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        await storage.SaveQueryHistoryAsync("SELECT 42;", "5 ms", 1, "Success", "Analytics");
        var history = await storage.GetQueryHistoryAsync(forceReload: true);

        Assert.Contains(history, h => h.QueryText == "SELECT 42;" && h.DatabaseName == "Analytics" && h.RowCount == 1);

        await storage.ClearQueryHistoryAsync();
        var afterClear = await storage.GetQueryHistoryAsync(forceReload: true);
        Assert.Empty(afterClear);
    }

    [Fact]
    public async Task SavedQueriesAndFolders_FullCrudLifecycle_Works()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        await storage.SaveQueryFolderAsync("Reports");
        var folders = await storage.GetSavedQueryFoldersAsync();
        Assert.Contains(folders, f => f.Name == "Reports");

        var id = await storage.SaveOrUpdateSavedQueryAsync(new SavedQueryRecord
        {
            Title = "Monthly Sales",
            QueryText = "SELECT * FROM Sales;",
            FolderName = "Reports",
            IsPinned = false
        });
        Assert.True(id > 0);

        await storage.RenameSavedQueryAsync(id, "Annual Sales");
        await storage.ToggleSavedQueryPinAsync(id, true);
        await storage.RenameSavedQueryFolderAsync("Reports", "Archive");

        var queries = await storage.GetSavedQueriesAsync();
        var saved = queries.Single(q => q.Id == id);
        Assert.Equal("Annual Sales", saved.Title);
        Assert.True(saved.IsPinned);
        Assert.Equal("Archive", saved.FolderName);

        await storage.MoveSavedQueryToFolderAsync(id, "");
        saved = (await storage.GetSavedQueriesAsync()).Single(q => q.Id == id);
        Assert.Equal("", saved.FolderName);

        await storage.DeleteSavedQueryFolderAsync("Archive");
        Assert.DoesNotContain(await storage.GetSavedQueryFoldersAsync(), f => f.Name == "Archive");

        await storage.DeleteSavedQueryAsync(id);
        Assert.DoesNotContain(await storage.GetSavedQueriesAsync(), q => q.Id == id);
    }

    [Fact]
    public async Task ConnectionsAndFolders_FullCrudLifecycle_Works()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        var id = await storage.SaveConnectionAsync("prod-sql.local", 1433, "Commerce", "SQL Server Authentication", "admin", DatabaseType.MSSQL, "secret");
        Assert.True(id > 0);

        var loaded = await storage.GetConnectionByIdAsync(id);
        Assert.NotNull(loaded);
        Assert.Equal("prod-sql.local", loaded!.Server);
        Assert.Equal("Commerce", loaded.DatabaseName);
        Assert.Equal("secret", loaded.Password);

        var updated = await storage.UpdateConnectionAsync(id, "prod-pg.local", 5432, "Warehouse", "PostgreSQL Auth", "pguser", DatabaseType.PostgreSQL, "");
        Assert.True(updated);

        var afterUpdate = await storage.GetConnectionByIdAsync(id);
        Assert.Equal(DatabaseType.PostgreSQL, afterUpdate!.DatabaseType);
        Assert.Equal("prod-pg.local", afterUpdate.Server);
        // Empty password preserves previous password per current contract
        Assert.Equal("secret", afterUpdate.Password);

        await storage.CreateConnectionFolderAsync("Production");
        Assert.Contains(await storage.GetConnectionFoldersAsync(), f => f.Name == "Production");

        await storage.MoveConnectionToFolderAsync(id, "Production");
        Assert.Equal("Production", (await storage.GetConnectionByIdAsync(id))!.FolderName);

        await storage.DeleteConnectionFolderAsync("Production");
        Assert.Equal("", (await storage.GetConnectionByIdAsync(id))!.FolderName);

        var recent = await storage.GetRecentConnectionsAsync(forceReload: true);
        Assert.Contains(recent, c => c.Id == id);

        Assert.True(await storage.DeleteConnectionAsync(id));
        Assert.Null(await storage.GetConnectionByIdAsync(id));
    }

    [Fact]
    public async Task SettingsThemeKeywordsGraphicsAndShortcuts_PersistAndReload()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        await storage.SaveSettingAsync("CustomKey", "CustomVal");
        Assert.Equal("CustomVal", await storage.GetSettingAsync("CustomKey"));
        Assert.Equal("fallback", await storage.GetSettingAsync("MissingKey_XYZ", "fallback"));

        await storage.SaveSettingsBatchAsync(new Dictionary<string, string>
        {
            ["BatchA"] = "1",
            ["BatchB"] = "2"
        });
        Assert.Equal("1", await storage.GetSettingAsync("BatchA"));
        Assert.Equal("2", await storage.GetSettingAsync("BatchB"));

        await storage.SaveThemeAsync("Dark");
        Assert.Equal("Dark", await storage.GetThemeAsync());

        await storage.SaveKeywordColorAsync("Purple");
        Assert.Equal("Purple", await storage.GetKeywordColorAsync());

        await storage.SaveGraphicsRenderingModeAsync("CPU");
        Assert.Equal("CPU", await storage.GetGraphicsRenderingModeAsync());

        var shortcuts = await storage.GetShortcutsFromDbAsync(forceReload: true);
        Assert.NotEmpty(shortcuts);

        await storage.SaveShortcutToDbAsync("RunQuery", "Ctrl+Enter");
        var updatedShortcuts = await storage.GetShortcutsFromDbAsync(forceReload: true);
        Assert.Equal("Ctrl+Enter", updatedShortcuts.Single(s => s.Id == "RunQuery").KeyGesture);

        await storage.ResetAllShortcutsInDbAsync();
        var resetShortcuts = await storage.GetShortcutsFromDbAsync(forceReload: true);
        Assert.Equal("F5", resetShortcuts.Single(s => s.Id == "RunQuery").KeyGesture);
    }

    [Fact]
    public async Task PanelAndTableCustomization_RoundTripThroughSqlite()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        var panel = new PanelCustomizationRecord
        {
            EditorBackground = "#0F172A",
            EditorForeground = "#E2E8F0",
            SidebarBackground = "#111827",
            ButtonAccentColor = "#2563EB",
            EditorFontSize = 16,
            EditorShowLineNumbers = false
        };
        await storage.SavePanelCustomizationAsync(panel);

        var loadedPanel = await storage.GetPanelCustomizationAsync();
        Assert.Equal("#0F172A", loadedPanel.EditorBackground);
        Assert.Equal("#E2E8F0", loadedPanel.EditorForeground);
        Assert.Equal("#111827", loadedPanel.SidebarBackground);
        Assert.Equal("#2563EB", loadedPanel.ButtonAccentColor);
        Assert.Equal(16, loadedPanel.EditorFontSize);
        Assert.False(loadedPanel.EditorShowLineNumbers);

        var table = new TableCustomizationRecord
        {
            UiModel = "ExcelModern",
            RowHeight = 26,
            HeaderHeight = 30,
            GutterWidth = 60,
            FontSize = 13,
            ShowGridLines = false,
            ShowAlternatingRowColors = true,
            ShowFormulaBar = false,
            ShowExcelColumnLetters = false,
            ShowColumnDataTypes = true,
            ShowExcelStatusStats = false,
            StripingMode = "Columns",
            GridLinesMode = "Horizontal"
        };
        await storage.SaveTableCustomizationAsync(table);

        var loadedTable = await storage.GetTableCustomizationAsync();
        Assert.Equal("ExcelModern", loadedTable.UiModel);
        Assert.Equal(26, loadedTable.RowHeight);
        Assert.Equal(30, loadedTable.HeaderHeight);
        Assert.Equal(60, loadedTable.GutterWidth);
        Assert.Equal(13, loadedTable.FontSize);
        Assert.False(loadedTable.ShowGridLines);
        Assert.True(loadedTable.ShowAlternatingRowColors);
        Assert.False(loadedTable.ShowFormulaBar);
        Assert.False(loadedTable.ShowExcelColumnLetters);
        Assert.True(loadedTable.ShowColumnDataTypes);
        Assert.False(loadedTable.ShowExcelStatusStats);
        Assert.Equal("Columns", loadedTable.StripingMode);
        Assert.Equal("Horizontal", loadedTable.GridLinesMode);
    }
}
