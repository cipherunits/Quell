using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services.DatabaseProviders;

public class DatabaseUserModelsAndServiceTests
{
    [Fact]
    public void UserModels_ComputedPropertiesAndFullIdentity_WorkCorrectly()
    {
        var principal = new DatabasePrincipalInfo
        {
            Name = "alice",
            Host = "10.0.0.%",
            AssignedRoles = ["db_datareader", "db_datawriter"]
        };
        Assert.Equal("alice@10.0.0.%", principal.DisplayName);
        Assert.Equal("db_datareader, db_datawriter", principal.RolesSummary);
        Assert.Equal("'alice'@'10.0.0.%'", principal.FullIdentity(DatabaseType.MySQL));
        Assert.Equal("alice", principal.FullIdentity(DatabaseType.PostgreSQL));

        var priv = new TablePrivilegeSpec { TableName = "Users" };
        Assert.False(priv.HasAny);
        priv.Select = true;
        Assert.True(priv.HasAny);

        var snapshot = new PrincipalPermissionSnapshot();
        Assert.Equal(DatabaseAccessPreset.Custom, snapshot.InferredPreset);

        var result = new UserOperationResult { Success = true, Message = "Done", ExecutedSql = "SELECT 1;" };
        Assert.True(result.Success);
    }

    [Theory]
    [InlineData(DatabaseType.MSSQL, true)]
    [InlineData(DatabaseType.PostgreSQL, true)]
    [InlineData(DatabaseType.MySQL, true)]
    [InlineData(DatabaseType.SQLite, false)]
    public void SupportsUserManagement_ReturnsExpectedFlag(DatabaseType type, bool expected)
    {
        Assert.Equal(expected, DatabaseUserService.SupportsUserManagement(type));
    }

    [Theory]
    [InlineData("dbo.Users", DatabaseType.MSSQL, "[dbo].[Users]")]
    [InlineData("public.users", DatabaseType.PostgreSQL, "\"public\".\"users\"")]
    [InlineData("app.users", DatabaseType.MySQL, "`app`.`users`")]
    [InlineData("main.notes", DatabaseType.SQLite, "\"main\".\"notes\"")]
    [InlineData("bad]name", DatabaseType.MSSQL, "[bad]]name]")]
    [InlineData("bad\"name", DatabaseType.PostgreSQL, "\"bad\"\"name\"")]
    [InlineData("bad`name", DatabaseType.MySQL, "`bad``name`")]
    [InlineData("   ", DatabaseType.MSSQL, "   ")]
    public void QuoteIdentifier_QuotesPerDialect(string input, DatabaseType type, string expected)
    {
        Assert.Equal(expected, DatabaseUserService.QuoteIdentifier(input, type));
    }

    [Fact]
    public void EscapeLiteral_DoublesSingleQuotes()
    {
        Assert.Equal("O''Brien", DatabaseUserService.EscapeLiteral("O'Brien"));
        Assert.Equal(string.Empty, DatabaseUserService.EscapeLiteral(null!));
    }

    [Fact]
    public void BuildCreateOrUpdateSql_BlankUsernameAndSqlite_ReturnsCommentMessages()
    {
        var svc = DatabaseUserService.Instance;

        var blank = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest { Username = "  " });
        Assert.StartsWith("-- Enter a username", blank);

