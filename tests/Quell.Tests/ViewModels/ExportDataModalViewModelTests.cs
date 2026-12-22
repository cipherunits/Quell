using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class ExportDataModalViewModelTests
{
    [Fact]
    public void SetAvailableTables_AndOpenClose_ManageState()
    {
        var vm = new ExportDataModalViewModel();

        vm.SetAvailableTables(["Users", "Orders"], "Orders");
        Assert.Equal(["Users", "Orders"], vm.AvailableTables);
        Assert.Equal("Orders", vm.SelectedTable);
        Assert.True(vm.IsTableSourceSelected);

        vm.OpenCommand.Execute(null);
        Assert.True(vm.IsOpen);
        Assert.False(vm.HasStatusMessage);

        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }

    [Theory]
    [InlineData("Excel Spreadsheet (*.xlsx)", ".xlsx")]
    [InlineData("CSV (Comma Separated) (*.csv)", ".csv")]
    [InlineData("JSON Document (*.json)", ".json")]
    [InlineData("SQL Insert Script (*.sql)", ".sql")]
    [InlineData("TSV (Tab Separated) (*.tsv)", ".tsv")]
    [InlineData("HTML Table (*.html)", ".html")]
    public void UpdateSuggestedFilePath_UsesMatchingExtension(string format, string expectedExt)
    {
        var vm = new ExportDataModalViewModel();
        vm.SetAvailableTables(["Users"], "Users");

        vm.SelectedFormat = format;
        Assert.EndsWith(expectedExt, vm.FilePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportAsync_ValidatesMissingPathAndMissingTable()
    {
        var vm = new ExportDataModalViewModel();
        vm.SetAvailableTables(["Users"], "");
        vm.FilePath = "";

        await vm.ExportCommand.ExecuteAsync(null);
        Assert.True(vm.HasStatusMessage);
        Assert.False(vm.IsSuccess);

        vm.FilePath = @"C:\temp\out.csv";
        vm.ExportSource = "Specific Database Table";
        vm.SelectedTable = "";
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.True(vm.HasStatusMessage);
        Assert.False(vm.IsSuccess);
    }

    [Fact]
    public async Task ExportAsync_InvokesCallbackAndHandlesSuccessAndFailure()
    {
        var vm = new ExportDataModalViewModel();
        vm.SetAvailableTables(["Users"], "Users");
        vm.FilePath = @"C:\temp\users.csv";
        vm.SelectedFormat = "CSV (Comma Separated) (*.csv)";
        vm.IncludeHeaders = false;

        (string Source, string Table, bool Headers, string Path)? captured = null;
        vm.PerformExportCallback = (s, t, h, p) =>
        {
            captured = (s, t, h, p);
            return Task.FromResult((true, "Exported 5 rows", 5));
        };

        vm.OpenCommand.Execute(null);
        await vm.ExportCommand.ExecuteAsync(null);

        Assert.NotNull(captured);
        Assert.Equal("Specific Database Table", captured!.Value.Source);
        Assert.Equal("Users", captured.Value.Table);
        Assert.False(captured.Value.Headers);
        Assert.Equal(@"C:\temp\Users.csv", captured.Value.Path);
        Assert.True(vm.IsSuccess);
        Assert.False(vm.IsOpen);

        vm.PerformExportCallback = (_, _, _, _) => Task.FromResult((false, "Disk full", 0));
        vm.OpenCommand.Execute(null);
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.False(vm.IsSuccess);
        Assert.Contains("Disk full", vm.StatusMessage);
        Assert.True(vm.IsOpen);
    }
}
