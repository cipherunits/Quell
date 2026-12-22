using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services;

[Collection("GlobalState")]
public class ExpandedCoverageServicesTests
{
    [Fact]
    public void DatabaseUserService_AllPresetsAndRoleBranches_GenerateValidSql()
    {
        var svc = DatabaseUserService.Instance;

        foreach (var preset in new[]
                 {
                     DatabaseAccessPreset.ReadOnly,
                     DatabaseAccessPreset.ReadWrite,
                     DatabaseAccessPreset.DeveloperDdl,
                     DatabaseAccessPreset.AdminOwner,
                     DatabaseAccessPreset.Custom
                 })
        {
            var mssql = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest
            {
                Username = "u_ms",
                Password = "Password!1",
                Preset = preset,
                ActiveConnectionDatabase = "Sales",
                TargetDatabases = ["Sales"],
                AllowSelect = true,
                AllowInsert = true,
                AllowUpdate = true,
                AllowDelete = true,
                AllowExecute = true,
                AllowAlter = true,
                AllowReferences = true
            });
            Assert.NotEmpty(mssql);

            var pg = svc.BuildCreateOrUpdateSql(DatabaseType.PostgreSQL, new UserManagementRequest
            {
                Username = "u_pg",
                Password = "Password!1",
                Preset = preset,
                ActiveConnectionDatabase = "appdb",
                TargetDatabases = ["appdb"],
                TargetSchema = "public",
                AccountKind = preset == DatabaseAccessPreset.ReadOnly ? DatabaseAccountKind.RoleOnly : DatabaseAccountKind.UserWithLogin,
                AllowSelect = true,
                AllowInsert = true,
                AllowUpdate = true,
                AllowDelete = true,
                AllowExecute = true,
                AllowCreate = true,
                AllowReferences = true,
                WithGrantOption = true,
                IncludeDefaultPrivileges = true
            });
            Assert.NotEmpty(pg);

            var mysql = svc.BuildCreateOrUpdateSql(DatabaseType.MySQL, new UserManagementRequest
            {
                Username = "u_my",
                Password = "Password!1",
                Preset = preset,
                ActiveConnectionDatabase = "shop",
                TargetDatabases = ["shop"],
                AllowSelect = true,
                AllowInsert = true,
                AllowUpdate = true,
                AllowDelete = true,
                AllowExecute = true,
                AllowCreate = true,
                AllowAlter = true,
                AllowDrop = true,
                AllowIndex = true,
                AllowReferences = true,
                WithGrantOption = true
            });
            Assert.NotEmpty(mysql);
        }

