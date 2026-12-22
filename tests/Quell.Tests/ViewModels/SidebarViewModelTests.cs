using Quell.Services;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class SidebarViewModelTests
{
    [Fact]
    public void TabsPinDockCollapseAndSearchClear_WorkCorrectly()
    {
        var vm = new SidebarViewModel();

        Assert.True(vm.IsVisible);
        Assert.Equal("Explorer", vm.SelectedTab);
        Assert.False(vm.IsPinned);

        vm.TogglePinCommand.Execute(null);
        Assert.True(vm.IsPinned);

        vm.CollapseDockCommand.Execute(null);
        Assert.False(vm.IsDockExpanded);

        vm.ToggleDatabasesTabCommand.Execute(null);
        Assert.True(vm.IsDatabasesTab);

        vm.ToggleSavedQueriesTabCommand.Execute(null);
        Assert.True(vm.IsSavedQueriesTab);

        vm.ToggleHistoryTabCommand.Execute(null);
        Assert.True(vm.IsHistoryTab);

        vm.ToggleExplorerTabCommand.Execute(null);
        Assert.True(vm.IsExplorerTab);

        vm.TableSearchFilter = "Users";
        vm.ClearSearchFilterCommand.Execute(null);
        Assert.Equal(string.Empty, vm.TableSearchFilter);

        vm.SavedQuerySearchFilter = "Monthly";
        vm.ClearSavedQuerySearchFilterCommand.Execute(null);
        Assert.Equal(string.Empty, vm.SavedQuerySearchFilter);

        vm.HistorySearchFilter = "SELECT";
        vm.ClearHistorySearchFilterCommand.Execute(null);
        Assert.Equal(string.Empty, vm.HistorySearchFilter);
    }

    [Fact]
    public async Task SavedQueriesAndHistory_PersistAndFilterAgainstSqlite()
    {
        await DatabaseStorageService.Instance.InitializeAsync();
        var vm = new SidebarViewModel();

        var folderName = $"TestFolder_{Guid.NewGuid():N}";
        vm.BeginCreateFolderCommand.Execute(null);
        Assert.True(vm.IsCreatingFolder);
        vm.NewFolderName = folderName;
        await vm.ConfirmCreateFolderCommand.ExecuteAsync(null);
        Assert.False(vm.IsCreatingFolder);
        Assert.Contains(vm.SavedQueryFolders, f => f.Name == folderName);

        vm.BeginCreateSavedQueryCommand.Execute(null);
        vm.NewSavedQueryTitle = "Unit Test Query";
        vm.NewSavedQueryFolder = folderName;
        vm.GetCurrentEditorQuery = () => "SELECT 123 AS Answer;";
        await vm.ConfirmCreateSavedQueryCommand.ExecuteAsync(null);

        var created = vm.SavedQueryFolders.Single(f => f.Name == folderName).Items.Single(i => i.Title == "Unit Test Query");
        await vm.TogglePinSavedQueryCommand.ExecuteAsync(created);
        Assert.Contains(vm.PinnedSavedQueries, p => p.Id == created.Id);

        // Quick save
        string? ranSql = null;
        vm.ExecuteQueryInEditor = sql => { ranSql = sql; return Task.CompletedTask; };
        await vm.RunSavedQueryCommand.ExecuteAsync(created);
        Assert.Equal("SELECT 123 AS Answer;", ranSql);

        // Rename & delete cleanup (re-fetch after reload)
        vm.StartRenameSavedQueryCommand.Execute(created);
        created.EditingTitle = "Renamed Unit Query";
        await vm.CommitRenameSavedQueryCommand.ExecuteAsync(created);
        var renamed = vm.SavedQueryFolders.Single(f => f.Name == folderName).Items.Single(i => i.Id == created.Id);
        Assert.Equal("Renamed Unit Query", renamed.Title);

        await vm.DeleteSavedQueryItemCommand.ExecuteAsync(renamed);
        await vm.DeleteSavedQueryFolderCommand.ExecuteAsync(vm.SavedQueryFolders.Single(f => f.Name == folderName));

        // History filter & refresh
        await DatabaseStorageService.Instance.SaveQueryHistoryAsync("SELECT 'ok';", "3 ms", 1, "Success", "TestDb");
        await DatabaseStorageService.Instance.SaveQueryHistoryAsync("SELECT * FROM bad;", "1 ms", 0, "Error", "TestDb");
        await vm.RefreshHistoryAsync();

        vm.SelectHistoryFilterCommand.Execute("Failed");
        Assert.True(vm.IsHistoryFailedFilter);
        Assert.All(vm.GroupedHistoryItems.SelectMany(g => g.Items), e => Assert.True(e.IsFailed));

        vm.SelectHistoryFilterCommand.Execute("ThisDB");
        Assert.True(vm.IsHistoryThisDbFilter);

        vm.SelectHistoryFilterCommand.Execute("All");
        Assert.True(vm.IsHistoryAllFilter);
        Assert.NotEmpty(vm.GroupedHistoryItems);
    }

    [Fact]
    public async Task ConnectionFolderCreationAndOpenConnectDialog_WorkCorrectly()
    {
        await DatabaseStorageService.Instance.InitializeAsync();
        var vm = new SidebarViewModel();

        var opened = false;
        vm.OpenConnectModal = () => opened = true;
        vm.OpenConnectDialogCommand.Execute(null);
        Assert.True(opened);

        var name = $"ConnGrp_{Guid.NewGuid():N}";
        vm.BeginCreateConnectionFolderCommand.Execute(null);
        Assert.True(vm.IsCreatingConnectionFolder);
        vm.NewConnectionFolderName = name;
        vm.CancelCreateConnectionFolderCommand.Execute(null);
        Assert.False(vm.IsCreatingConnectionFolder);
        Assert.Equal(string.Empty, vm.NewConnectionFolderName);

        // Persist and clean up directly without RefreshAsync (which invokes Dispatcher.UIThread synchronously).
        await DatabaseStorageService.Instance.CreateConnectionFolderAsync(name);
        Assert.Contains(await DatabaseStorageService.Instance.GetConnectionFoldersAsync(), f => f.Name == name);
        await DatabaseStorageService.Instance.DeleteConnectionFolderAsync(name);
        Assert.DoesNotContain(await DatabaseStorageService.Instance.GetConnectionFoldersAsync(), f => f.Name == name);
    }
}
