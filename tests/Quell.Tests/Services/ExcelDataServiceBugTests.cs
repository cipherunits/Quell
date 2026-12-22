using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Quell.Services;

namespace Quell.Tests.Services;

public class ExcelDataServiceBugTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_excel_bugs");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ReadXlsx_ReorderedSheetsViaWorkbookRels_ResolvesTargetWorksheetAccurately()
    {
        var path = _temp.GetPath("reordered.xlsx");
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="Summary" sheetId="1" r:id="rId2"/>
                    <sheet name="Orders" sheetId="2" r:id="rId1"/>
                  </sheets>
                </workbook>
                """);
            WriteZipEntry(archive, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="/xl/worksheets/sheet2.xml"/>
                </Relationships>
                """);
            WriteZipEntry(archive, "xl/worksheets/sheet1.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>OrderId</t></is></c></row>
                    <row r="2"><c r="A2"><v>9001</v></c></row>
                  </sheetData>
                </worksheet>
                """);
            WriteZipEntry(archive, "xl/worksheets/sheet2.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Metric</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>TotalSales</t></is></c></row>
                  </sheetData>
                </worksheet>
                """);
        }

        // First sheet in workbook.xml is "Summary" which maps to sheet2.xml
        var summary = ExcelDataService.ReadXlsx(path);
        Assert.Equal("Summary", summary.ActiveSheet);
        Assert.Equal(["Metric"], summary.Headers);
        Assert.Equal("TotalSales", summary.Rows[0][0]);

        // Case-insensitive targetSheet "orders" maps via rId1 to sheet1.xml
        var orders = ExcelDataService.ReadXlsx(path, targetSheet: "orders");
        Assert.Equal("Orders", orders.ActiveSheet);
        Assert.Equal(["OrderId"], orders.Headers);
        Assert.Equal("9001", orders.Rows[0][0]);
    }

    [Fact]
    public void ReadXlsx_MissingCellRef_RichTextInlineStr_PhoneticRuby_AndLeadingBlankRow_ParsedCorrectly()
    {
        var path = _temp.GetPath("edge_xml.xlsx");
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="Data" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            WriteZipEntry(archive, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """);
            WriteZipEntry(archive, "xl/sharedStrings.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="1" uniqueCount="1">
                  <si>
                    <t>東京</t>
                    <rPh sb="0" eb="2"><t>トウキョウ</t></rPh>
                  </si>
                </sst>
                """);
            WriteZipEntry(archive, "xl/worksheets/sheet1.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>   </t></is></c></row>
                    <row r="2">
                      <c t="inlineStr"><is><t>City</t></is></c>
                      <c t="inlineStr"><is><r><t>Rich </t></r><r><t>Header</t></r></is></c>
                    </row>
                    <row r="3">
                      <c t="s"><v>0</v></c>
                      <c t="inlineStr"><is><r><t>Hello </t></r><r><t>World</t></r><rPh sb="0" eb="5"><t>IGNORED</t></rPh></is></c>
                    </row>
                  </sheetData>
                </worksheet>
                """);
        }

        var result = ExcelDataService.ReadXlsx(path, firstRowIsHeader: true);
        Assert.Equal(["City", "Rich Header"], result.Headers);
        Assert.Single(result.Rows);
        Assert.Equal("東京", result.Rows[0][0]);
        Assert.Equal("Hello World", result.Rows[0][1]);
    }

    [Fact]
    public void ReadXlsx_MalformedHugeColumnRef_DoesNotCauseOutOfMemory()
    {
        var path = _temp.GetPath("huge_col.xlsx");
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            WriteZipEntry(archive, "xl/worksheets/sheet1.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1">
                      <c r="A1" t="inlineStr"><is><t>Name</t></is></c>
                      <c r="ZZZZZZZZ1"><v>42</v></c>
                    </row>
                  </sheetData>
                </worksheet>
                """);
        }

        var result = ExcelDataService.ReadXlsx(path, firstRowIsHeader: false);
        Assert.Single(result.Rows);
        Assert.Equal("Name", result.Rows[0][0]);
        Assert.True(result.TotalColumnCount <= 16384);
    }

    [Fact]
    public void ReadCsv_MultilineQuotedFields_AreKeptInSingleRow()
    {
        var path = _temp.WriteFile("multiline.csv", "Id,Bio,Status\n1,\"Line 1\nLine 2\",Active\n2,\"Single\",Done\n");
        var data = ExcelDataService.ReadCsv(path, firstRowIsHeader: true);

        Assert.Equal(["Id", "Bio", "Status"], data.Headers);
        Assert.Equal(2, data.TotalRowCount);
        Assert.Equal("Line 1\nLine 2", data.Rows[0][1]);
        Assert.Equal("Active", data.Rows[0][2]);
        Assert.Equal("Single", data.Rows[1][1]);
    }

    [Fact]
    public void ReadCsv_QuotedCommasWithSemicolons_AndTsvExtension_DetectDelimiterCorrectly()
    {
        var semiPath = _temp.WriteFile("semi_quoted.csv", "Id;Address\n1;\"Apt 1, Block 2, Street 3, City 4\"\n");
        var semi = ExcelDataService.ReadCsv(semiPath, firstRowIsHeader: true);
        Assert.Equal(["Id", "Address"], semi.Headers);
        Assert.Single(semi.Rows);
        Assert.Equal("Apt 1, Block 2, Street 3, City 4", semi.Rows[0][1]);

        var tsvPath = _temp.WriteFile("items.tsv", "Id\tTags\n1\ta,b,c,d,e\n");
        var tsv = ExcelDataService.ReadCsv(tsvPath, firstRowIsHeader: true);
        Assert.Equal(["Id", "Tags"], tsv.Headers);
        Assert.Single(tsv.Rows);
        Assert.Equal("a,b,c,d,e", tsv.Rows[0][1]);
    }

    [Fact]
    public void ReadCsv_UnquotedQuoteInMiddle_AndQuotedWhitespace_ParsedCleanly()
    {
        var path = _temp.WriteFile("quotes.csv", "Id,Product,Code\n1,12\" Monitor,\"  ABC  \"\n");
        var data = ExcelDataService.ReadCsv(path, firstRowIsHeader: true);

        Assert.Single(data.Rows);
        Assert.Equal("1", data.Rows[0][0]);
        Assert.Equal("12\" Monitor", data.Rows[0][1]);
        Assert.Equal("  ABC  ", data.Rows[0][2]);
    }

    [Fact]
    public void ReadSpreadsheet_RenamedExtensionlessXlsx_DetectsZipMagicBytes()
    {
        var path = _temp.GetPath("workbook_no_ext.dat");
        ExcelDataService.CreateXlsx(path, "Sales", ["Id", "Amount"], [["1", "250"]]);

        var data = ExcelDataService.ReadSpreadsheet(path);
        Assert.Equal("Sales", data.ActiveSheet);
        Assert.Equal(["Id", "Amount"], data.Headers);
        Assert.Single(data.Rows);
        Assert.Equal("250", data.Rows[0][1]);
    }

    [Fact]
    public void ReadSpreadsheetXml_HonorsTargetSheetAndSparseSsIndex()
    {
        var xml = """
            <?xml version="1.0"?>
            <Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet"
                      xmlns:ss="urn:schemas-microsoft-com:office:spreadsheet">
              <Worksheet ss:Name="First">
                <Table>
                  <Row><Cell><Data ss:Type="String">Ignore</Data></Cell></Row>
                </Table>
              </Worksheet>
              <Worksheet ss:Name="Second">
                <Table>
                  <Row>
                    <Cell><Data ss:Type="String">A</Data></Cell>
                    <Cell><Data ss:Type="String">B</Data></Cell>
                    <Cell><Data ss:Type="String">C</Data></Cell>
                  </Row>
                  <Row>
                    <Cell><Data ss:Type="Number">1</Data></Cell>
                    <Cell ss:Index="3"><Data ss:Type="String">InColC</Data></Cell>
                  </Row>
                </Table>
              </Worksheet>
            </Workbook>
            """;
        var path = _temp.WriteFile("sparse.xml", xml);

        var data = ExcelDataService.ReadSpreadsheet(path, targetSheet: "second", firstRowIsHeader: true);
        Assert.Equal("Second", data.ActiveSheet);
        Assert.Equal(["A", "B", "C"], data.Headers);
        Assert.Single(data.Rows);
        Assert.Equal("1", data.Rows[0][0]);
        Assert.Equal("", data.Rows[0][1]);
        Assert.Equal("InColC", data.Rows[0][2]);
    }

    [Fact]
    public void CreateXlsx_StripsInvalidXmlCharsSurrogatesAndApostropheSheetNames()
    {
        var path = _temp.GetPath("sanitized.xlsx");
        var headers = new List<string> { "ColA" };
        var rows = new List<List<string>>
        {
            new() { "Good" + "\uFFFF" + "\uFFFE" + "\uD800" + "End" }
        };

        ExcelDataService.CreateXlsx(path, "'My/Sheet?'", headers, rows);

        // Must be strictly valid XML parseable by XDocument and readable back by ReadXlsx
        var read = ExcelDataService.ReadXlsx(path);
        Assert.Equal("GoodEnd", read.Rows[0][0]);
        Assert.False(read.ActiveSheet.StartsWith('\''));
        Assert.False(read.ActiveSheet.EndsWith('\''));

        using var zip = ZipFile.OpenRead(path);
        using var wbStream = zip.GetEntry("xl/workbook.xml")!.Open();
        Assert.NotNull(XDocument.Load(wbStream));
    }

    [Fact]
    public void CreateExcelTemplate_NullDataTypeAndTsvExtension_WorkSafely()
    {
        var cols = new List<(string ColumnName, string DataType, bool IsRequired)>
        {
            ("Id", null!, true),
            ("Title", "VARCHAR", false)
        };

        var tsvPath = _temp.GetPath("template.tsv");
        ExcelDataService.CreateExcelTemplate(tsvPath, "Items", cols);

        string text = File.ReadAllText(tsvPath, Encoding.UTF8);
        Assert.Contains("Id\tTitle", text);
        Assert.Contains("[TEXT] Required", text);
    }

    [Fact]
    public void IndexToColumnLetter_IntMaxValue_DoesNotOverflow()
    {
        // 0-based index: int.MaxValue - 1 => 2147483647 (FXSHRXW), int.MaxValue => 2147483648 (FXSHRXX)
        Assert.Equal("FXSHRXW", ExcelDataService.IndexToColumnLetter(int.MaxValue - 1));
        Assert.Equal("FXSHRXX", ExcelDataService.IndexToColumnLetter(int.MaxValue));
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }
}
