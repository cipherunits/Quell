using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class DatabaseDiagramModalViewModelTests : IDisposable
{
    public DatabaseDiagramModalViewModelTests()
    {
        DiagramCacheService.Instance.ClearAll();
    }

    public void Dispose()
    {
        DiagramCacheService.Instance.ClearAll();
    }

    private static List<DiagramTableItem> BuildSchemaTables()
    {
        var roles = new DiagramTableItem
        {
            TableName = "Roles",
            Schema = "dbo",
            DatabaseType = DatabaseType.MSSQL
        };
        roles.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });
        roles.Columns.Add(new DiagramColumnItem { ColumnName = "Name", DataType = "VARCHAR(50)" });

        var users = new DiagramTableItem
        {
            TableName = "Users",
            Schema = "dbo",
            DatabaseType = DatabaseType.MSSQL
        };
        users.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });
        users.Columns.Add(new DiagramColumnItem { ColumnName = "RoleId", DataType = "INT", IsForeignKey = true, ReferencedTable = "Roles", ReferencedColumn = "Id" });
        users.OutgoingRelations.Add("Users.RoleId -> Roles.Id");

        var audit = new DiagramTableItem
        {
            TableName = "AuditLogs",
            Schema = "dbo",
            DatabaseType = DatabaseType.MSSQL
        };
        audit.Columns.Add(new DiagramColumnItem { ColumnName = "Message", DataType = "TEXT" });

        return [roles, users, audit];
    }

    [Fact]
    public void DiagramModels_CountsCloneAndProperties_WorkCorrectly()
    {
        var tables = BuildSchemaTables();
        var users = tables[1];

        Assert.Equal(1, users.PrimaryKeysCount);
        Assert.Equal(1, users.ForeignKeysCount);
        Assert.Equal(2, users.TotalColumnsCount);
        Assert.True(users.HasOutgoingRelations);

        var clone = users.Clone();
        clone.X = 999;
        Assert.NotEqual(clone.X, users.X);
        Assert.Equal(users.Columns.Count, clone.Columns.Count);
    }

    [Fact]
    public void LoadTables_BuildsRelationsRunsAutoLayoutAndFilters()
    {
        var vm = new DatabaseDiagramModalViewModel();
        var canvasUpdates = 0;
        vm.RequestCanvasUpdate += () => canvasUpdates++;

        vm.LoadTables(BuildSchemaTables(), "Test DB", DatabaseType.MSSQL, "diag_key_1");

        Assert.Equal(3, vm.TotalTablesCount);
        Assert.Equal(1, vm.TotalRelationsCount);
        Assert.Equal(2, vm.TablesWithRelationsCount);
        Assert.Equal(2, vm.TablesWithPkCount);
        Assert.True(canvasUpdates > 0);
        Assert.NotEqual(vm.AllTables[0].X, vm.AllTables[1].X);

        vm.SetFilterModeCommand.Execute("Relations");
        Assert.True(vm.IsFilterRelations);
        Assert.Equal(2, vm.FilteredTables.Count);

        vm.SetFilterModeCommand.Execute("PK");
        Assert.True(vm.IsFilterPk);
        Assert.Equal(2, vm.FilteredTables.Count);

        vm.SetFilterModeCommand.Execute("All");
        vm.SearchFilter = "Audit";
        Assert.True(vm.HasSearchFilter);
        Assert.Single(vm.FilteredTables);
        Assert.Equal("AuditLogs", vm.FilteredTables[0].TableName);

        vm.ClearSearchFilterCommand.Execute(null);
        Assert.Equal(3, vm.FilteredTables.Count);
    }

    [Fact]
    public void ZoomPanFitToView_ClampAndUpdateProperly()
    {
        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables(BuildSchemaTables(), "Zoom DB", DatabaseType.SQLite, "diag_zoom");

        vm.ResetZoomCommand.Execute(null);
        Assert.Equal(1.0, vm.ZoomLevel);

        for (var i = 0; i < 20; i++)
            vm.ZoomInCommand.Execute(null);
        Assert.InRange(vm.ZoomLevel, 0.25, 2.5);

        for (var i = 0; i < 30; i++)
            vm.ZoomOutCommand.Execute(null);
        Assert.InRange(vm.ZoomLevel, 0.25, 2.5);

        vm.FitToViewCommand.Execute(null);
        Assert.InRange(vm.ZoomLevel, 0.25, 1.25);

        vm.ResetViewCommand.Execute(null);
        Assert.Equal(1.0, vm.ZoomLevel);
    }

    [Fact]
    public async Task CacheCallbacksAndActions_WorkCorrectly()
    {
        var vm = new DatabaseDiagramModalViewModel();
        var key = "diag_cache_roundtrip";
        var tables = BuildSchemaTables();
        DiagramCacheService.Instance.Store(key, "Cached DB", DatabaseType.SQLite, tables);

        Assert.True(DiagramCacheService.Instance.TryGet(key, out var cached));
        vm.LoadFromCache(cached!.Tables, cached.DatabaseTitle, cached.DatabaseType, cached.DatabaseKey, cached.CachedAt);
        Assert.True(vm.IsLoadedFromCache);
        Assert.Equal("Cached DB", vm.DatabaseTitle);
        Assert.Equal(3, vm.TotalTablesCount);

        string? openedTable = null;
        string? ddlTable = null;
        vm.OpenTableDataCallback = t => { openedTable = t; return Task.CompletedTask; };
        vm.GenerateDdlCallback = t => ddlTable = t;

        await vm.ViewTableDataCommand.ExecuteAsync(vm.AllTables[0]);
        vm.GenerateDdlCommand.Execute(vm.AllTables[0]);
        Assert.Equal("dbo.Roles", openedTable);
        Assert.Equal("dbo.Roles", ddlTable);

        var refreshed = false;
        vm.RefreshDiagramCallbackWithFlag = force =>
        {
            refreshed = force;
            return Task.CompletedTask;
        };
        await vm.ClearCacheAndReloadCommand.ExecuteAsync(null);
        Assert.True(refreshed);
        Assert.False(DiagramCacheService.Instance.HasCache(key));

        vm.StatusMessage = "Done";
        vm.HasStatusMessage = true;
        Assert.True(vm.HasStatusMessage);
        vm.DismissStatusMessageCommand.Execute(null);
        Assert.False(vm.HasStatusMessage);

        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsOpen);
    }
}
