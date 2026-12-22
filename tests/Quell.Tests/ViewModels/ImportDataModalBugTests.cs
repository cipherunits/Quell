using System.IO.Compression;
using System.Text;
using Quell.Services;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class ImportDataModalBugTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_import_bugs");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task ChangingSelectedSheet_AndFirstRowIsHeader_ReloadsWorkbookData()
    {
        var path = _temp.GetPath("multisheet.xlsx");
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="SheetA" sheetId="1" r:id="rId1"/>
                    <sheet name="SheetB" sheetId="2" r:id="rId2"/>
                  </sheets>
                </workbook>
                """);
            WriteZipEntry(archive, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
                </Relationships>
                """);
            WriteZipEntry(archive, "xl/worksheets/sheet1.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>ColA</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>ValA</t></is></c></row>
                  </sheetData>
                </worksheet>
                """);
            WriteZipEntry(archive, "xl/worksheets/sheet2.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>ColB</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>ValB1</t></is></c></row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>ValB2</t></is></c></row>
                  </sheetData>
                </worksheet>
                """);
        }

        var vm = new ImportDataModalViewModel { FilePath = path };
        await vm.LoadSpreadsheetFileAsync(path);
        Assert.Equal("SheetA", vm.SelectedSheet);
        Assert.Equal(["ColA"], vm.ExcelHeaders);
        Assert.Equal(1, vm.TotalExcelRowsCount);

        // Switching SelectedSheet MUST reload SheetB
        vm.SelectedSheet = "SheetB";
        await WaitUntilAsync(() => vm.ExcelHeaders.Contains("ColB"), 2000);
        Assert.Equal(["ColB"], vm.ExcelHeaders);
        Assert.Equal(2, vm.TotalExcelRowsCount);

        // Toggling FirstRowIsHeader to false MUST treat header row as data (3 rows)
        vm.FirstRowIsHeader = false;
        await WaitUntilAsync(() => vm.TotalExcelRowsCount == 3, 2000);
        Assert.Equal(3, vm.TotalExcelRowsCount);
    }

    [Theory]
    [InlineData("نام: علی", -1)]
    [InlineData("Status: Active", -1)]
    [InlineData("A-Bad: Header", -1)]
    [InlineData("ABCD: TooLong", -1)]
    [InlineData("XFE: OutOfRange", -1)]
    [InlineData("A: Id", 0)]
    [InlineData("Z: Last", 25)]
    [InlineData("AA: Next", 26)]
    [InlineData("XFD: Max", 16383)]
    public void ExtractExcelColumnIndex_StrictlyValidatesAsciiExcelColumnLetters(string option, int expected)
    {
        var vm = new ImportDataModalViewModel();
        Assert.Equal(expected, vm.ExtractExcelColumnIndex(option));
    }

    [Fact]
    public void ImportColumnMappingItem_NotifiesStatusBadgeAndUpdatesQualityOnManualRemapAndNull()
    {
        var item = new ImportColumnMappingItem { TargetColumnName = "Email" };
        var notified = new List<string?>();
        item.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        item.SelectedExcelColumn = "A: Email";
        item.MatchQuality = "Exact Match";
        notified.Clear();

        // Changing MatchQuality directly must notify StatusBadge
        item.MatchQuality = "Smart Match";
        Assert.Contains(nameof(ImportColumnMappingItem.StatusBadge), notified);

        // Manually remapping from Smart Match to a different column must update MatchQuality to "Manual"
        item.SelectedExcelColumn = "B: BackupEmail";
        Assert.Equal("Manual", item.MatchQuality);

        // Null/empty selection must become Unmapped
        item.SelectedExcelColumn = "";
        Assert.Equal("Unmapped", item.MatchQuality);
    }

    [Fact]
    public void SelectedImportMode_Null_DoesNotThrow()
    {
        var vm = new ImportDataModalViewModel();
        vm.SelectedImportMode = null!;
        Assert.False(vm.IsOverwriteMode);
        Assert.False(vm.IsTruncateMode);
        Assert.False(string.IsNullOrWhiteSpace(vm.ImportButtonText));
    }

    [Fact]
    public async Task LoadSpreadsheetFileAsync_DuplicateHeadersAndFailedReload_BehaveCleanly()
    {
        var dupCsv = _temp.WriteFile("dup.csv", "Name,Name\nAlice,Smith\n");
        var vm = new ImportDataModalViewModel { FilePath = dupCsv };

        await vm.LoadSpreadsheetFileAsync(dupCsv);
        Assert.True(vm.HasFileLoaded);
        Assert.Single(vm.RawPreviewRows);
        Assert.Equal(2, vm.RawPreviewRows[0].Count);
        Assert.Contains("Alice", vm.RawPreviewRows[0].Values);
        Assert.Contains("Smith", vm.RawPreviewRows[0].Values);

        // Now load a corrupt .xlsx file -> stale data from previous file must be cleared
        var badXlsx = _temp.WriteFile("corrupt.xlsx", "not a zip archive");
        vm.FilePath = badXlsx;
        await vm.LoadSpreadsheetFileAsync(badXlsx);
        Assert.False(vm.HasFileLoaded);
        Assert.Empty(vm.AllRawRows);
        Assert.Empty(vm.ExcelHeaders);
        Assert.Empty(vm.RawPreviewRows);
        Assert.Equal(0, vm.TotalExcelRowsCount);
    }

    [Fact]
    public void SetAvailableTables_EmptyList_ClearsSelectedTableAndMappings()
    {
        var vm = new ImportDataModalViewModel();
        vm.SetAvailableTables(["Users"], "Users");
        vm.ColumnMappings.Add(new ImportColumnMappingItem { TargetColumnName = "Id" });

        vm.SetAvailableTables(Array.Empty<string>());
        Assert.Null(vm.SelectedTable);
        Assert.Empty(vm.ColumnMappings);
        Assert.Empty(vm.AvailableKeyColumns);
    }

    [Fact]
    public void SanitizeTemplateFileName_PreventsPathTraversalAndInvalidChars()
    {
        string safe = ImportDataModalViewModel.SanitizeTemplateFileName(@"..\..\Windows\System32\evil:table*name?");
        Assert.DoesNotContain("..", safe);
        Assert.DoesNotContain("\\", safe);
        Assert.DoesNotContain("/", safe);
        Assert.DoesNotContain(":", safe);
        Assert.DoesNotContain("*", safe);
        Assert.DoesNotContain("?", safe);
        Assert.False(Path.IsPathRooted(safe));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs)
    {
        var start = Environment.TickCount64;
        while (!condition() && Environment.TickCount64 - start < timeoutMs)
        {
            await Task.Delay(25);
        }
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }
}