        var sqlite = svc.BuildCreateOrUpdateSql(DatabaseType.SQLite, new UserManagementRequest { Username = "alice" });
        Assert.Contains("SQLite", sqlite);
    }

    [Fact]
    public void BuildCreateOrUpdateSql_Mssql_CreateAndSpecificTablesAndEditMode()
    {
        var svc = DatabaseUserService.Instance;

        var createSql = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest
        {
            Username = "app_user",
            Password = "Str0ng!Password",
            ActiveConnectionDatabase = "Sales",
            TargetDatabases = ["Sales"],
            Preset = DatabaseAccessPreset.ReadWrite,
            ScopeMode = PermissionScopeMode.EntireDatabase,
            CreateServerLogin = true,
            AllowExecute = true
        });
        Assert.Contains("CREATE LOGIN [app_user]", createSql);
        Assert.Contains("USE [Sales];", createSql);
        Assert.Contains("db_datareader", createSql);
        Assert.Contains("db_datawriter", createSql);
        Assert.Contains("GRANT EXECUTE ON SCHEMA::[dbo] TO [app_user]", createSql);

        var specificSql = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest
        {
            IsEditMode = true,
            Username = "reader",
            ActiveConnectionDatabase = "Sales",
            TargetDatabases = ["Sales"],
            ScopeMode = PermissionScopeMode.SpecificTables,
            ReplaceExistingPermissions = true,
            TablePrivileges = [new TablePrivilegeSpec { TableName = "dbo.Orders", Select = true, Insert = true }]
        });
        Assert.Contains("GRANT SELECT, INSERT ON OBJECT::[dbo].[Orders] TO [reader]", specificSql);
        Assert.Contains("ALTER ROLE [db_owner] DROP MEMBER", specificSql);
    }

    [Fact]
    public void BuildCreateOrUpdateSql_PostgreSql_RoleAndPrivilegesAndDefaultPrivileges()
    {
        var svc = DatabaseUserService.Instance;

        var sql = svc.BuildCreateOrUpdateSql(DatabaseType.PostgreSQL, new UserManagementRequest
        {
            Username = "pg_dev",
            Password = "secret",
            ActiveConnectionDatabase = "appdb",
            TargetDatabases = ["appdb"],
            TargetSchema = "public",
            AccountKind = DatabaseAccountKind.UserWithLogin,
            Preset = DatabaseAccessPreset.Custom,
            AllowSelect = true,
            AllowInsert = true,
            AllowCreate = true,
            AllowExecute = true,
            IncludeDefaultPrivileges = true,
            WithGrantOption = true,
            SelectedEngineRoles = ["pg_read_all_data"]
        });

        Assert.Contains("CREATE ROLE \"pg_dev\" WITH LOGIN", sql);
        Assert.Contains("GRANT \"pg_read_all_data\" TO \"pg_dev\";", sql);
        Assert.Contains("GRANT USAGE, CREATE ON SCHEMA \"public\" TO \"pg_dev\"", sql);
        Assert.Contains("SELECT", sql);
        Assert.Contains("INSERT", sql);
        Assert.Contains("ALTER DEFAULT PRIVILEGES IN SCHEMA \"public\"", sql);
        Assert.Contains("WITH GRANT OPTION", sql);
    }

    [Fact]
    public void BuildCreateOrUpdateSql_MySql_HandlesCreateAlterAndSpecificTables()
    {
        var svc = DatabaseUserService.Instance;

        var createSql = svc.BuildCreateOrUpdateSql(DatabaseType.MySQL, new UserManagementRequest
        {
            Username = "webuser",
            Password = "pw",
            Host = "%",
            ActiveConnectionDatabase = "shop",
            TargetDatabases = ["shop"],
            Preset = DatabaseAccessPreset.Custom,
            ScopeMode = PermissionScopeMode.SpecificTables,
            TablePrivileges = [new TablePrivilegeSpec { TableName = "shop.Products", Select = true, Update = true }]
        });

        Assert.Contains("CREATE USER IF NOT EXISTS 'webuser'@'%'", createSql);
        Assert.DoesNotContain("REVOKE ALL PRIVILEGES", createSql);
        Assert.Contains("GRANT SELECT, UPDATE ON `shop`.`Products` TO 'webuser'@'%';", createSql);
        Assert.Contains("FLUSH PRIVILEGES;", createSql);

        var editSql = svc.BuildCreateOrUpdateSql(DatabaseType.MySQL, new UserManagementRequest
        {
            IsEditMode = true,
            Username = "webuser",
            Host = "%",
            ActiveConnectionDatabase = "shop",
            TargetDatabases = ["shop"],
            Preset = DatabaseAccessPreset.Custom,
            ScopeMode = PermissionScopeMode.SpecificTables,
            ReplaceExistingPermissions = true,
            TablePrivileges = [new TablePrivilegeSpec { TableName = "shop.Products", Select = true }]
        });
        Assert.Contains("REVOKE ALL PRIVILEGES ON `shop`.* FROM 'webuser'@'%';", editSql);
    }

    [Fact]
    public void BuildDropUserSql_GeneratesExpectedDialectScripts()
    {
        var svc = DatabaseUserService.Instance;

        var mssql = svc.BuildDropUserSql(DatabaseType.MSSQL, "old_user", dropServerLogin: true, targetDatabases: ["Sales"], activeDatabase: "master");
        Assert.Contains("DROP USER IF EXISTS [old_user];", mssql);
        Assert.Contains("DROP LOGIN [old_user];", mssql);

        var pg = svc.BuildDropUserSql(DatabaseType.PostgreSQL, "old_role", isRole: true, targetDatabases: ["appdb"]);
        Assert.Contains("REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA public FROM \"old_role\";", pg);
        Assert.Contains("DROP ROLE IF EXISTS \"old_role\";", pg);

        var mysql = svc.BuildDropUserSql(DatabaseType.MySQL, "old_user", host: "localhost");
        Assert.Contains("DROP USER IF EXISTS 'old_user'@'localhost';", mysql);
        Assert.Contains("FLUSH PRIVILEGES;", mysql);

        var sqlite = svc.BuildDropUserSql(DatabaseType.SQLite, "any");
        Assert.Equal(string.Empty, sqlite);
    }
}
