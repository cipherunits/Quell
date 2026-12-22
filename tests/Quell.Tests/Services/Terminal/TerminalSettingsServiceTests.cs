using Quell.Models;
using Quell.Services;
using Quell.Services.Terminal;

namespace Quell.Tests.Services.Terminal;

[Collection("GlobalState")]
public class TerminalSettingsServiceTests
{
    [Fact]
    public async Task SaveAndLoadSettingsAsync_RoundTripsThroughSqliteAndRaisesEvent()
    {
        await DatabaseStorageService.Instance.InitializeAsync();
        var svc = new TerminalSettingsService();
        TerminalSettingsModel? raised = null;
        svc.SettingsChanged += (_, m) => raised = m;

        var original = await svc.LoadSettingsAsync();
        try
        {
            var custom = new TerminalSettingsModel
            {
                DefaultShellId = "pwsh",
                FontFamily = "JetBrains Mono",
                FontSize = 15.5,
                CursorStyle = "Bar",
                CursorBlink = false,
                MaxScrollback = 10000,
                PsqlPath = @"C:\tools\psql.exe",
                MySqlPath = @"C:\tools\mysql.exe",
                SqlitePath = @"C:\tools\sqlite3.exe",
                SqlCmdPath = @"C:\tools\sqlcmd.exe"
            };

            await svc.SaveSettingsAsync(custom);
            Assert.Same(custom, raised);

            var loaded = await svc.LoadSettingsAsync();
            Assert.Equal("pwsh", loaded.DefaultShellId);
            Assert.Equal("JetBrains Mono", loaded.FontFamily);
            Assert.Equal(15.5, loaded.FontSize);
            Assert.Equal("Bar", loaded.CursorStyle);
            Assert.False(loaded.CursorBlink);
            Assert.Equal(10000, loaded.MaxScrollback);
            Assert.Equal(@"C:\tools\psql.exe", loaded.PsqlPath);
            Assert.Equal(@"C:\tools\mysql.exe", loaded.MySqlPath);
            Assert.Equal(@"C:\tools\sqlite3.exe", loaded.SqlitePath);
            Assert.Equal(@"C:\tools\sqlcmd.exe", loaded.SqlCmdPath);
        }
        finally
        {
            await svc.SaveSettingsAsync(original);
        }
    }
}
