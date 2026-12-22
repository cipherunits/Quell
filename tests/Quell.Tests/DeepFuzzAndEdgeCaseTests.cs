using System.Reflection;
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
public class DeepFuzzAndEdgeCaseTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_fuzz");

    public void Dispose()
    {
        DiagramCacheService.Instance.ClearAll();
        _temp.Dispose();
    }

    [Fact]
    public void DatabaseExceptionFormatter_CycleThroughTargetInvocationException_TerminatesSafely()
    {
        var inner = new InvalidOperationException("root");
        var tie = new TargetInvocationException("wrapper", inner);
        var field = typeof(Exception).GetField("_innerException", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field!.SetValue(inner, tie);

        var formatted = DatabaseExceptionFormatter.Format(tie);
        Assert.Contains("root", formatted);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(":::")]
    [InlineData("host:")]
    [InlineData(":1433")]
    [InlineData("host:99999999")]
    [InlineData("[::1]:5432")]
    [InlineData("سرور.تست")]
    public void ServerProviders_WeirdServerStrings_DoNotCrash(string server)
    {
        var cfg = new DatabaseConnectionConfig { Server = server, Port = 1433, Database = "db", Username = "u", Password = "p", TimeoutSeconds = 5 };

        _ = new SqlServerDatabaseProvider().BuildConnectionString(cfg);
        _ = new PostgreSqlDatabaseProvider().BuildConnectionString(cfg);
        _ = new MySqlDatabaseProvider().BuildConnectionString(cfg);
        _ = new SqliteDatabaseProvider().BuildConnectionString(cfg);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("'; DROP TABLE Users; --")]
    [InlineData("a.b.c.d")]
    [InlineData("[bracket]]name]")]
    [InlineData("`tick``name`")]
    [InlineData("\"quote\"\"name\"")]
    public void DatabaseUserService_AdversarialIdentifiersAndNulls_DoNotCrash(string? name)
    {
        var svc = DatabaseUserService.Instance;
        foreach (var dbType in Enum.GetValues<DatabaseType>())
        {
            _ = DatabaseUserService.QuoteIdentifier(name!, dbType);
            _ = DatabaseUserService.EscapeLiteral(name!);
            _ = svc.BuildCreateOrUpdateSql(dbType, new UserManagementRequest
            {
                Username = name ?? string.Empty,
                Password = name ?? string.Empty,
                Host = name ?? string.Empty,
                TargetSchema = name ?? string.Empty,
                ActiveConnectionDatabase = name ?? string.Empty,
                TargetDatabases = [name ?? string.Empty]
            });
            _ = svc.BuildDropUserSql(dbType, name ?? string.Empty, host: name, targetDatabases: [name ?? string.Empty], activeDatabase: name);
        }
    }

    [Fact]
    public void ExcelDataService_EmptyMalformedAndAdversarialFiles_HandledCleanly()
    {
        var emptyCsv = _temp.WriteFile("empty.csv", "");
        Assert.Empty(ExcelDataService.ReadCsv(emptyCsv).Rows);

        var blankLinesCsv = _temp.WriteFile("blanks.csv", "\n   \n\t\n");
        Assert.Empty(ExcelDataService.ReadCsv(blankLinesCsv).Rows);

        var headerOnlyCsv = _temp.WriteFile("header_only.csv", "Id,Name\n");
        var ho = ExcelDataService.ReadCsv(headerOnlyCsv);
        Assert.Equal(["Id", "Name"], ho.Headers);
        Assert.Empty(ho.Rows);

        var badXml = _temp.WriteFile("bad.xml", "<not><closed>");
        Assert.ThrowsAny<Exception>(() => ExcelDataService.ReadSpreadsheetXml(badXml));

        var emptyWorkbookXml = _temp.WriteFile("empty_wb.xml", "<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" />");
        Assert.Empty(ExcelDataService.ReadSpreadsheetXml(emptyWorkbookXml).Rows);

        var unknownExt = _temp.WriteFile("data.dat", "A,B\n1,2");
        Assert.Single(ExcelDataService.ReadSpreadsheet(unknownExt).Rows);

        var validXlsx = _temp.GetPath("missing_sheet.xlsx");
        ExcelDataService.CreateXlsx(validXlsx, "ActualSheet", ["Col1"], [["Val\0With\u0007BadChars"]]);
        var read = ExcelDataService.ReadXlsx(validXlsx, targetSheet: "NonExistentSheet");
        Assert.Single(read.Rows);
        Assert.Equal("ValWithBadChars", read.Rows[0][0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("+++")]
    [InlineData("Ctrl+")]
    [InlineData("Shift+")]
    [InlineData("Alt+")]
    [InlineData("InvalidMod+InvalidKey")]
    public void ShortcutService_WeirdGestures_ReturnFalseWithoutCrashing(string? gesture)
    {
        var e = new KeyEventArgs { Key = Key.S, KeyModifiers = KeyModifiers.Control };
        Assert.False(ShortcutService.MatchesGesture(gesture!, e));
    }

    [Fact]
    public void ShortcutService_DuplicateModifier_MatchesIdempotently()
    {
        var e = new KeyEventArgs { Key = Key.S, KeyModifiers = KeyModifiers.Control };
        Assert.True(ShortcutService.MatchesGesture("Ctrl+Ctrl+S", e));
    }

    [Fact]
    public void ThemeService_InvalidHexAndEmptyValues_DoNotCrash()
    {
        var svc = new ThemeService();

        svc.ApplyTheme(null!);
        svc.ApplyTheme("");
        svc.ApplyTheme("NonExistentTheme");
        svc.SetKeywordColor(null!);
        svc.SetKeywordColor("NonExistentColor");
        svc.ApplyPanelCustomization(new PanelCustomizationRecord
        {
            EditorBackground = "not-a-color",
            EditorForeground = "#ZZZZZZ",
            SidebarBackground = "",
            ButtonAccentColor = "#12"
        });
        svc.ApplyTableCustomization(new TableCustomizationRecord
        {
            RowHeight = -5,
            HeaderHeight = 0,
            GutterWidth = -10,
            FontSize = 0,
            TableBackground = "bad",
            GridLinesColor = "bad",
            SelectionColor = "bad"
        });

        Assert.NotNull(svc.CurrentTheme);
        Assert.NotNull(svc.CurrentKeywordColor);
    }

    [Fact]
    public void SettingsModalViewModel_InvalidHexAndNullArguments_DoNotCrash()
    {
        var vm = new SettingsModalViewModel();

        vm.SetColorMakerHexCommand.Execute("not-a-hex");
        vm.SetColorMakerHexCommand.Execute("");
        vm.SetColorMakerHexCommand.Execute(null);
        vm.LoadIntoColorMakerCommand.Execute("NonExistentTarget");
        vm.LoadIntoColorMakerCommand.Execute(null);
        vm.ApplyPanelBundleCommand.Execute("unknown_bundle");
        vm.ApplyTableUiModelCommand.Execute("unknown_model");
        vm.ApplyTablePresetCommand.Execute("unknown_preset");
        vm.StartEditShortcutCommand.Execute(null);
        vm.ApplyEditShortcutCommand.Execute(null);
        vm.CancelEditShortcutCommand.Execute(null);
        vm.ResetShortcutCommand.Execute(null);

        Assert.NotNull(vm.ColorMakerPreviewBrush);
    }

    [Fact]
    public async Task DatabaseStorageService_EdgeCasesAndInvalidInputs_DoNotCrash()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        Assert.Equal(0, (await storage.ExecuteArbitraryQueryAsync("")).RowCount);
        Assert.Equal(0, (await storage.ExecuteArbitraryQueryAsync("   ")).RowCount);
        Assert.False(await storage.DeleteConnectionAsync(-999));
        Assert.False(await storage.DeleteConnectionAsync("nonexistent", "nonexistent"));
        Assert.Null(await storage.GetConnectionByIdAsync(-999));
        Assert.False(await storage.UpdateConnectionAsync(-999, "s", 1433, "d", "a", "u"));

        await storage.DeleteSavedQueryAsync(-999);
        await storage.DeleteSavedQueryFolderAsync("nonexistent");
        await storage.DeleteConnectionFolderAsync("nonexistent");
        await storage.RenameSavedQueryAsync(-999, "New");
        await storage.ToggleSavedQueryPinAsync(-999, true);
        await storage.MoveSavedQueryToFolderAsync(-999, "MissingFolder");
        await storage.MoveConnectionToFolderAsync(-999, "MissingFolder");
        await storage.SaveQueryFolderAsync("DupFolder");
        await storage.SaveQueryFolderAsync("DupFolder");
        await storage.CreateConnectionFolderAsync("DupConn");
        await storage.CreateConnectionFolderAsync("DupConn");
    }

    [Fact]
    public async Task DatabaseSessionAndMetadata_InvalidAndEmptyInputs_DoNotCrash()
    {
        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        await session.DisconnectAllAsync();
        metadata.ClearAllCaches();

        Assert.Empty(await session.GetTablesAsync("missing"));
        Assert.Empty(await session.GetRoutinesAsync("missing"));
        Assert.Empty(await session.GetServerDatabasesAsync("missing"));
        Assert.Empty(await session.GetPrimaryKeyColumnsAsync("", "missing"));
        Assert.Empty(await session.GetColumnsAsync("", "missing"));
        Assert.Empty(await session.GetForeignKeyRelationsAsync("", "missing"));
        Assert.False(await session.SwitchActiveDatabaseCatalogAsync("", "missing"));
        Assert.Null(await metadata.GetTableSchemaAsync("", "missing"));
        Assert.Null(await metadata.GetDatabaseSchemaSnapshotAsync("missing"));
        metadata.InvalidateTable("", "missing");
        metadata.InvalidateTable(null!, null);
        metadata.InvalidateSession(null);
        await session.DisconnectAsync("missing");
    }

    [Fact]
    public void DiagramModal_CyclesSelfReferenceAndMissingTargets_DoNotCrash()
    {
        var a = new DiagramTableItem { TableName = "A", Schema = "dbo" };
        var b = new DiagramTableItem { TableName = "B", Schema = "dbo" };
        var c = new DiagramTableItem { TableName = "C", Schema = "dbo" };
        a.Columns.Add(new DiagramColumnItem { ColumnName = "BId", IsForeignKey = true, ReferencedTable = "B" });
        a.Columns.Add(new DiagramColumnItem { ColumnName = "SelfId", IsForeignKey = true, ReferencedTable = "A" });
        a.Columns.Add(new DiagramColumnItem { ColumnName = "GhostId", IsForeignKey = true, ReferencedTable = "DoesNotExist" });
        b.Columns.Add(new DiagramColumnItem { ColumnName = "CId", IsForeignKey = true, ReferencedTable = "C" });
        c.Columns.Add(new DiagramColumnItem { ColumnName = "AId", IsForeignKey = true, ReferencedTable = "A" });

        var vm = new DatabaseDiagramModalViewModel();
        var ex = Record.Exception(() => vm.LoadTables([a, b, c], "CyclicDb", DatabaseType.SQLite, "cyclic_db"));
        Assert.Null(ex);
        Assert.Equal(3, vm.TotalTablesCount);
        Assert.Equal(4, vm.Relations.Count);

        vm.ViewTableDataCommand.Execute(null);
        vm.GenerateDdlCommand.Execute(null);
    }

    [Fact]
    public void ViewModels_NullCommandParametersAndUnclosedTsvQuotes_DoNotCrash()
    {
        var editor = new EditorViewModel();
        editor.SelectTabCommand.Execute(null);
        editor.CloseTabCommand.Execute(null);
        editor.CloseOtherTabsCommand.Execute(null);

        var footer = new FooterViewModel();
        footer.SelectTabCommand.Execute("");
        footer.CloseTabCommand.Execute("NonExistentTab");

        var term = new TerminalViewModel();
        term.SelectSessionCommand.Execute(null);
        term.CloseSessionCommand.Execute(null);
        term.CloseOtherSessionsCommand.Execute(null);

        var qvm = new QueryResultTableViewModel();
        Assert.NotEmpty(QueryResultTableViewModel.ParseClipboardTsv("\"unclosed\tcell\nrow2"));
        qvm.DeleteRow(null);
        qvm.DeleteRows([]);
        qvm.DeleteColumns([]);
        qvm.OpenEditCell(null, null);
        qvm.OpenEditSelectedCellCommand.Execute(null);
        qvm.GenerateUpdateQuery();
        qvm.GenerateDeleteQuery();
        qvm.PushNavigationState("Empty");
        qvm.NavigateBackCommand.Execute(null);

        var importVm = new ImportDataModalViewModel();
        importVm.AutoMapColumnsCommand.Execute(null);
        importVm.MapByPositionCommand.Execute(null);
        importVm.ClearMappingsCommand.Execute(null);
        importVm.FitToViewCommand.Execute(null);

        var editVm = new EditCellModalViewModel();
        editVm.CopyQueryToEditorCommand.Execute(null);
        editVm.CancelCommand.Execute(null);
    }

    [Fact]
    public void ShellDetectorService_WeirdInputs_DoNotCrash()
    {
        Assert.Null(ShellDetectorService.FindInPath(""));
        Assert.Null(ShellDetectorService.FindInPath("   "));
        Assert.Null(ShellDetectorService.FindInPath(null!));
        Assert.Null(ShellDetectorService.FindInPath("bad<>|*name"));
    }

    [Fact]
    public async Task AppUpdateService_MalformedArrayAndHugeVersion_DoNotCrash()
    {
        Assert.False(AppUpdateService.TryParseVersion("999999999999999999.1.1", out _));

        var handler = new StubHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("""[null, 42, "str", {"draft": null, "tag_name": 123, "assets": "not-an-array"}]""")
        });
        var svc = new AppUpdateService(new HttpClient(handler));
        var res = await svc.CheckForUpdatesAsync();
        Assert.Null(res);
    }

    [Fact]
    public void DemoDataProvider_NullAndEmptyInputs_DoNotCrash()
    {
        Assert.Equal(string.Empty, DemoDataProvider.NormalizeTableName(null));
        Assert.False(DemoDataProvider.IsSampleTableName(null));
        Assert.Null(DemoDataProvider.GetSampleRow("Users", "ID", null));
        Assert.NotEmpty(DemoDataProvider.GetSampleSchemaColumns(""));
        Assert.NotEmpty(DemoDataProvider.GetSampleTableMetadata("").Columns);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_fn(request));
    }
}
