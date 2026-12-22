using Quell.Services;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class ImportDataModalViewModelTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_import");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ImportColumnMappingItem_UnlinkBadgesAndSamplePreview_WorkCorrectly()
    {
        var changed = 0;
        var item = new ImportColumnMappingItem
        {
            TargetColumnName = "Email",
            DataType = "NVARCHAR(200)",
            IsRequired = true,
            OnMappingChanged = () => changed++,
            ResolveSampleValueCallback = col => col.Contains("Email") ? "alice@example.com" : ""
        };

        Assert.True(item.IsSkipped);
        Assert.True(item.HasWarning);

        item.SelectedExcelColumn = "A — Email";
        Assert.True(item.IsMapped);
        Assert.False(item.HasWarning);
        Assert.Equal("alice@example.com", item.SamplePreviewValue);
        Assert.True(changed > 0);

        item.SelectedExcelColumn = ImportColumnMappingItem.ConstantOption;
        Assert.True(item.IsConstant);

        item.UnlinkCommand.Execute(null);
        Assert.True(item.IsSkipped);
        Assert.Equal("Unmapped", item.MatchQuality);
    }

    [Fact]
    public async Task LoadSpreadsheetAutoMapPositionFilterAndImport_EndToEnd()
    {
        var xlsxPath = _temp.GetPath("users.xlsx");
        ExcelDataService.CreateXlsx(
            xlsxPath,
            "Users",
            ["id", "full_name", "email_address", "نام"],
            [
                ["1", "Alice", "alice@example.com", "آلیس"],
                ["2", "Bob", "bob@example.com", "باب"]
            ]);

        var vm = new ImportDataModalViewModel();
        vm.SetAvailableTables(["Users", "Orders"], "Users");
        vm.LoadTableColumnsCallback = _ => Task.FromResult(new List<(string, string, bool, bool)>
        {
            ("Id", "INT", true, true),
            ("Name", "NVARCHAR(100)", false, true),
            ("Email", "NVARCHAR(200)", false, false),
            ("UnusedCol", "TEXT", false, false)
        });

        await vm.LoadTargetTableSchemaAsync("Users");
        await vm.LoadSpreadsheetFileAsync(xlsxPath);

        Assert.True(vm.HasFileLoaded);
        Assert.Equal(2, vm.TotalExcelRowsCount);
        Assert.Equal(4, vm.TotalTableColumnsCount);

        vm.AutoMapColumnsCommand.Execute(null);
        Assert.True(vm.MappedColumnsCount >= 3);
        Assert.True(vm.IsAutoMapStrategy);

        vm.SetFilterCommand.Execute("Mapped");
        Assert.All(vm.FilteredColumnMappings, m => Assert.False(m.IsSkipped));

        vm.SetFilterCommand.Execute("Required");
        Assert.All(vm.FilteredColumnMappings, m => Assert.True(m.IsRequired));

        vm.SetFilterCommand.Execute("All");
        vm.DeselectAllColumnsCommand.Execute(null);
        Assert.Equal(0, vm.IncludedColumnsCount);

        vm.SelectRequiredColumnsCommand.Execute(null);
        Assert.Equal(2, vm.IncludedColumnsCount);

        vm.SelectAllColumnsCommand.Execute(null);
        Assert.Equal(4, vm.IncludedColumnsCount);

        vm.MapByPositionCommand.Execute(null);
        Assert.True(vm.IsPositionStrategy);
        Assert.Equal(4, vm.MappedColumnsCount);

        vm.SetTabCommand.Execute("ExcelPreview");
        Assert.True(vm.IsExcelPreviewTab);
        vm.SetTabCommand.Execute("ImportPreview");
        Assert.True(vm.IsImportPreviewTab);
        vm.SetViewModeCommand.Execute("List");
        Assert.True(vm.IsListView);
        vm.SetViewModeCommand.Execute("Canvas");
        Assert.True(vm.IsCanvasView);

        vm.ZoomInCommand.Execute(null);
        vm.ZoomOutCommand.Execute(null);
        vm.ResetZoomCommand.Execute(null);
        vm.FitToViewCommand.Execute(null);
        Assert.InRange(vm.ZoomLevel, 0.25, 2.5);

        // Overwrite validation without key column
        vm.SelectedImportMode = vm.ImportModes.First(m => m.Contains("Overwrite", StringComparison.OrdinalIgnoreCase));
        vm.SelectedKeyColumn = "";
        await vm.ExecuteImportCommand.ExecuteAsync(null);
        Assert.False(vm.IsSuccess);

        // Successful append import
        vm.SelectedImportMode = "Append (New Records)";
        int importedRowCount = 0;
        vm.PerformImportCallback = (_, _, rows, _, _, _, _, _) =>
        {
            importedRowCount = rows.Count;
            return Task.FromResult((true, $"Imported {rows.Count}", rows.Count));
        };

        await vm.ExecuteImportCommand.ExecuteAsync(null);
        Assert.True(vm.IsSuccess);
        Assert.Equal(2, importedRowCount);

        vm.ClearMappingsCommand.Execute(null);
        Assert.Equal(0, vm.MappedColumnsCount);
    }
}
