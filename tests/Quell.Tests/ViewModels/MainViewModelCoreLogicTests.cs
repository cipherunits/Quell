using System.Xml.Linq;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class MainViewModelCoreLogicTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_mainvm_bugs");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ExtractTableNameFromQuery_IgnoresCommentsStringsHandlesSpacesAndDml()
    {
        Assert.Equal("RealUsers", MainViewModel.ExtractTableNameFromQuery("-- SELECT * FROM FakeTable\nSELECT * FROM RealUsers;"));
        Assert.Equal("RealUsers", MainViewModel.ExtractTableNameFromQuery("SELECT 'FROM FakeTable' AS Note FROM RealUsers;"));
        Assert.Equal("[Order Details]", MainViewModel.ExtractTableNameFromQuery("SELECT * FROM [Order Details] WHERE Quantity > 1;"));
        Assert.Equal("\"Order Details\"", MainViewModel.ExtractTableNameFromQuery("SELECT * FROM \"Order Details\";"));
        Assert.Equal("dbo.Users", MainViewModel.ExtractTableNameFromQuery("UPDATE dbo.Users SET Name = 'A' WHERE Id = 1;"));
        Assert.Equal("public.orders", MainViewModel.ExtractTableNameFromQuery("INSERT INTO public.orders (Id) VALUES (1);"));
    }

    [Fact]
    public void GenerateExcelXml_HandlesZeroDecimalsNonFiniteLeadingZerosAndIllegalXmlChars()
    {
        var columns = new List<string> { "Zero", "Dec", "Code", "NaNVal", "InfVal", "BadXml" };
        var rows = new List<Dictionary<string, string>>
        {
            new()
            {
                ["Zero"] = "0",
                ["Dec"] = "0.5",
                ["Code"] = "00701",
                ["NaNVal"] = "NaN",
                ["InfVal"] = "Infinity",
                ["BadXml"] = "Hi\x01\uFFFFThere"
            }
        };

        string xml = MainViewModel.GenerateExcelXml(columns, rows, includeHeaders: true);

        // Must parse cleanly as strict XML 1.0
        var doc = XDocument.Parse(xml);
        XNamespace ss = "urn:schemas-microsoft-com:office:spreadsheet";
        var dataRowCells = doc.Descendants(ss + "Row").Skip(1).First().Elements(ss + "Cell").ToList();

        Assert.Equal("Number", dataRowCells[0].Element(ss + "Data")!.Attribute(ss + "Type")!.Value);
        Assert.Equal("Number", dataRowCells[1].Element(ss + "Data")!.Attribute(ss + "Type")!.Value);
        Assert.Equal("String", dataRowCells[2].Element(ss + "Data")!.Attribute(ss + "Type")!.Value);
        Assert.Equal("String", dataRowCells[3].Element(ss + "Data")!.Attribute(ss + "Type")!.Value);
        Assert.Equal("String", dataRowCells[4].Element(ss + "Data")!.Attribute(ss + "Type")!.Value);
        Assert.Equal("HiThere", dataRowCells[5].Element(ss + "Data")!.Value);
    }

    [Fact]
    public void ExtractRowValues_DoesNotMisclassifyPointOrInterval_RejectsAccountingParens_AndParsesBoolVariants()
    {
        var mappings = new List<ImportColumnMappingItem>
        {
            new() { TargetColumnName = "Location", DataType = "POINT", SelectedExcelColumn = "A: Location" },
            new() { TargetColumnName = "Duration", DataType = "INTERVAL", SelectedExcelColumn = "B: Duration" },
            new() { TargetColumnName = "Amount", DataType = "DECIMAL(10,2)", SelectedExcelColumn = "C: Amount" },
            new() { TargetColumnName = "IsActive", DataType = "BOOLEAN", SelectedExcelColumn = "D: IsActive" },
            new() { TargetColumnName = "IsFlagged", DataType = "BIT", SelectedExcelColumn = "E: IsFlagged" }
        };

        var row = new List<string> { "123", "456", "(50)", "1", "yes" };

        var pgVals = MainViewModel.ExtractRowValues(row, mappings, DatabaseType.PostgreSQL);
        Assert.Equal("'123'", pgVals[0]); // POINT must remain a quoted string
        Assert.Equal("'456'", pgVals[1]); // INTERVAL must remain a quoted string
        Assert.Equal("'(50)'", pgVals[2]); // Accounting parens must not silently turn into -50
        Assert.Equal("TRUE", pgVals[3]);   // "1" -> TRUE on PostgreSQL
        Assert.Equal("TRUE", pgVals[4]);   // "yes" -> TRUE on PostgreSQL

        var mssqlVals = MainViewModel.ExtractRowValues(["1", "2", "12.50", "no", "0"], mappings, DatabaseType.MSSQL);
        Assert.Equal("12.50", mssqlVals[2]);
        Assert.Equal("0", mssqlVals[3]);
        Assert.Equal("0", mssqlVals[4]);
    }

    [Fact]
    public void BuildOverwriteInsertStatement_MySqlIncludesFromDual()
    {
        string mysql = MainViewModel.BuildOverwriteInsertStatement(
            DatabaseType.MySQL,
            "`Orders`",
            "`Id`, `Total`",
            ["1", "99.5"],
            "`Id`",
            "1");
        Assert.Contains("FROM DUAL WHERE NOT EXISTS", mysql);

        string pg = MainViewModel.BuildOverwriteInsertStatement(
            DatabaseType.PostgreSQL,
            "\"Orders\"",
            "\"Id\", \"Total\"",
            ["1", "99.5"],
            "\"Id\"",
            "1");
        Assert.DoesNotContain("FROM DUAL", pg);
    }

    [Fact]
    public async Task ExecuteDataExportAsync_SqlExport_UsesDialectQuotingAndEmitsRealNull()
    {
        var vm = new MainViewModel();
        vm.SampleQueryResult.CurrentDatabaseType = DatabaseType.PostgreSQL;
        vm.SampleQueryResult.CurrentTableName = "public.Orders";

        var row = new QueryResultRow();
        row["Id"] = "1";
        row["Note"] = "NULL";
        row["Customer"] = "O'Brien";
        vm.SampleQueryResult.SetResults(["Id", "Note", "Customer"], [row], "1 ms");

        string outPath = _temp.GetPath("orders.sql");
        var (success, _, rowCount) = await vm.ExecuteDataExportAsync(
            source: "Active Query Results",
            tableName: "public.Orders",
            includeHeaders: true,
            filePath: outPath);

        Assert.True(success);
        Assert.Equal(1, rowCount);

        string sql = await File.ReadAllTextAsync(outPath);
        Assert.Contains("INSERT INTO \"public\".\"Orders\" (\"Id\", \"Note\", \"Customer\")", sql);
        Assert.Contains("VALUES ('1', NULL, 'O''Brien');", sql);
        Assert.DoesNotContain("'NULL'", sql);
    }

    [Fact]
    public async Task GenerateTableScriptAsync_CompositePkDdl_AndEmptyColumnsUpdate_EmitValidSql()
    {
        var sessionSvc = DatabaseSessionService.Instance;
        var prevKeys = sessionSvc.OpenSessions.Select(s => s.Key).ToList();

        var connectRes = await sessionSvc.ConnectAsync(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.SQLite,
            FilePath = ":memory:"
        });
        Assert.True(connectRes.Success);
        var key = sessionSvc.ActiveSession!.Key;

        try
        {
            var createRes = await sessionSvc.ExecuteQueryAsync(
                "CREATE TABLE TenantUsers (TenantId INTEGER NOT NULL, UserId INTEGER NOT NULL, Role TEXT, PRIMARY KEY (TenantId, UserId));",
                key);
            Assert.True(createRes.Success);

            var vm = new MainViewModel();
            vm.SelectedTargetDatabase = new TargetDatabaseItem
            {
                Key = key,
                DisplayName = "mem",
                DatabaseType = DatabaseType.SQLite
            };

            await vm.GenerateTableScriptAsync("TenantUsers", key, "DDL");
            string ddl = vm.Editor.SelectedTab!.Text;
            Assert.Contains("PRIMARY KEY (\"TenantId\", \"UserId\")", ddl);
            // Must NOT emit duplicate column-level PRIMARY KEY clauses
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(ddl, @"\bPRIMARY KEY\b"));

            // UPDATE mode when table has no columns (offline/unknown) must still emit a valid SET placeholder
            await vm.GenerateTableScriptAsync("UnknownTable", "missing-session", "UPDATE");
            string upd = vm.Editor.SelectedTab!.Text;
            Assert.Contains("SET", upd);
            Assert.Contains(" = ", upd);
        }
        finally
        {
            if (!prevKeys.Contains(key))
            {
                await sessionSvc.DisconnectAsync(key);
            }
        }
    }
}
