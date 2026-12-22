using System.Text;
using Avalonia.Platform.Storage;
using Moq;
using Quell.Services;

namespace Quell.Tests.Services;

public class StorageFileResolverTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_storage_resolver");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task ResolveReadableFilePathAsync_ExistingLocalFile_ReturnsLocalPath()
    {
        var localPath = _temp.WriteFile("input.csv", "a,b\n1,2");
        var mockFile = new Mock<IStorageFile>();
        mockFile.Setup(f => f.Path).Returns(new Uri(localPath));
        mockFile.Setup(f => f.Name).Returns("input.csv");

        var resolved = await StorageFileResolver.ResolveReadableFilePathAsync(mockFile.Object, "TestCache");

        Assert.Equal(localPath, resolved);
        mockFile.Verify(f => f.OpenReadAsync(), Times.Never);
    }

    [Fact]
    public async Task ResolveReadableFilePathAsync_NonLocalStream_CopiesToCacheFolder()
    {
        var content = "Id,Name\n1,Alice";
        var bytes = Encoding.UTF8.GetBytes(content);
        var fileName = $"stream_{Guid.NewGuid():N}.csv";

        var mockFile = new Mock<IStorageFile>();
        mockFile.Setup(f => f.Path).Returns(new Uri($"content://example.provider/{fileName}"));
        mockFile.Setup(f => f.Name).Returns(fileName);
        mockFile.Setup(f => f.OpenReadAsync()).ReturnsAsync(() => new MemoryStream(bytes));

        var resolved = await StorageFileResolver.ResolveReadableFilePathAsync(mockFile.Object, "QuellUnitTestCache");
        try
        {
            Assert.True(File.Exists(resolved));
            Assert.Equal(content, File.ReadAllText(resolved));
            Assert.EndsWith(fileName, resolved, StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(resolved))
                File.Delete(resolved);
        }
    }

    [Fact]
    public void ResolveWritableFilePath_WithLocalPath_ReturnsLocalPath()
    {
        var targetPath = _temp.GetPath("export.xlsx");
        var mockFile = new Mock<IStorageFile>();
        mockFile.Setup(f => f.Path).Returns(new Uri(targetPath));
        mockFile.Setup(f => f.Name).Returns("export.xlsx");

        var resolved = StorageFileResolver.ResolveWritableFilePath(mockFile.Object, "fallback.xlsx");

        Assert.Equal(targetPath, resolved);
    }

    [Fact]
    public void ResolveWritableFilePath_WithoutLocalPath_ReturnsFallbackUnderExportsFolder()
    {
        var mockFile = new Mock<IStorageFile>();
        mockFile.Setup(f => f.Path).Returns(new Uri("content://example.provider/save_target"));
        mockFile.Setup(f => f.Name).Returns("custom_export.csv");

        var resolved = StorageFileResolver.ResolveWritableFilePath(mockFile.Object, "fallback.csv");

        Assert.EndsWith("custom_export.csv", resolved, StringComparison.Ordinal);
        Assert.Contains("Exports", resolved, StringComparison.Ordinal);
    }
}
