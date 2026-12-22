using Quell.Services;

namespace Quell.Tests.Services;

public class ExcelDataServiceTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_excel");

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("A1", 0)]
    [InlineData("B2", 1)]
    [InlineData("Z10", 25)]
    [InlineData("AA1", 26)]
    [InlineData("AB99", 27)]
    [InlineData("AZ1", 51)]
    [InlineData("BA1", 52)]
    [InlineData("a1", 0)]
    [InlineData("", 0)]
    public void ParseColumnIndexFromRef_ReturnsExpectedZeroBasedIndex(string cellRef, int expected)
    {
        Assert.Equal(expected, ExcelDataService.ParseColumnIndexFromRef(cellRef));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(1, "B")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    [InlineData(51, "AZ")]
    [InlineData(52, "BA")]
    [InlineData(-1, "")]
    public void IndexToColumnLetter_ReturnsExpectedExcelColumnLetter(int index, string expected)
    {
        Assert.Equal(expected, ExcelDataService.IndexToColumnLetter(index));
    }

    [Fact]
    public void CreateXlsx_AndReadXlsx_RoundTripsHeadersRowsAndSpecialCharacters()
    {
        var path = _temp.GetPath("roundtrip.xlsx");
        var headers = new List<string> { "Id", "Name", "Notes" };
        var rows = new List<List<string>>
        {
            new() { "1", "Alice & Bob", "Line <1> \"quoted\"" },
            new() { "2", "سارا محمدی", "Tab\there\x01" + "CtrlStripped" }
        };

        ExcelDataService.CreateXlsx(path, "Users/Data:*?[]VeryLongSheetNameOverThirtyOneChars", headers, rows, includeHeaders: true);

        Assert.True(File.Exists(path));
        var read = ExcelDataService.ReadXlsx(path, firstRowIsHeader: true);

        Assert.Equal(headers, read.Headers);
        Assert.Equal(2, read.TotalRowCount);
        Assert.Equal(3, read.TotalColumnCount);
        Assert.Equal("Alice & Bob", read.Rows[0][1]);
        Assert.Equal("Line <1> \"quoted\"", read.Rows[0][2]);
        Assert.Equal("سارا محمدی", read.Rows[1][1]);
        Assert.Equal("Tab\thereCtrlStripped", read.Rows[1][2]);
        Assert.True(read.ActiveSheet.Length <= 31);
    }

    [Fact]
    public void CreateXlsx_WithoutHeaders_AndReadWithoutHeaderFlag_GeneratesColumnNames()
    {
        var path = _temp.GetPath("no_headers.xlsx");
        var rows = new List<List<string>>
        {
            new() { "10", "Alpha" },
            new() { "20", "Beta" }
        };

        ExcelDataService.CreateXlsx(path, "Sheet1", ["Id", "Name"], rows, includeHeaders: false);
        var read = ExcelDataService.ReadXlsx(path, firstRowIsHeader: false);

        Assert.Equal(2, read.TotalRowCount);
        Assert.Equal(2, read.TotalColumnCount);
        Assert.Equal("10", read.Rows[0][0]);
        Assert.Equal("Beta", read.Rows[1][1]);
    }

    [Fact]
    public void ReadCsv_CommaSemicolonAndTabDelimiters_ParseCorrectly()
    {
        var commaPath = _temp.WriteFile("comma.csv", "Id,Name,Note\n1,\"Smith, John\",\"He said \"\"hi\"\"\"\n2,Bob,Plain");
        var comma = ExcelDataService.ReadCsv(commaPath, firstRowIsHeader: true);
        Assert.Equal(["Id", "Name", "Note"], comma.Headers);
        Assert.Equal(2, comma.TotalRowCount);
        Assert.Equal("Smith, John", comma.Rows[0][1]);
        Assert.Equal("He said \"hi\"", comma.Rows[0][2]);

        var semiPath = _temp.WriteFile("semi.csv", "Id;Name\n1;Alice\n2;Bob");
        var semi = ExcelDataService.ReadCsv(semiPath, firstRowIsHeader: true);
        Assert.Equal(["Id", "Name"], semi.Headers);
        Assert.Equal("Alice", semi.Rows[0][1]);

        var tabPath = _temp.WriteFile("tabs.csv", "Id\tName\n1\tCharlie\n2\tDana");
        var tab = ExcelDataService.ReadCsv(tabPath, firstRowIsHeader: true);
        Assert.Equal(["Id", "Name"], tab.Headers);
        Assert.Equal("Dana", tab.Rows[1][1]);
    }

    [Fact]
    public void ReadCsv_WithoutHeaders_AndSkippingBlankLines_WorksCorrectly()
    {
        var path = _temp.WriteFile("blank.csv", "\n10,Alpha\n\n20,Beta\n");

        var data = ExcelDataService.ReadCsv(path, firstRowIsHeader: false);

        Assert.Equal(2, data.TotalRowCount);
        Assert.Equal(2, data.TotalColumnCount);
        Assert.Equal("10", data.Rows[0][0]);
        Assert.Equal("Beta", data.Rows[1][1]);
    }

    [Fact]
    public void ReadSpreadsheet_MissingFile_ThrowsFileNotFoundException()
    {
        var missing = _temp.GetPath("does_not_exist.xlsx");
        Assert.Throws<FileNotFoundException>(() => ExcelDataService.ReadSpreadsheet(missing));
    }

    [Fact]
    public void ReadSpreadsheet_DispatchesByExtensionForCsvAndXlsx()
    {
        var csv = _temp.WriteFile("sample.csv", "A,B\n1,2");
        var xlsx = _temp.GetPath("sample.xlsx");
        ExcelDataService.CreateXlsx(xlsx, "Data", ["A", "B"], [["3", "4"]]);

        var csvData = ExcelDataService.ReadSpreadsheet(csv);
        var xlsxData = ExcelDataService.ReadSpreadsheet(xlsx);

        Assert.Equal("2", csvData.Rows[0][1]);
        Assert.Equal("4", xlsxData.Rows[0][1]);
    }

    [Fact]
    public void ReadSpreadsheetXml_ParsesWorkbookRows()
    {
        var xml = """
            <?xml version="1.0"?>
            <Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet"
                      xmlns:ss="urn:schemas-microsoft-com:office:spreadsheet">
              <Worksheet ss:Name="Employees">
                <Table>
                  <Row>
                    <Cell><Data ss:Type="String">Id</Data></Cell>
                    <Cell><Data ss:Type="String">Name</Data></Cell>
                  </Row>
                  <Row>
                    <Cell><Data ss:Type="Number">1</Data></Cell>
                    <Cell><Data ss:Type="String">Alice</Data></Cell>
                  </Row>
                </Table>
              </Worksheet>
            </Workbook>
            """;
        var path = _temp.WriteFile("sample.xls", xml);

        var data = ExcelDataService.ReadSpreadsheetXml(path, firstRowIsHeader: true);

        Assert.Equal("Employees", data.ActiveSheet);
        Assert.Equal(["Id", "Name"], data.Headers);
        Assert.Single(data.Rows);
        Assert.Equal("Alice", data.Rows[0][1]);
    }

    [Fact]
    public void CreateExcelTemplate_CreatesBothCsvAndXlsxTemplates()
    {
        var cols = new List<(string ColumnName, string DataType, bool IsRequired)>
        {
            ("Id", "INT", true),
            ("Email", "NVARCHAR(200)", true),
            ("Notes", "TEXT", false)
        };

        var csvPath = _temp.GetPath("template.csv");
        ExcelDataService.CreateExcelTemplate(csvPath, "Users", cols);
        Assert.True(File.Exists(csvPath));
        var csv = ExcelDataService.ReadCsv(csvPath);
        Assert.Equal(["Id", "Email", "Notes"], csv.Headers);

        var xlsxPath = _temp.GetPath("nested/template.xlsx");
        ExcelDataService.CreateExcelTemplate(xlsxPath, "Users", cols);
        Assert.True(File.Exists(xlsxPath));
        var xlsx = ExcelDataService.ReadXlsx(xlsxPath);
        Assert.Equal(["Id", "Email", "Notes"], xlsx.Headers);
    }
}
