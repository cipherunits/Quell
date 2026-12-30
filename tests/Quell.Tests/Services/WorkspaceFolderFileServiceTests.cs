using System.IO;
using System.Text.Json;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

public class WorkspaceFolderFileServiceTests
{
    [Theory]
    [InlineData("Reports", true)]
    [InlineData("active_users_2026", true)]
    [InlineData("my query v1", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("CON", false)]
    [InlineData("nul", false)]
    [InlineData("COM1.sql", false)]
    [InlineData("bad:name", false)]
    [InlineData("trailing.", false)]
    public void ValidateFolderOrFileName_EnforcesRules(string input, bool expectedValid)
    {
        var (isValid, errorMessage) = WorkspaceFolderFileService.ValidateFolderOrFileName(input, "Name");
        Assert.Equal(expectedValid, isValid);
        if (!expectedValid)
        {
            Assert.False(string.IsNullOrWhiteSpace(errorMessage));
        }
    }

    [Fact]
    public void ExtensionAndSanitizationHelpers_WorkCorrectly()
    {
        Assert.Equal("users_report", WorkspaceFolderFileService.StripSqlExtension("users_report.sql"));
        Assert.Equal("users_report", WorkspaceFolderFileService.StripSqlExtension("users_report.SQL"));
        Assert.Equal("users_report", WorkspaceFolderFileService.StripSqlExtension("users_report"));
        Assert.Equal("users_report.sql", WorkspaceFolderFileService.EnsureSqlExtension("users_report"));
        Assert.Equal("users_report.sql", WorkspaceFolderFileService.EnsureSqlExtension("users_report.sql"));
        Assert.Equal("query.sql", WorkspaceFolderFileService.EnsureSqlExtension(""));

        Assert.Equal("a_b_c", WorkspaceFolderFileService.SanitizeFileSystemName("a/b\\c", "fallback"));
        Assert.Equal("_CON", WorkspaceFolderFileService.SanitizeFileSystemName("CON", "fallback"));
        Assert.Equal("fallback", WorkspaceFolderFileService.SanitizeFileSystemName("   ", "fallback"));

        Assert.Equal(string.Empty, WorkspaceFolderFileService.GetFolderDisplayName(""));
        Assert.Equal(string.Empty, WorkspaceFolderFileService.GetFolderDisplayName("   "));
        Assert.Equal("Reports", WorkspaceFolderFileService.GetFolderDisplayName(Path.Combine(Path.GetTempPath(), "Quell", "Reports")));
        Assert.Equal("Reports", WorkspaceFolderFileService.GetFolderDisplayName(Path.Combine(Path.GetTempPath(), "Quell", "Reports") + Path.DirectorySeparatorChar));
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        Assert.False(string.IsNullOrWhiteSpace(WorkspaceFolderFileService.GetFolderDisplayName(root)));
    }

    [Fact]
    public async Task QueryFileOperations_WriteReadRenameMoveAndDiscover()
    {
        using var temp = new TempDirectoryScope();
        string dirA = Path.Combine(temp.DirectoryPath, "FolderA");
        string dirB = Path.Combine(temp.DirectoryPath, "FolderB");

        var writeRes = await WorkspaceFolderFileService.WriteQueryFileAsync(dirA, "monthly_sales", "SELECT * FROM Sales;");
        Assert.True(writeRes.Success);
        Assert.True(File.Exists(writeRes.FilePath));
        Assert.EndsWith("monthly_sales.sql", writeRes.FilePath);

        string readBack = await WorkspaceFolderFileService.ReadQueryFileIfExistsAsync(writeRes.FilePath, "FALLBACK");
        Assert.Equal("SELECT * FROM Sales;", readBack);

        string missingFallback = await WorkspaceFolderFileService.ReadQueryFileIfExistsAsync(Path.Combine(dirA, "missing.sql"), "FALLBACK");
        Assert.Equal("FALLBACK", missingFallback);

        string renamedPath = WorkspaceFolderFileService.RenameQueryFile(writeRes.FilePath, "yearly_sales");
        Assert.EndsWith("yearly_sales.sql", renamedPath);
        Assert.True(File.Exists(renamedPath));
        Assert.False(File.Exists(writeRes.FilePath));

        string movedPath = await WorkspaceFolderFileService.MoveQueryFileAsync(renamedPath, dirB, "yearly_sales", "SELECT * FROM Sales;");
        Assert.Equal(Path.GetFullPath(Path.Combine(dirB, "yearly_sales.sql")), Path.GetFullPath(movedPath));
        Assert.True(File.Exists(movedPath));
        Assert.False(File.Exists(renamedPath));

        // Collision handling when moving another query with same title into dirB
        var writeDup = await WorkspaceFolderFileService.WriteQueryFileAsync(dirA, "yearly_sales", "SELECT 2;");
        string movedDupPath = await WorkspaceFolderFileService.MoveQueryFileAsync(writeDup.FilePath, dirB, "yearly_sales", "SELECT 2;");
        Assert.NotEqual(Path.GetFullPath(movedPath), Path.GetFullPath(movedDupPath));
        Assert.EndsWith("yearly_sales_2.sql", movedDupPath);

        var discovered = WorkspaceFolderFileService.DiscoverSqlFilesInDirectory(dirB);
        Assert.Equal(2, discovered.Count);
        Assert.Contains(discovered, d => d.Title == "yearly_sales" && d.SqlContent == "SELECT * FROM Sales;");
        Assert.Contains(discovered, d => d.Title == "yearly_sales_2" && d.SqlContent == "SELECT 2;");
    }

    [Fact]
    public async Task ConnectionDescriptorOperations_WriteMoveCleanup_AndNeverPersistPassword()
    {
        using var temp = new TempDirectoryScope();
        string dirA = Path.Combine(temp.DirectoryPath, "Prod");
        string dirB = Path.Combine(temp.DirectoryPath, "Staging");

        var conn = new ConnectionRecord
        {
            Id = 42,
            DatabaseType = DatabaseType.PostgreSQL,
            Server = "db.example.local",
            Port = 5432,
            DatabaseName = "AppDb",
            AuthType = "Password",
            Username = "admin",
            Password = "SUPER_SECRET_PASSWORD_123!",
            FolderName = "Prod"
        };

        var writeRes = await WorkspaceFolderFileService.WriteConnectionFileAsync(dirA, conn);
        Assert.True(writeRes.Success);
        Assert.True(File.Exists(writeRes.FilePath));
        Assert.EndsWith(WorkspaceFolderFileService.ConnectionDescriptorExtension, writeRes.FilePath);

        string json = await File.ReadAllTextAsync(writeRes.FilePath);
        Assert.DoesNotContain("SUPER_SECRET_PASSWORD_123!", json);

        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.TryGetProperty("Password", out _));
        Assert.False(doc.RootElement.TryGetProperty("password", out _));
        Assert.Equal("AppDb", doc.RootElement.GetProperty("DatabaseName").GetString());
        Assert.Equal("PostgreSQL", doc.RootElement.GetProperty("DatabaseType").GetString());

        // Move to dirB
        conn.FolderName = "Staging";
        string movedPath = await WorkspaceFolderFileService.MoveConnectionFileAsync(writeRes.FilePath, dirB, conn);
        Assert.True(File.Exists(movedPath));
        Assert.False(File.Exists(writeRes.FilePath));

        // Move out to root (empty target directory) deletes descriptor
        string clearedPath = await WorkspaceFolderFileService.MoveConnectionFileAsync(movedPath, string.Empty, conn);
        Assert.Equal(string.Empty, clearedPath);
        Assert.False(File.Exists(movedPath));
    }
}
