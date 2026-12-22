using Quell.Models;
using Quell.Services.DatabaseProviders;
using Quell.Services.Terminal;

namespace Quell.Tests.Services.Terminal;

public class DatabaseCliServiceTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_cli");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void BuildConnectionEnvironment_NullConfig_ReturnsEmptyDictionary()
    {
        var env = DatabaseCliService.Instance.BuildConnectionEnvironment(null);
        Assert.Empty(env);
    }

    [Theory]
    [InlineData(DatabaseType.PostgreSQL, "pg.host", 5432, "appdb", "pguser", "pgpass", "postgresql://pguser:pgpass@pg.host:5432/appdb")]
    [InlineData(DatabaseType.MySQL, "mysql.host", 3306, "shop", "root", "pw", "mysql://root:pw@mysql.host:3306/shop")]
    [InlineData(DatabaseType.MSSQL, "sql.host", 1433, "master", "sa", "", "sqlserver://sa@sql.host:1433/master")]
    public void BuildConnectionEnvironment_ServerDatabases_PopulatesExpectedVarsAndUrl(
        DatabaseType type, string server, int port, string db, string user, string pass, string expectedUrl)
    {
        var env = DatabaseCliService.Instance.BuildConnectionEnvironment(new DatabaseConnectionConfig
        {
            DatabaseType = type,
            Server = server,
            Port = port,
            Database = db,
            Username = user,
            Password = pass
        });

        Assert.Equal("true", env["FDB_CONNECTED"]);
        Assert.Equal(type.ToDialectString(), env["FDB_DB_TYPE"]);
        Assert.Equal(server, env["FDB_DB_HOST"]);
        Assert.Equal(port.ToString(), env["FDB_DB_PORT"]);
        Assert.Equal(db, env["FDB_DB_NAME"]);
        Assert.Equal(user, env["FDB_DB_USER"]);
        Assert.Equal(expectedUrl, env["DATABASE_URL"]);
    }

    [Fact]
    public void BuildConnectionEnvironment_Sqlite_UsesSqliteUrl()
    {
        var env = DatabaseCliService.Instance.BuildConnectionEnvironment(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.SQLite,
            FilePath = @"C:\data\test.db"
        });

        Assert.Equal("SQLite", env["FDB_DB_TYPE"]);
        Assert.Equal(@"sqlite:///C:\data\test.db", env["DATABASE_URL"]);
    }

    [Fact]
    public void ResolveCli_WithCustomExistingExecutable_BuildsExpectedArgsAndEnvPerEngine()
    {
        var fakeExe = _temp.WriteFile("fake_cli.exe", "stub");
        var settings = new TerminalSettingsModel
        {
            PsqlPath = fakeExe,
            MySqlPath = fakeExe,
            SqlitePath = fakeExe,
            SqlCmdPath = fakeExe
        };
        var svc = DatabaseCliService.Instance;

        var pg = svc.ResolveCli(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.PostgreSQL,
            Server = "pg.local",
            Port = 5432,
            Database = "app",
            Username = "alice",
            Password = "secret"
        }, settings);
        Assert.True(pg.IsAvailable);
        Assert.Equal(fakeExe, pg.ExecutablePath);
        Assert.Equal("secret", pg.EnvironmentVariables["PGPASSWORD"]);
        Assert.Equal(["-h", "pg.local", "-p", "5432", "-U", "alice", "-d", "app"], pg.Arguments);

        var mysql = svc.ResolveCli(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MySQL,
            Server = "my.local",
            Port = 3307,
            Database = "shop",
            Username = "root",
            Password = "mpw"
        }, settings);
        Assert.True(mysql.IsAvailable);
        Assert.Equal("mpw", mysql.EnvironmentVariables["MYSQL_PWD"]);
        Assert.Equal(["-h", "my.local", "-P", "3307", "-u", "root", "-D", "shop"], mysql.Arguments);

        var sqlite = svc.ResolveCli(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.SQLite,
            FilePath = @"C:\data\local.db"
        }, settings);
        Assert.True(sqlite.IsAvailable);
        Assert.Equal([@"C:\data\local.db"], sqlite.Arguments);

        var mssqlWin = svc.ResolveCli(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MSSQL,
            Server = "sql.local",
            Port = 1433,
            Database = "Orders",
            AuthType = "Windows"
        }, settings);
        Assert.True(mssqlWin.IsAvailable);
        Assert.Equal(["-S", "sql.local,1433", "-d", "Orders", "-E"], mssqlWin.Arguments);

        var mssqlSql = svc.ResolveCli(new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.MSSQL,
            Server = "sql.local",
            Port = 1433,
            Database = "Orders",
            AuthType = "SQL Server Authentication",
            Username = "sa",
            Password = "spw"
        }, settings);
        Assert.Equal(["-S", "sql.local,1433", "-d", "Orders", "-U", "sa", "-P", "spw"], mssqlSql.Arguments);
    }
}
