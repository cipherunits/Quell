using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class SidebarModelsAndTreeNodesTests
{
    [Fact]
    public void SavedQueryItemAndFolderViewModels_ManageStateAndCounts()
    {
        var rec = new SavedQueryRecord { Id = 10, Title = "Sales", QueryText = "SELECT * FROM Sales;", FolderName = "BI", IsPinned = true };
        var item = new SavedQueryItemViewModel(rec);

        Assert.Equal(10, item.Id);
        Assert.Equal("Sales", item.Title);
        Assert.True(item.IsPinned);

        var folder = new SavedQueryFolderViewModel("BI", isExpanded: true);
        folder.Items.Add(item);
        folder.NotifyCountChanged();
        Assert.Equal(1, folder.Count);
        Assert.Equal("1", folder.CountText);

        folder.ToggleExpandCommand.Execute(null);
        Assert.False(folder.IsExpanded);
    }

    [Fact]
    public void HistoryEntryViewModel_CategorizesTodayYesterdayEarlierAndStatuses()
    {
        var today = new HistoryEntryViewModel(new QueryHistoryRecord
        {
            Id = 1,
            QueryText = "SELECT 1",
            ExecutedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            RowCount = 5,
            Status = "Success"
        });
        Assert.Equal("TODAY", today.DateGroup);
        Assert.True(today.IsSuccess);
        Assert.True(today.HasRowCount);

        var yesterday = new HistoryEntryViewModel(new QueryHistoryRecord
        {
            Id = 2,
            QueryText = "SELECT 2",
            ExecutedAt = DateTime.Today.AddDays(-1).AddHours(12).ToString("yyyy-MM-dd HH:mm:ss"),
            Status = "Error"
        });
        Assert.Equal("YESTERDAY", yesterday.DateGroup);
        Assert.True(yesterday.IsFailed);

        var earlier = new HistoryEntryViewModel(new QueryHistoryRecord
        {
            Id = 3,
            QueryText = "SELECT 3",
            ExecutedAt = DateTime.Today.AddDays(-5).ToString("yyyy-MM-dd HH:mm:ss"),
            Status = "Saved"
        });
        Assert.Equal("EARLIER", earlier.DateGroup);
        Assert.True(earlier.IsSaved);

        var group = new HistoryDateGroupViewModel("TODAY");
        group.Items.Add(today);
        Assert.Equal("TODAY", group.GroupTitle);
        Assert.Single(group.Items);
    }

    [Fact]
    public async Task ConnectionFolderAndDatabaseConnectionTreeNodes_LoadFilterAndInvokeCallbacks()
    {
        var folderDeleted = false;
        var folder = new ConnectionFolderTreeNode("Staging")
        {
            DeleteFolderAction = _ =>
            {
                folderDeleted = true;
                return Task.CompletedTask;
            }
        };
        folder.RefreshCount();
        Assert.Equal("0", folder.CountText);
        await folder.DeleteFolderCommand.ExecuteAsync(null);
        Assert.True(folderDeleted);

        var record = new ConnectionRecord
        {
            Id = 7,
            Server = "srv.local",
            Port = 5432,
            DatabaseName = "appdb",
            DatabaseType = DatabaseType.PostgreSQL
        };
        var dbNode = new DatabaseConnectionTreeNode(record);

        var tables = new List<TableMetadata>
        {
            new() { SchemaName = "public", TableName = "users", TableType = "TABLE", RowCount = 120 },
            new() { SchemaName = "public", TableName = "orders", TableType = "TABLE", RowCount = 45 },
            new() { SchemaName = "public", TableName = "active_users", TableType = "VIEW" }
        };
        var routines = new List<TableMetadata>
        {
            new() { SchemaName = "public", TableName = "calc_total", TableType = "FUNCTION" }
        };

        dbNode.LoadTables(tables);
        dbNode.LoadRoutines(routines);
        Assert.Equal(3, dbNode.AllTableNodes.Count);
        Assert.Single(dbNode.AllRoutineNodes);

        Assert.NotNull(dbNode.TablesFolder);
        dbNode.FilterObjects("user", "Tables");
        Assert.Single(dbNode.TablesFolder!.Children);

        dbNode.FilterObjects("", "Views");
        Assert.Single(dbNode.TablesFolder.Children);

        dbNode.FilterObjects("calc", "Procs");
        Assert.Single(dbNode.TablesFolder.Children);

        var connected = false;
        var edited = false;
        var usersManaged = false;
        dbNode.ConnectAction = _ => { connected = true; return Task.CompletedTask; };
        dbNode.EditAction = _ => edited = true;
        dbNode.ManageUsersAction = _ => { usersManaged = true; return Task.CompletedTask; };

        await dbNode.ConnectCommand.ExecuteAsync(null);
        dbNode.EditCommand.Execute(null);
        await dbNode.ManageUsersCommand.ExecuteAsync(null);
        Assert.True(connected);
        Assert.True(edited);
        Assert.True(usersManaged);

        // PopulateMetadata on TableTreeNode
        var usersNode = dbNode.AllTableNodes.Single(t => t.TableName == "users");
        var detail = new TableSchemaDetail(
            "public",
            "users",
            "TABLE",
            DatabaseType.PostgreSQL,
            [new ColumnMetadata { Ordinal = 1, Name = "id", DataType = "INT", IsPrimaryKey = true, IsNullable = false }],
            ["id"],
            [],
            [new IndexMetadata { Name = "pk_users", IsPrimaryKey = true, IsUnique = true, Columns = ["id"] }]);

        usersNode.PopulateMetadata(detail);
        Assert.True(usersNode.HasLoadedMetadata);
        Assert.NotEmpty(usersNode.Children);

        usersNode.ResetMetadata();
        Assert.False(usersNode.HasLoadedMetadata);

        var placeholder = new PlaceholderTreeNode();
        Assert.Equal("Loading...", placeholder.Title);

        var metaItem = new TableMetadataItemNode("id", "INT", "PK", "#2563EB", "Column");
        Assert.True(metaItem.HasBadge);
        Assert.True(metaItem.HasSubtitle);

        dbNode.ClearTables();
        Assert.Empty(dbNode.AllTableNodes);
        Assert.Equal(0, dbNode.TableCount);
    }
}
