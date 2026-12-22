using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia.Input;
using Quell.Models;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.Services.DemoData;
using Quell.Services.Terminal;
using Quell.ViewModels;

namespace Quell.Tests;

[Collection("GlobalState")]
public class CrashRegressionTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_crash");

    public void Dispose()
    {
        DiagramCacheService.Instance.ClearAll();
        _temp.Dispose();
    }

    [Fact]
    public void DatabaseExceptionFormatter_CyclicInnerException_DoesNotHangOrCrash()
    {
        var ex1 = new InvalidOperationException("first");
        var ex2 = new InvalidOperationException("second", ex1);
        var field = typeof(Exception).GetField("_innerException", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field!.SetValue(ex1, ex2);

        var formatted = DatabaseExceptionFormatter.Format(ex1);

        Assert.Contains("first", formatted);
    }

    [Fact]
    public void DatabaseExceptionFormatter_EmptyAggregateException_DoesNotCrash()
    {
        var agg = new AggregateException("Outer aggregate");
        var formatted = DatabaseExceptionFormatter.Format(agg);
        Assert.False(string.IsNullOrWhiteSpace(formatted));
    }

    [Fact]
    public void TableSchemaDetail_NullCollectionsAndNullEntries_DoNotCrash()
    {
        var detail = new TableSchemaDetail("dbo", "Orders", "TABLE", DatabaseType.MSSQL, null!, null!, null!, null);

        Assert.Empty(detail.Columns);
        Assert.Empty(detail.PrimaryKeyColumns);
        Assert.Empty(detail.ForeignKeys);
        Assert.Empty(detail.Indexes);
        Assert.Null(detail.GetColumn("Id"));
        Assert.False(detail.IsColumnPrimaryKey("Id"));
        Assert.False(detail.IsColumnForeignKey("Id"));
        Assert.Empty(detail.ToColumnTuples());
    }

    [Fact]
    public void DatabaseProviderRegistry_RegisterNull_DoesNotCrash()
    {
        var registry = new DatabaseProviderRegistry();
        var countBefore = registry.GetAllProviders().Count;

        registry.Register(null!);

        Assert.Equal(countBefore, registry.GetAllProviders().Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-60)]
    public async Task ServerDatabaseProviders_ZeroOrNegativeTimeout_ReturnFailureInsteadOfThrowing(int timeout)
    {
        var mssqlCfg = new DatabaseConnectionConfig { DatabaseType = DatabaseType.MSSQL, Server = "192.0.2.1", Port = 1433, TimeoutSeconds = timeout };
        var pgCfg = new DatabaseConnectionConfig { DatabaseType = DatabaseType.PostgreSQL, Server = "192.0.2.1", Port = 5432, TimeoutSeconds = timeout };
        var mysqlCfg = new DatabaseConnectionConfig { DatabaseType = DatabaseType.MySQL, Server = "192.0.2.1", Port = 3306, TimeoutSeconds = timeout };

        var r1 = await new SqlServerDatabaseProvider().TestConnectionAsync(mssqlCfg);
        var r2 = await new PostgreSqlDatabaseProvider().TestConnectionAsync(pgCfg);
        var r3 = await new MySqlDatabaseProvider().TestConnectionAsync(mysqlCfg);

        Assert.False(r1.Success);
        Assert.DoesNotContain("ArgumentOutOfRange", r1.Message);
        Assert.False(r2.Success);
        Assert.DoesNotContain("ArgumentOutOfRange", r2.Message);
        Assert.False(r3.Success);
        Assert.DoesNotContain("ArgumentOutOfRange", r3.Message);
    }

    [Fact]
    public void ServerDatabaseProviders_Ipv6AndInvalidPortSuffix_DoNotCorruptHost()
    {
        var pg = new PostgreSqlDatabaseProvider();
        var pgCs = pg.BuildConnectionString(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.PostgreSQL,
            Server = "::1",
            Port = 5432
        });
        Assert.Contains("::1", pgCs);

        var my = new MySqlDatabaseProvider();
        var myCs = my.BuildConnectionString(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MySQL,
            Server = "db.host:notaport",
            Port = 3307
        });
        Assert.Contains("db.host:notaport", myCs);
        Assert.Contains("3307", myCs);

        var sq = new SqliteDatabaseProvider();
        Assert.Equal(":memory:", SqliteDatabaseProvider.ResolveSource(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.SQLite,
            FilePath = " localhost ",
            Server = " localhost "
        }));
    }

    [Fact]
    public void ServerDatabaseProviders_NullConfig_ThrowsArgumentNullOrReturnsFailureSafely()
    {
        Assert.Equal(string.Empty, new SqlServerDatabaseProvider().BuildConnectionString(null!));
        Assert.Equal(string.Empty, new PostgreSqlDatabaseProvider().BuildConnectionString(null!));
        Assert.Equal(string.Empty, new MySqlDatabaseProvider().BuildConnectionString(null!));
        Assert.Equal("Data Source=:memory:", new SqliteDatabaseProvider().BuildConnectionString(null!));
    }

    [Fact]
    public void DatabaseCliService_NullConfigAndWindowsAuthentication_HandledCorrectly()
    {
        var svc = DatabaseCliService.Instance;

        var nullRes = svc.ResolveCli(null!);
        Assert.False(nullRes.IsAvailable);

        var envNullServer = svc.BuildConnectionEnvironment(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.PostgreSQL,
            Server = null!,
            Port = 5432,
            Database = "app"
        });
        Assert.Contains("localhost:5432", envNullServer["DATABASE_URL"]);

        var fakeExe = _temp.WriteFile("sqlcmd_stub.exe", "stub");
        var winAuth = svc.ResolveCli(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MSSQL,
            Server = "sql.local",
            Port = 1433,
            Database = "Sales",
            AuthType = "Windows Authentication"
        }, new TerminalSettingsModel { SqlCmdPath = fakeExe });
        Assert.Contains("-E", winAuth.Arguments);
    }

    [Fact]
    public void DiagramCacheService_NullKeyNullTablesAndDuplicateTableNames_DoNotCrash()
    {
        var cache = DiagramCacheService.Instance;

        Assert.True(cache.IsStale(null!, ["Users"]));
        Assert.True(cache.IsStale("some_key", null!));

        cache.Store("dup_key", "DB", DatabaseType.SQLite, null!);
        Assert.False(cache.HasCache("dup_key"));

        var t1 = new DiagramTableItem { TableName = "Users", Schema = "dbo" };
        var t2 = new DiagramTableItem { TableName = "Orders", Schema = "dbo" };
        cache.Store("dup_key", "DB", DatabaseType.SQLite, [t1, t2]);
        cache.UpdateTablePositions("dup_key", null!);

        // Same count, duplicate name missing "Orders" -> must be stale
        Assert.True(cache.IsStale("dup_key", ["Users", "Users"]));
        Assert.False(cache.IsStale("dup_key", ["Users", "Orders"]));
    }

    [Fact]
    public void DatabaseDiagramModalViewModel_DuplicateTableNamesAcrossSchemas_AutoLayoutDoesNotCrash()
    {
        var vm = new DatabaseDiagramModalViewModel();
        var t1 = new DiagramTableItem { TableName = "Users", Schema = "dbo", DatabaseType = DatabaseType.MSSQL };
        var t2 = new DiagramTableItem { TableName = "Users", Schema = "sales", DatabaseType = DatabaseType.MSSQL };
        t2.Columns.Add(new DiagramColumnItem { ColumnName = "ParentId", DataType = "INT", IsForeignKey = true, ReferencedTable = "Users", ReferencedColumn = "Id" });

        var ex = Record.Exception(() => vm.LoadTables([t1, t2], "MultiSchemaDb", DatabaseType.MSSQL, "multi_schema_key"));

        Assert.Null(ex);
        Assert.Equal(2, vm.TotalTablesCount);
    }

    [Theory]
    [InlineData("Ctrl++", Key.OemPlus, KeyModifiers.Control, true)]
    [InlineData("Ctrl++", Key.Add, KeyModifiers.Control, true)]
    [InlineData("Ctrl+Shift++", Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift, true)]
    [InlineData("+", Key.OemPlus, KeyModifiers.None, true)]
    [InlineData("+", Key.Add, KeyModifiers.None, true)]
    [InlineData("Ctrl++", Key.OemMinus, KeyModifiers.Control, false)]
    public void ShortcutService_MatchesGesture_PlusKeyZoomIn_Works(string gesture, Key key, KeyModifiers mods, bool expected)
    {
        var e = new KeyEventArgs { Key = key, KeyModifiers = mods };
        Assert.Equal(expected, ShortcutService.MatchesGesture(gesture, e));
    }

    [Fact]
    public void ShortcutService_NullKeyEventArgs_DoesNotCrash()
    {
        Assert.False(ShortcutService.MatchesGesture("Ctrl+S", null!));
        Assert.Equal(string.Empty, ShortcutService.KeyEventArgsToGesture(null!));
    }

    [Fact]
    public void AppUpdateService_MalformedJsonFields_DoNotCrash()
    {
        var svc = new AppUpdateService(new HttpClient());
        using var doc = JsonDocument.Parse("""
            {
              "draft": "not-a-bool",
              "tag_name": 12345,
              "name": {"nested": true},
              "body": ["list"],
              "html_url": null,
              "published_at": 999
            }
            """);

        var model = svc.ParseReleaseElement(doc.RootElement);

        Assert.NotNull(model);
        Assert.False(model!.IsNewer);
    }

    [Fact]
    public void DemoDataProvider_NullTableNameAndProducts_HandledSafely()
    {
        var (dataset, _) = DemoDataProvider.GetSampleTable(null!);
        Assert.NotNull(dataset);
        Assert.NotEmpty(dataset.Rows);
        Assert.True(DemoDataProvider.IsSampleTableName("Products"));
    }

    [Fact]
    public void ContextMenuBuilder_InvalidGestureString_DoesNotCrash()
    {
        var builder = new ContextMenuBuilder();
        var ex = Record.Exception(() => builder.AddItem("Test", gesture: "Not+++AValidGesture!!!"));

        Assert.Null(ex);
        Assert.Single(builder.Entries);
    }

    [Fact]
    public void EditCellModalViewModel_NaNAndInfinity_AreQuotedAsStringsNotBareNumbers()
    {
        Assert.Equal("'NaN'", EditCellModalViewModel.FormatLiteralOrNumber("NaN", DatabaseType.SQLite));
        Assert.Equal("'Infinity'", EditCellModalViewModel.FormatLiteralOrNumber("Infinity", DatabaseType.SQLite));
        Assert.Equal("'-Infinity'", EditCellModalViewModel.FormatLiteralOrNumber("-Infinity", DatabaseType.SQLite));
        Assert.Equal("N'NaN'", EditCellModalViewModel.FormatLiteralOrNumber("NaN", DatabaseType.MSSQL));
    }

    [Fact]
    public void QueryResultTableViewModel_ParseClipboardTsv_NullInput_ReturnsEmptyList()
    {
        var parsed = QueryResultTableViewModel.ParseClipboardTsv(null!);
        Assert.Empty(parsed);
    }

    [Fact]
    public void ExcelDataService_CreateCsvTemplateInMissingNestedDir_AndExtremeCellRef_DoNotCrash()
    {
        var csvPath = _temp.GetPath("deep/nested/dir/template.csv");
        ExcelDataService.CreateExcelTemplate(csvPath, "Users", [("Id", "INT", true)]);
        Assert.True(File.Exists(csvPath));

        var corruptXlsx = _temp.WriteFile("corrupt.xlsx", "not a zip archive");
        Assert.ThrowsAny<Exception>(() => ExcelDataService.ReadXlsx(corruptXlsx));

        var extremeIdx = ExcelDataService.ParseColumnIndexFromRef("ZZZZZZZZZZZZ1");
        Assert.True(extremeIdx >= 0);

        // Unclosed quote in CSV must not hang or throw
        var unclosedCsv = _temp.WriteFile("unclosed.csv", "Id,Name\n1,\"unclosed value");
        var parsed = ExcelDataService.ReadCsv(unclosedCsv);
        Assert.Single(parsed.Rows);
        Assert.Equal("unclosed value", parsed.Rows[0][1]);
    }

    [Fact]
    public async Task TerminalSettingsService_SaveNull_DoesNotCrash()
    {
        var svc = new TerminalSettingsService();
        var ex = await Record.ExceptionAsync(() => svc.SaveSettingsAsync(null!));
        Assert.Null(ex);
    }

    [Fact]
    public async Task ForeignKeyInspectorModalViewModel_WhenRowThrowsAndSchemaThrows_HandlesSafely()
    {
        var vm = new ForeignKeyInspectorModalViewModel
        {
            FetchRecordCallback = (_, _, _) => throw new InvalidOperationException("row failed"),
            FetchTableSchemaCallback = _ => throw new InvalidOperationException("schema failed")
        };

        await vm.OpenAsync("Users", "RoleId", "1", "Roles", "Id");

        Assert.False(vm.RecordFound);
        Assert.Contains("row failed", vm.ErrorMessage);
    }

    [Fact]
    public void SidebarViewModel_SelectExplorerCategory_UpdatesCategory()
    {
        var vm = new SidebarViewModel();
        vm.SelectExplorerCategory("Views");
        Assert.Equal("Views", vm.ExplorerCategory);
        Assert.True(vm.IsViewsCategory);

        vm.SelectExplorerCategory("Procs");
        Assert.Equal("Procs", vm.ExplorerCategory);
        Assert.True(vm.IsProcsCategory);
    }
}
