using Quell.Services.Terminal;

namespace Quell.Tests.Services.Terminal;

public class ShellDetectorServiceTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_shell");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void FindInPath_DirectExistingPath_ReturnsPath()
    {
        var file = _temp.WriteFile("custom_tool.exe", "stub");
        Assert.Equal(file, ShellDetectorService.FindInPath(file));
    }

    [Fact]
    public void FindInPath_NonExistentExecutable_ReturnsNull()
    {
        Assert.Null(ShellDetectorService.FindInPath($"definitely_missing_exe_{Guid.NewGuid():N}"));
    }

    [Fact]
    public async Task PreloadAndGetAvailableShells_ReturnsAtLeastOneProfileAndReportsProgress()
    {
        var svc = new ShellDetectorService();
        string? progress = null;

        await svc.PreloadShellsAsync(msg => progress = msg);

        Assert.True(svc.IsPreloaded);
        Assert.NotNull(progress);
        Assert.StartsWith("Found ", progress);

        var shells = svc.GetAvailableShells();
        Assert.NotEmpty(shells);

        var def = svc.GetDefaultShell();
        Assert.NotNull(def);
        Assert.False(string.IsNullOrWhiteSpace(def.ExecutablePath));

        var byId = svc.GetDefaultShell(shells[0].Id);
        Assert.Equal(shells[0].Id, byId.Id);

        var fallback = svc.GetDefaultShell("nonexistent_shell_id_xyz");
        Assert.NotNull(fallback);
    }
}
