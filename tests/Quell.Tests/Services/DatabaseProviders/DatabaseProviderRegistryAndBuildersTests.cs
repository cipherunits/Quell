using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;
using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services.DatabaseProviders;

public class DatabaseProviderRegistryAndBuildersTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_sqlite_provider");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Registry_RegistersAllFourDefaultProvidersAndLooksUpCaseInsensitively()
    {
        var registry = new DatabaseProviderRegistry();

        Assert.Equal(4, registry.GetAllProviders().Count);
        Assert.IsType<SqlServerDatabaseProvider>(registry.GetProvider(DatabaseType.MSSQL));
        Assert.IsType<PostgreSqlDatabaseProvider>(registry.GetProvider(DatabaseType.PostgreSQL));
        Assert.IsType<MySqlDatabaseProvider>(registry.GetProvider(DatabaseType.MySQL));
        Assert.IsType<SqliteDatabaseProvider>(registry.GetProvider(DatabaseType.SQLite));

        Assert.Equal(DatabaseType.PostgreSQL, registry.GetProvider("postgres").DatabaseType);
        Assert.Equal(DatabaseType.MySQL, registry.GetProvider("MARIADB").DatabaseType);
        Assert.Equal(DatabaseType.SQLite, registry.GetProvider("sqlite").DatabaseType);
        Assert.Equal(DatabaseType.MSSQL, registry.GetProvider("unknown-id").DatabaseType);
    }

    [Fact]
    public void SqlServerProvider_BuildConnectionString_HandlesSqlAndWindowsAuthAndCustomPort()
    {
        var provider = new SqlServerDatabaseProvider();

        Assert.Equal(1433, provider.DefaultPort);
        Assert.True(provider.SupportsWindowsAuth);
        Assert.True(provider.SupportsTrustServerCert);
        Assert.False(provider.IsFileBased);

        var sqlAuth = provider.BuildConnectionString(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MSSQL,
            Server = "db.host:1435",
            Port = 1433,
            Database = "Sales",
            AuthType = "SQL Server Authentication",
            Username = "sa",
            Password = "pw",
            TimeoutSeconds = 999
        });
        var b1 = new SqlConnectionStringBuilder(sqlAuth);
        Assert.Equal("db.host,1435", b1.DataSource);
        Assert.Equal("Sales", b1.InitialCatalog);
        Assert.Equal("sa", b1.UserID);
        Assert.Equal("pw", b1.Password);
        Assert.Equal(30, b1.ConnectTimeout);
        Assert.True(b1.TrustServerCertificate);

        var winAuth = provider.BuildConnectionString(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MSSQL,
            Server = "   ",
            Port = 0,
            Database = "   ",
            AuthType = "Windows Authentication",
            TimeoutSeconds = 1
        });
        var b2 = new SqlConnectionStringBuilder(winAuth);
        Assert.Equal("localhost", b2.DataSource);
        Assert.Equal("master", b2.InitialCatalog);
        Assert.True(b2.IntegratedSecurity);
        Assert.Equal(3, b2.ConnectTimeout);
    }

    [Fact]
    public void PostgreSqlProvider_BuildConnectionString_AppliesDefaultsAndClamping()
    {
        var provider = new PostgreSqlDatabaseProvider();

        Assert.Equal(5432, provider.DefaultPort);
        Assert.False(provider.SupportsWindowsAuth);

        var cs = provider.BuildConnectionString(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.PostgreSQL,
            Server = "pg.local:5444",
            Database = "",
            Username = "",
            Password = "secret",
            TimeoutSeconds = 1
        });
        var builder = new NpgsqlConnectionStringBuilder(cs);
        Assert.Equal("pg.local", builder.Host);
        Assert.Equal(5444, builder.Port);
        Assert.Equal("postgres", builder.Database);
        Assert.Equal("postgres", builder.Username);
        Assert.Equal("secret", builder.Password);
        Assert.Equal(3, builder.Timeout);
    }

    [Fact]
    public void MySqlProvider_BuildConnectionString_AppliesDefaultsAndClamping()
    {
        var provider = new MySqlDatabaseProvider();

        Assert.Equal(3306, provider.DefaultPort);
        Assert.False(provider.IsFileBased);

        var cs = provider.BuildConnectionString(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MySQL,
            Server = "mysql.local:3309",
            Database = "   ",
            Username = "   ",
            Password = "pw",
            TimeoutSeconds = 100
        });
        var builder = new MySqlConnectionStringBuilder(cs);
        Assert.Equal("mysql.local", builder.Server);
        Assert.Equal(3309u, builder.Port);
        Assert.Equal("mysql", builder.Database);
        Assert.Equal("root", builder.UserID);
        Assert.Equal("pw", builder.Password);
        Assert.Equal(30u, builder.ConnectionTimeout);
    }

    [Theory]
    [InlineData(@"C:\data\test.db", "localhost", @"C:\data\test.db")]
    [InlineData("", @"C:\data\alt.db", @"C:\data\alt.db")]
    [InlineData("localhost", "localhost", ":memory:")]
    [InlineData("", "", ":memory:")]
    public void SqliteProvider_ResolveSource_FollowsFallbackOrder(string filePath, string server, string expected)
    {
        var cfg = new DatabaseConnectionConfig { DatabaseType = DatabaseType.SQLite, FilePath = filePath, Server = server };
        Assert.Equal(expected, SqliteDatabaseProvider.ResolveSource(cfg));
    }

    [Fact]
    public async Task SqliteProvider_TestConnectionAndCreateOpenConnection_WorkForMemoryAndFiles()
    {
        var provider = new SqliteDatabaseProvider();

        var memCfg = new DatabaseConnectionConfig { DatabaseType = DatabaseType.SQLite, FilePath = ":memory:" };
        var memRes = await provider.TestConnectionAsync(memCfg);
        Assert.True(memRes.Success);
        Assert.StartsWith("SQLite v", memRes.ServerVersion);

        var missingDirCfg = new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.SQLite,
            FilePath = Path.Combine(_temp.DirectoryPath, "missing_folder", "app.db")
        };
        var failRes = await provider.TestConnectionAsync(missingDirCfg);
        Assert.False(failRes.Success);
        Assert.Contains("Directory does not exist", failRes.Message);

        var filePath = _temp.GetPath("live.db");
        var fileCfg = new DatabaseConnectionConfig { DatabaseType = DatabaseType.SQLite, FilePath = filePath };
        using var conn = await provider.CreateOpenConnectionAsync(fileCfg);
        Assert.Equal(System.Data.ConnectionState.Open, conn.State);
        Assert.True(File.Exists(filePath));
    }
}
