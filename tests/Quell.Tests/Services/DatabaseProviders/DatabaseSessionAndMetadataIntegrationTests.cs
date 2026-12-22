using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services.DatabaseProviders;

[Collection("GlobalState")]
public class DatabaseSessionAndMetadataIntegrationTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_session_int");
    private readonly string _dbPath;

    public DatabaseSessionAndMetadataIntegrationTests()
    {
        _dbPath = _temp.GetPath("relational.db");
        TestDatabaseFactory.CreateSampleRelationalSqliteDb(_dbPath);
    }

    public void Dispose()
    {
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        _temp.Dispose();
    }

    [Fact]
    public async Task SessionAndMetadata_FullSqliteIntegration_InspectsTablesSchemaPksFksIndexesAndQueries()
    {
        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        await session.DisconnectAllAsync();
        metadata.ClearAllCaches();

        var events = 0;
        void OnChanged() => events++;
        session.ConnectionChanged += OnChanged;

        try
        {
            var cfg = new DatabaseConnectionConfig
            {
                Id = 9001,
                DatabaseType = DatabaseType.SQLite,
                FilePath = _dbPath,
                Database = "relational"
            };

            var connectRes = await session.ConnectAsync(cfg);
            Assert.True(connectRes.Success);
            Assert.True(session.IsConnected);
            Assert.True(session.IsSessionOpen(cfg.ConnectionKey));
            Assert.Equal("relational.db", session.ConnectionDisplayText);

            // Reusing existing open session should succeed immediately.
            var reuseRes = await session.ConnectAsync(cfg);
            Assert.True(reuseRes.Success);
            Assert.Single(session.OpenSessions);

            var tables = await metadata.GetTablesAsync(cfg.ConnectionKey, forceRefresh: true);
            Assert.Contains(tables, t => t.TableName == "Roles" && t.IsTable);
            Assert.Contains(tables, t => t.TableName == "Users" && t.IsTable);
            Assert.Contains(tables, t => t.TableName == "OrderItems" && t.IsTable);
            Assert.Contains(tables, t => t.TableName == "ActiveUsersView" && t.IsView);

            var routines = await metadata.GetRoutinesAsync(cfg.ConnectionKey, forceRefresh: true);
            Assert.Empty(routines);

            var dbs = await metadata.GetServerDatabasesAsync(cfg.ConnectionKey, forceRefresh: true);
            Assert.NotEmpty(dbs);

            // SQLite does not support switching catalog
            Assert.False(await session.SwitchActiveDatabaseCatalogAsync("other", cfg.ConnectionKey));

            // Primary keys (single & composite)
            var usersPks = await session.GetPrimaryKeyColumnsAsync("Users", cfg.ConnectionKey);
            Assert.Equal(["Id"], usersPks);

            var orderItemsPks = await session.GetPrimaryKeyColumnsAsync("OrderItems", cfg.ConnectionKey);
            Assert.Equal(["OrderId", "LineNo"], orderItemsPks);

            // Columns & FKs
            var userCols = await session.GetColumnsAsync("Users", cfg.ConnectionKey);
            Assert.Contains(userCols, c => c.ColumnName == "Username");
            Assert.Contains(userCols, c => c.ColumnName == "RoleId");

            var userFks = await session.GetForeignKeyRelationsAsync("Users", cfg.ConnectionKey);
            var roleFk = Assert.Single(userFks);
            Assert.Equal("RoleId", roleFk.ColumnName);
            Assert.Equal("Roles", roleFk.TargetTable);
            Assert.Equal("Id", roleFk.TargetColumn);

            // Detailed schema via DatabaseMetadataService
            var usersSchema = await metadata.GetTableSchemaAsync("Users", cfg.ConnectionKey, forceRefresh: true);
            Assert.NotNull(usersSchema);
            Assert.True(usersSchema!.IsColumnPrimaryKey("Id"));
            Assert.True(usersSchema.IsColumnIdentity("Id"));
            Assert.True(usersSchema.IsColumnForeignKey("RoleId"));
            Assert.True(usersSchema.GetColumn("Username")!.IsUnique);
            Assert.False(usersSchema.GetColumn("Username")!.IsNullable);
            Assert.True(usersSchema.GetColumn("Email")!.IsNullable);
            Assert.Equal("18", usersSchema.GetColumn("Age")!.DefaultValue);
            Assert.Contains(usersSchema.Indexes, i => i.Name == "IX_Users_Email");

            // Cached fetch returns same schema
            var cachedUsersSchema = await metadata.GetTableSchemaAsync("Users", cfg.ConnectionKey);
            Assert.Same(usersSchema, cachedUsersSchema);

            // Snapshot with progress reporting
            var progressEvents = new List<(int Processed, int Total, string Current)>();
            var snapshot = await metadata.GetDatabaseSchemaSnapshotAsync(
                cfg.ConnectionKey,
                forceRefresh: true,
                progress: new Progress<(int, int, string)>(p => progressEvents.Add(p)));
            Assert.NotNull(snapshot);
            Assert.True(snapshot!.TableSchemas.ContainsKey("Users"));
            Assert.True(snapshot.TableSchemas.ContainsKey("OrderItems"));

            // Query execution (SELECT, NULL conversion, error handling)
            var queryRes = await session.ExecuteQueryAsync("SELECT Username, Email FROM Users ORDER BY Id;", cfg.ConnectionKey);
            Assert.True(queryRes.Success);
            Assert.Equal(2, queryRes.RowCount);
            Assert.Equal("alice@example.com", queryRes.Rows[0]["Email"]);
            Assert.Equal("NULL", queryRes.Rows[1]["Email"]);

            var badQuery = await session.ExecuteQueryAsync("SELECT * FROM MissingTable_ABC;", cfg.ConnectionKey);
            Assert.False(badQuery.Success);

            // Internal ExecuteWithSessionAsync helper
            var viaHelper = await session.ExecuteWithSessionAsync(cfg.ConnectionKey, (s, _) => Task.FromResult(s.DisplayName), "fallback");
            Assert.Equal("relational.db", viaHelper);

            // Invalidate & disconnect
            metadata.InvalidateTable("Users", cfg.ConnectionKey);
            metadata.InvalidateSession(cfg.ConnectionKey);

            await session.DisconnectAsync(cfg.ConnectionKey);
            Assert.False(session.IsConnected);
            Assert.Equal("Disconnected", session.ConnectionDisplayText);
            Assert.Equal("(No Connection)", session.TargetDisplayName);
        }
        finally
        {
            session.ConnectionChanged -= OnChanged;
        }
    }
}