        // MSSQL RoleOnly + EditMode + SpecificTables + PG SpecificTables
        var mssqlRole = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest
        {
            IsEditMode = true,
            AccountKind = DatabaseAccountKind.RoleOnly,
            Username = "reporting_role",
            ActiveConnectionDatabase = "Sales",
            TargetDatabases = ["Sales"],
            ReplaceExistingPermissions = true
        });
        Assert.Contains("reporting_role", mssqlRole);

        var pgTables = svc.BuildCreateOrUpdateSql(DatabaseType.PostgreSQL, new UserManagementRequest
        {
            IsEditMode = true,
            Username = "pg_reader",
            ActiveConnectionDatabase = "appdb",
            TargetDatabases = ["appdb"],
            TargetSchema = "public",
            ScopeMode = PermissionScopeMode.SpecificTables,
            ReplaceExistingPermissions = true,
            TablePrivileges = [new TablePrivilegeSpec { TableName = "public.users", Select = true, Insert = true, Update = true, Delete = true }]
        });
        Assert.Contains("ON TABLE \"public\".\"users\"", pgTables);
    }

    [Fact]
    public async Task DatabaseStorageService_DuplicateConnectionAndBatchShortcutsAndDeleteByServer_Work()
    {
        var (storage, scope) = await TestDatabaseFactory.CreateIsolatedStorageAsync();
        using var _ = scope;

        var id1 = await storage.SaveConnectionAsync("dup.local", 1433, "DupDb", "SQL Server Authentication", "sa", DatabaseType.MSSQL, "p1");
        var id2 = await storage.SaveConnectionAsync("dup.local", 1433, "DupDb", "SQL Server Authentication", "sa", DatabaseType.MSSQL, "p2");
        Assert.True(id1 > 0 && id2 > 0);

        await storage.SaveShortcutsBatchAsync(
        [
            new ShortcutDbRecord { Id = "RunQuery", KeyGesture = "F9" },
            new ShortcutDbRecord { Id = "SaveQuery", KeyGesture = "Ctrl+Shift+S" }
        ]);
        var shortcuts = await storage.GetShortcutsFromDbAsync(forceReload: true);
        Assert.Equal("F9", shortcuts.Single(s => s.Id == "RunQuery").KeyGesture);
        Assert.Equal("Ctrl+Shift+S", shortcuts.Single(s => s.Id == "SaveQuery").KeyGesture);

        Assert.True(await storage.DeleteConnectionAsync("dup.local", "DupDb"));
        Assert.DoesNotContain(await storage.GetRecentConnectionsAsync(forceReload: true), c => c.Server == "dup.local");
    }

    [Fact]
    public void DatabaseProviderBuilders_EdgeCases_HandledCleanly()
    {
        var mssql = new SqlServerDatabaseProvider();
        var cs1 = mssql.BuildConnectionString(new DatabaseConnectionConfig
        {
            Server = "myhost:notaport",
            Port = 1433,
            Database = "Sales",
            Username = "sa",
            Password = "pw",
            TimeoutSeconds = 0
        });
        Assert.Contains("myhost", cs1);

        var pg = new PostgreSqlDatabaseProvider();
        var cs2 = pg.BuildConnectionString(new DatabaseConnectionConfig { Server = " ", Port = 0, Database = " ", Username = " ", TimeoutSeconds = -5 });
        Assert.Contains("localhost", cs2);

        var my = new MySqlDatabaseProvider();
        var cs3 = my.BuildConnectionString(new DatabaseConnectionConfig { Server = " ", Port = 0, Database = " ", Username = " ", TimeoutSeconds = 0 });
        Assert.Contains("localhost", cs3);

        var sq = new SqliteDatabaseProvider();
        var cs4 = sq.BuildConnectionString(new DatabaseConnectionConfig { DatabaseType = DatabaseType.SQLite, FilePath = "test.db", Password = "secret" });
        Assert.Contains("Password=secret", cs4);
    }

    [Fact]
    public void HardwareGraphicsService_DefaultsAndDetect_DoNotThrow()
    {
        var svc = new HardwareGraphicsService();
        svc.DetectHardwareGpu();

        Assert.False(string.IsNullOrWhiteSpace(svc.GpuAdapterName));
        Assert.False(string.IsNullOrWhiteSpace(svc.ActiveRendererSummary));
        Assert.True(svc.VramCacheMb > 0);
    }

    [Fact]
    public async Task DatabaseSessionService_DisconnectedStateAndMultipleSessions_WorkCorrectly()
    {
        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        await session.DisconnectAllAsync();
        metadata.ClearAllCaches();

        Assert.False(session.IsConnected);
        Assert.Empty(session.OpenSessions);
        Assert.Empty(session.GetActiveCachedTables());
        Assert.Empty(session.GetActiveCachedRoutines());
        Assert.False(session.SetActiveSession("missing_key"));

        var res = await session.ExecuteQueryAsync("SELECT 1;");
        Assert.False(res.Success);

        var memCfg1 = new DatabaseConnectionConfig { Id = 8001, DatabaseType = DatabaseType.SQLite, FilePath = ":memory:", Database = "mem1" };
        var memCfg2 = new DatabaseConnectionConfig { Id = 8002, DatabaseType = DatabaseType.SQLite, FilePath = ":memory:", Database = "mem2" };
        Assert.True((await session.ConnectAsync(memCfg1)).Success);
        Assert.True((await session.ConnectAsync(memCfg2)).Success);
        Assert.Equal(2, session.OpenSessions.Count);

        Assert.True(session.SetActiveSession(memCfg1.ConnectionKey));
        Assert.Equal(memCfg1.ConnectionKey, session.ActiveSession?.Key);

        await session.DisconnectAllAsync();
        Assert.Empty(session.OpenSessions);
        Assert.False(session.IsConnected);
    }
}
