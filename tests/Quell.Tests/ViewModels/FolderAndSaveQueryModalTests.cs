using System.IO;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class FolderAndSaveQueryModalTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Fact]
    public async Task CreateFolderModal_LinksExistingDirectory_NeverCreatesDirectory_ImportsExistingSql_AndRejectsDuplicates()
    {
        await DatabaseStorageService.Instance.InitializeAsync();

        string parentDir = Path.Combine(_temp.DirectoryPath, "QueriesRoot");
        string folderName = $"Reports_{Guid.NewGuid():N}";
        string existingDir = Path.Combine(parentDir, folderName);
        string nonExistentDir = Path.Combine(parentDir, $"Missing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(existingDir);
        await File.WriteAllTextAsync(Path.Combine(existingDir, "preexisting.sql"), "SELECT 42 AS PreExisting;");

        var mainVm = new MainViewModel();
        mainVm.CreateFolderModal.Open(WorkspaceFolderKind.SavedQueries, parentDir);
        Assert.True(mainVm.CreateFolderModal.IsOpen);
        Assert.True(mainVm.CreateFolderModal.IsQueryFolder);
        Assert.Equal(string.Empty, mainVm.CreateFolderModal.SelectedDirectoryPath);

        // Non-existent path fails validation, keeps modal open, and NEVER creates the directory
        mainVm.CreateFolderModal.SelectedDirectoryPath = nonExistentDir;
        await mainVm.CreateFolderModal.ConfirmCommand.ExecuteAsync(null);
        Assert.True(mainVm.CreateFolderModal.IsOpen);
        Assert.True(mainVm.CreateFolderModal.HasValidationError);
        Assert.False(Directory.Exists(nonExistentDir));

        // Existing folder derives name from leaf directory, persists DirectoryPath, and imports existing .sql
        mainVm.CreateFolderModal.SelectedDirectoryPath = existingDir;
        mainVm.CreateFolderModal.ImportExistingSqlFiles = true;
        Assert.Equal(folderName, mainVm.CreateFolderModal.DerivedFolderName);

        await mainVm.CreateFolderModal.ConfirmCommand.ExecuteAsync(null);
        Assert.False(mainVm.CreateFolderModal.IsOpen);

        var folders = await DatabaseStorageService.Instance.GetSavedQueryFoldersAsync();
        var savedFolder = Assert.Single(folders, f => f.Name == folderName);
        Assert.Equal(Path.GetFullPath(existingDir), Path.GetFullPath(savedFolder.DirectoryPath));

        var queries = await DatabaseStorageService.Instance.GetSavedQueriesAsync();
        var imported = Assert.Single(queries, q => q.FolderName == folderName && q.Title == "preexisting");
        Assert.Equal("SELECT 42 AS PreExisting;", imported.QueryText);
        Assert.Equal(Path.GetFullPath(Path.Combine(existingDir, "preexisting.sql")), Path.GetFullPath(imported.FilePath));

        // Linking the same existing folder twice is rejected
        mainVm.CreateFolderModal.Open(WorkspaceFolderKind.SavedQueries, parentDir);
        mainVm.CreateFolderModal.SelectedDirectoryPath = existingDir;
        await mainVm.CreateFolderModal.ConfirmCommand.ExecuteAsync(null);
        Assert.True(mainVm.CreateFolderModal.IsOpen);
        Assert.True(mainVm.CreateFolderModal.HasValidationError);

        // Cleanup
        await DatabaseStorageService.Instance.DeleteSavedQueryAsync(imported.Id);
        await DatabaseStorageService.Instance.DeleteSavedQueryFolderAsync(folderName);
    }

    [Fact]
    public async Task MainViewModel_SaveQueryCommand_OpensModal_AndWritesFileAndUpdatesTab()
    {
        await DatabaseStorageService.Instance.InitializeAsync();

        string folderDir = Path.Combine(_temp.DirectoryPath, "SavedSql");
        string folderName = $"Analytics_{Guid.NewGuid():N}";
        Directory.CreateDirectory(folderDir);
        await DatabaseStorageService.Instance.SaveQueryFolderAsync(folderName, folderDir);

        var mainVm = new MainViewModel();
        mainVm.Editor.SelectedTab!.Title = "Query 1.sql";
        mainVm.Editor.SelectedTab.Text = "SELECT * FROM Users WHERE Active = 1;";

        await mainVm.SaveQueryCommand.ExecuteAsync(null);
        Assert.True(mainVm.SaveQueryModal.IsOpen);
        Assert.Equal("Query 1", mainVm.SaveQueryModal.FileName);

        // Switching folder automatically updates DirectoryPath
        var targetOption = mainVm.SaveQueryModal.AvailableFolders.Single(o => o.FolderName == folderName);
        mainVm.SaveQueryModal.SelectedFolderOption = targetOption;
        Assert.Equal(folderDir, mainVm.SaveQueryModal.DirectoryPath);

        // Invalid filename stays open with validation message
        mainVm.SaveQueryModal.FileName = "CON";
        await mainVm.SaveQueryModal.ConfirmCommand.ExecuteAsync(null);
        Assert.True(mainVm.SaveQueryModal.IsOpen);
        Assert.True(mainVm.SaveQueryModal.HasValidationError);

        // Valid save writes .sql file, persists metadata, updates editor tab, and logs history
        mainVm.SaveQueryModal.FileName = "active_users_query";
        mainVm.SaveQueryModal.IsPinned = true;
        await mainVm.SaveQueryModal.ConfirmCommand.ExecuteAsync(null);
        Assert.False(mainVm.SaveQueryModal.IsOpen);

        string expectedFile = Path.Combine(folderDir, "active_users_query.sql");
        Assert.True(File.Exists(expectedFile));
        Assert.Equal("SELECT * FROM Users WHERE Active = 1;", await File.ReadAllTextAsync(expectedFile));

        Assert.Equal("active_users_query.sql", mainVm.Editor.SelectedTab.Title);
        Assert.Equal(Path.GetFullPath(expectedFile), Path.GetFullPath(mainVm.Editor.SelectedTab.FilePath));
        Assert.Equal(folderName, mainVm.Editor.SelectedTab.FolderName);
        Assert.NotNull(mainVm.Editor.SelectedTab.SavedQueryId);

        var saved = (await DatabaseStorageService.Instance.GetSavedQueriesAsync())
            .Single(q => q.Id == mainVm.Editor.SelectedTab.SavedQueryId);
        Assert.Equal("active_users_query", saved.Title);
        Assert.Equal(folderName, saved.FolderName);
        Assert.True(saved.IsPinned);
        Assert.Equal(Path.GetFullPath(expectedFile), Path.GetFullPath(saved.FilePath));

        // Cleanup
        await DatabaseStorageService.Instance.DeleteSavedQueryAsync(saved.Id);
        await DatabaseStorageService.Instance.DeleteSavedQueryFolderAsync(folderName);
    }

    [Fact]
    public async Task Sidebar_RenameAndMoveQuery_AndMoveConnection_SyncFilesOnDisk()
    {
        await DatabaseStorageService.Instance.InitializeAsync();

        string sourceQueryDir = Path.Combine(_temp.DirectoryPath, "QSrc");
        string targetQueryDir = Path.Combine(_temp.DirectoryPath, "QDst");
        string connFolderDir = Path.Combine(_temp.DirectoryPath, "ConnProd");
        Directory.CreateDirectory(sourceQueryDir);
        Directory.CreateDirectory(targetQueryDir);
        Directory.CreateDirectory(connFolderDir);

        string targetQueryFolder = $"QDst_{Guid.NewGuid():N}";
        string connFolderName = $"ConnProd_{Guid.NewGuid():N}";
        await DatabaseStorageService.Instance.SaveQueryFolderAsync(targetQueryFolder, targetQueryDir);
        await DatabaseStorageService.Instance.CreateConnectionFolderAsync(connFolderName, connFolderDir);

        var writeRes = await WorkspaceFolderFileService.WriteQueryFileAsync(sourceQueryDir, "orig_query", "SELECT 1;");
        int qId = await DatabaseStorageService.Instance.SaveOrUpdateSavedQueryAsync(new SavedQueryRecord
        {
            Title = "orig_query",
            QueryText = "SELECT 1;",
            FolderName = string.Empty,
            FilePath = writeRes.FilePath,
            IsPinned = false
        });

        var sidebar = new SidebarViewModel();
        await sidebar.RefreshSavedQueriesAsync();

        var item = sidebar.UnfiledSavedQueries.Single(q => q.Id == qId);
        item.EditingTitle = "renamed_query";
        await sidebar.CommitRenameSavedQueryAsync(item);

        string renamedFile = Path.Combine(sourceQueryDir, "renamed_query.sql");
        Assert.True(File.Exists(renamedFile));
        Assert.False(File.Exists(writeRes.FilePath));

        await sidebar.MoveSavedQueryToFolderAsync(qId, targetQueryFolder);
        string movedFile = Path.Combine(targetQueryDir, "renamed_query.sql");
        Assert.True(File.Exists(movedFile));
        Assert.False(File.Exists(renamedFile));

        // Cleanup query & folder
        await DatabaseStorageService.Instance.DeleteSavedQueryAsync(qId);
        await DatabaseStorageService.Instance.DeleteSavedQueryFolderAsync(targetQueryFolder);

        // Verify connection folder descriptor creation (without Password)
        int connId = await DatabaseStorageService.Instance.SaveConnectionAsync(
            "srv-prod.local", 1433, "SalesDb", "SQL Server Authentication", "sa", DatabaseType.MSSQL, "TopSecret!");
        try
        {
            var connRec = await DatabaseStorageService.Instance.GetConnectionByIdAsync(connId);
            Assert.NotNull(connRec);
            connRec.FolderName = connFolderName;
            string descriptorPath = await WorkspaceFolderFileService.MoveConnectionFileAsync(
                connRec.ConfigFilePath, connFolderDir, connRec);
            Assert.True(File.Exists(descriptorPath));
            string json = await File.ReadAllTextAsync(descriptorPath);
            Assert.DoesNotContain("TopSecret!", json);
            await DatabaseStorageService.Instance.UpdateConnectionConfigFilePathAsync(connId, descriptorPath);

            var reloaded = await DatabaseStorageService.Instance.GetConnectionByIdAsync(connId);
            Assert.Equal(Path.GetFullPath(descriptorPath), Path.GetFullPath(reloaded!.ConfigFilePath));
        }
        finally
        {
            await DatabaseStorageService.Instance.DeleteConnectionAsync(connId);
            await DatabaseStorageService.Instance.DeleteConnectionFolderAsync(connFolderName);
        }
    }
}
