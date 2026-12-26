using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Quell.Services;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Quell.Tests.QuellTestFramework", "Quell.Tests")]

namespace Quell.Tests;

/// <summary>
/// Initializes Avalonia's single STA UI dispatcher thread cleanly at xUnit framework startup
/// (outside CLR ModuleInitializer loader lock) and shuts it down cleanly on test runner exit.
/// </summary>
public sealed class QuellTestFramework : XunitTestFramework
{
    public QuellTestFramework(IMessageSink messageSink) : base(messageSink)
    {
        Components.AvaloniaUiTestHost.EnsureInitialized();
    }

    public new void Dispose()
    {
        Components.AvaloniaUiTestHost.Shutdown();
        base.Dispose();
    }
}

[CollectionDefinition("GlobalState", DisableParallelization = true)]
public sealed class GlobalStateCollectionDefinition
{
}

/// <summary>
/// Provides an isolated temporary directory and SQLite database path per test class/instance.
/// </summary>
public sealed class TempDirectoryScope : IDisposable
{
    public string DirectoryPath { get; }

    public TempDirectoryScope(string? prefix = null)
    {
        var name = string.IsNullOrWhiteSpace(prefix) ? "quell_test" : prefix;
        DirectoryPath = Path.Combine(Path.GetTempPath(), $"{name}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(DirectoryPath);
    }

    public string GetPath(string fileName) => Path.Combine(DirectoryPath, fileName);

    public string WriteFile(string fileName, string content)
    {
        var path = GetPath(fileName);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(DirectoryPath))
                Directory.Delete(DirectoryPath, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup on Windows when handles unwind asynchronously.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }
}

/// <summary>
/// Temporarily overrides QUELL_DB_PATH so tests can construct isolated DatabaseStorageService instances.
/// Always use inside [Collection("GlobalState")].
/// </summary>
public sealed class EnvDbPathScope : IDisposable
{
    private readonly string? _previousQuellPath;
    private readonly string? _previousLegacyPath;

    public TempDirectoryScope TempDir { get; }
    public string DbPath { get; }

    public EnvDbPathScope(string fileName = "test_quell.db")
    {
        _previousQuellPath = Environment.GetEnvironmentVariable("QUELL_DB_PATH");
        _previousLegacyPath = Environment.GetEnvironmentVariable("FDB_STUDIO_DB_PATH");
        TempDir = new TempDirectoryScope("quell_db");
        DbPath = TempDir.GetPath(fileName);
        Environment.SetEnvironmentVariable("QUELL_DB_PATH", DbPath);
        Environment.SetEnvironmentVariable("FDB_STUDIO_DB_PATH", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("QUELL_DB_PATH", _previousQuellPath);
        Environment.SetEnvironmentVariable("FDB_STUDIO_DB_PATH", _previousLegacyPath);
        TempDir.Dispose();
    }
}

/// <summary>
/// Helper to point DatabaseStorageService.Instance's underlying database file cleanly only once or
/// construct fresh DatabaseStorageService instances pointing at isolated temp files.
/// </summary>
public static class TestDatabaseFactory
{
    public static async Task<(DatabaseStorageService Service, EnvDbPathScope Scope)> CreateIsolatedStorageAsync()
    {
        // Lock the process-wide singleton onto the process temp DB before overriding QUELL_DB_PATH.
        _ = DatabaseStorageService.Instance;
        var scope = new EnvDbPathScope();
        var service = new DatabaseStorageService();
        await service.InitializeAsync();
        return (service, scope);
    }

    public static void CreateSampleRelationalSqliteDb(string dbPath)
    {
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE Roles (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE,
                Description TEXT DEFAULT 'Member'
            );

            CREATE TABLE Users (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Username TEXT NOT NULL UNIQUE,
                Email TEXT,
                Age INTEGER DEFAULT 18,
                Score REAL,
                RoleId INTEGER NOT NULL,
                FOREIGN KEY (RoleId) REFERENCES Roles(Id)
            );

            CREATE INDEX IX_Users_Email ON Users(Email);

            CREATE TABLE OrderItems (
                OrderId INTEGER NOT NULL,
                LineNo INTEGER NOT NULL,
                ProductName TEXT NOT NULL,
                Qty INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (OrderId, LineNo)
            );

            CREATE UNIQUE INDEX UX_OrderItems_Order_Product ON OrderItems(OrderId, ProductName);

            CREATE VIEW ActiveUsersView AS
                SELECT Id, Username, Email FROM Users WHERE Email IS NOT NULL;

            INSERT INTO Roles (Name, Description) VALUES ('Admin', 'Administrator'), ('User', 'Standard User');
            INSERT INTO Users (Username, Email, Age, Score, RoleId) VALUES
                ('alice', 'alice@example.com', 30, 9.5, 1),
                ('bob', NULL, 25, NULL, 2);
            INSERT INTO OrderItems (OrderId, LineNo, ProductName, Qty) VALUES
                (100, 1, 'Widget', 3),
                (100, 2, 'Gadget', 1);
            """;
        cmd.ExecuteNonQuery();
    }
}
