using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace Quell.Tests;

internal static class TestModuleInitializer
{
    private static readonly string ProcessTempDir =
        Path.Combine(Path.GetTempPath(), $"quell_test_process_{Guid.NewGuid():N}");

    [ModuleInitializer]
    internal static void Initialize()
    {
        Directory.CreateDirectory(ProcessTempDir);
        var defaultTestDb = Path.Combine(ProcessTempDir, "quell_test_host.db");

        // Ensure DatabaseStorageService.Instance never touches the user's real AppData database.
        Environment.SetEnvironmentVariable("QUELL_DB_PATH", defaultTestDb);
        Environment.SetEnvironmentVariable("FDB_STUDIO_DB_PATH", null);

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(ProcessTempDir))
                    Directory.Delete(ProcessTempDir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup on process exit.
            }
        };
    }
}
