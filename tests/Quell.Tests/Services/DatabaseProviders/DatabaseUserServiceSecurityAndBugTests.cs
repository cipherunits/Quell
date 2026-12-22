using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services.DatabaseProviders;

[Collection("GlobalState")]
public class DatabaseUserServiceSecurityAndBugTests
{
    [Fact]
    public void BuildCreateOrUpdateSql_MySql_EscapesBackslashesToPreventSqlInjection()
    {
        var svc = DatabaseUserService.Instance;
        var payload = @"\' ; DROP DATABASE prod; -- ";

        var createSql = svc.BuildCreateOrUpdateSql(DatabaseType.MySQL, new UserManagementRequest
        {
            Username = "appuser",
            Password = payload,
            Host = "%",
            ActiveConnectionDatabase = "shop",
            TargetDatabases = ["shop"],
            Preset = DatabaseAccessPreset.ReadOnly
        });

        // Backslash MUST be escaped before single quote so \' cannot break out of the MySQL literal.
        Assert.Contains(@"IDENTIFIED BY '\\'' ; DROP DATABASE prod; -- ';", createSql);

        var trailingBackslashSql = svc.BuildCreateOrUpdateSql(DatabaseType.MySQL, new UserManagementRequest
        {
            IsEditMode = true,
            Username = @"bob\",
            Password = @"Pass\",
            Host = @"10.0.0.\",
            ActiveConnectionDatabase = "shop",
            TargetDatabases = ["shop"]
        });

        Assert.Contains(@"ALTER USER 'bob\\'@'10.0.0.\\' IDENTIFIED BY 'Pass\\';", trailingBackslashSql);
    }

    [Fact]
    public void BuildDropUserSql_MySql_EscapesBackslashesInUsernameAndHost()
    {
        var svc = DatabaseUserService.Instance;
        var sql = svc.BuildDropUserSql(DatabaseType.MySQL, @"evil\'", host: @"host\");

        Assert.Contains(@"DROP USER IF EXISTS 'evil\\'''@'host\\';", sql);
    }

    [Fact]
    public void BuildCreateOrUpdateSql_DottedSingleIdentifiers_AreNotSplitOnDots()
    {
        var svc = DatabaseUserService.Instance;

        var mssql = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest
        {
            Username = "john.doe",
            Password = "Str0ng!Password",
            ActiveConnectionDatabase = "my.app",
            TargetDatabases = ["my.app"],
            TargetSchema = "app.v1",
            CreateServerLogin = true,
            Preset = DatabaseAccessPreset.ReadOnly
        });

        Assert.Contains("CREATE LOGIN [john.doe]", mssql);
        Assert.Contains("USE [my.app];", mssql);
        Assert.Contains("CREATE USER [john.doe] FOR LOGIN [john.doe] WITH DEFAULT_SCHEMA = [app.v1];", mssql);
        Assert.DoesNotContain("[john].[doe]", mssql);
        Assert.DoesNotContain("[my].[app]", mssql);

        var pg = svc.BuildCreateOrUpdateSql(DatabaseType.PostgreSQL, new UserManagementRequest
        {
            Username = "john.doe",
            Password = "secret",
            ActiveConnectionDatabase = "my.app",
            TargetDatabases = ["my.app"],
            TargetSchema = "app.v1",
            Preset = DatabaseAccessPreset.ReadOnly
        });

        Assert.Contains("CREATE ROLE \"john.doe\" WITH LOGIN", pg);
        Assert.Contains("GRANT CONNECT ON DATABASE \"my.app\" TO \"john.doe\";", pg);
        Assert.Contains("ON SCHEMA \"app.v1\" TO \"john.doe\"", pg);
        Assert.DoesNotContain("\"john\".\"doe\"", pg);

        var mysql = svc.BuildCreateOrUpdateSql(DatabaseType.MySQL, new UserManagementRequest
        {
            Username = "john.doe",
            Password = "secret",
            Host = "%",
            ActiveConnectionDatabase = "my.app",
            TargetDatabases = ["my.app"],
            Preset = DatabaseAccessPreset.ReadOnly,
            AllowSelect = true
        });

        Assert.Contains("ON `my.app`.* TO 'john.doe'@'%'", mysql);
        Assert.DoesNotContain("`my`.`app`", mysql);
    }

    [Fact]
    public void BuildDropUserSql_TrailingDelimiterInUsername_DoesNotDropWrongPrincipal()
    {
        var svc = DatabaseUserService.Instance;

        var mssql = svc.BuildDropUserSql(
            DatabaseType.MSSQL,
            "admin]",
            dropServerLogin: true,
            targetDatabases: ["Sales"],
            activeDatabase: "master");

        Assert.Contains("DROP USER IF EXISTS [admin]]];", mssql);
        Assert.Contains("DROP LOGIN [admin]]];", mssql);
        Assert.DoesNotContain("DROP LOGIN [admin];", mssql);

        var pg = svc.BuildDropUserSql(DatabaseType.PostgreSQL, "admin\"");
        Assert.Contains("DROP ROLE IF EXISTS \"admin\"\"\";", pg);
        Assert.DoesNotContain("DROP ROLE IF EXISTS \"admin\";", pg);
    }

    [Fact]
    public void InferPreset_DeveloperDdlPrivileges_DoesNotEscalateToAdminOwner()
    {
        var devRoles = new[] { "db_datareader", "db_datawriter", "db_ddladmin" };
        var devGrants = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SELECT", "INSERT", "UPDATE", "DELETE", "CREATE", "ALTER", "DROP"
        };

        Assert.Equal(DatabaseAccessPreset.DeveloperDdl, DatabaseUserService.InferPreset(devRoles, devGrants, DatabaseType.MSSQL));
        Assert.Equal(DatabaseAccessPreset.DeveloperDdl, DatabaseUserService.InferPreset(Array.Empty<string>(), devGrants, DatabaseType.MySQL));

        Assert.Equal(DatabaseAccessPreset.AdminOwner, DatabaseUserService.InferPreset(["db_owner"], devGrants, DatabaseType.MSSQL));
        Assert.Equal(DatabaseAccessPreset.AdminOwner, DatabaseUserService.InferPreset(["SUPERUSER"], devGrants, DatabaseType.PostgreSQL));

        var allPrivs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ALL PRIVILEGES", "SELECT", "INSERT" };
        Assert.Equal(DatabaseAccessPreset.AdminOwner, DatabaseUserService.InferPreset(Array.Empty<string>(), allPrivs, DatabaseType.MySQL));
    }

    [Fact]
    public async Task ExecuteUserScriptAsync_MissingExplicitSessionKey_DoesNotRunOnWrongActiveSession()
    {
        var sessionSvc = DatabaseSessionService.Instance;
        var prevKeys = sessionSvc.OpenSessions.Select(s => s.Key).ToList();

        var cfg = new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseType.SQLite,
            FilePath = ":memory:"
        };
        var connectRes = await sessionSvc.ConnectAsync(cfg);
        Assert.True(connectRes.Success);
        var activeKey = sessionSvc.ActiveSession!.Key;

        try
        {
            var result = await DatabaseUserService.Instance.ExecuteUserScriptAsync(
                "CREATE TABLE ShouldNeverBeCreated (Id INT);",
                sessionKey: "closed-or-wrong-server-key");

            Assert.False(result.Success);

            var check = await sessionSvc.ExecuteQueryAsync(
                "SELECT name FROM sqlite_master WHERE type='table' AND name='ShouldNeverBeCreated';",
                activeKey);
            Assert.True(check.Success);
            Assert.Empty(check.Rows);
        }
        finally
        {
            if (!prevKeys.Contains(activeKey))
            {
                await sessionSvc.DisconnectAsync(activeKey);
            }
        }
    }

    [Fact]
    public void BuildCreateOrUpdateSql_PostgresEditMode_ExplicitlyRevokesUncheckedRoleAttributes()
    {
        var svc = DatabaseUserService.Instance;

        var revokeAll = svc.BuildCreateOrUpdateSql(DatabaseType.PostgreSQL, new UserManagementRequest
        {
            IsEditMode = true,
            Username = "dev_role",
            ActiveConnectionDatabase = "appdb",
            TargetDatabases = ["appdb"],
            SelectedEngineRoles = []
        });

        Assert.Contains("NOSUPERUSER", revokeAll);
        Assert.Contains("NOCREATEDB", revokeAll);
        Assert.Contains("NOCREATEROLE", revokeAll);
        Assert.Contains("NOREPLICATION", revokeAll);
        Assert.Contains("NOBYPASSRLS", revokeAll);

        var keepCreateDb = svc.BuildCreateOrUpdateSql(DatabaseType.PostgreSQL, new UserManagementRequest
        {
            IsEditMode = true,
            Username = "dev_role",
            ActiveConnectionDatabase = "appdb",
            TargetDatabases = ["appdb"],
            SelectedEngineRoles = ["CREATEDB"]
        });

        Assert.Contains(" CREATEDB ", keepCreateDb);
        Assert.Contains("NOSUPERUSER", keepCreateDb);
        Assert.DoesNotContain("NOCREATEDB", keepCreateDb);
    }

    [Fact]
    public void BuildCreateOrUpdateSql_MssqlEditMode_ContainedUserPasswordChange_EmitsAlterUser()
    {
        var svc = DatabaseUserService.Instance;

        var sql = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest
        {
            IsEditMode = true,
            CreateServerLogin = false,
            Username = "contained_user",
            Password = "NewStrong!Password",
            ActiveConnectionDatabase = "Sales",
            TargetDatabases = ["Sales"],
            Preset = DatabaseAccessPreset.ReadOnly
        });

        Assert.Contains("ALTER USER [contained_user] WITH PASSWORD = N'NewStrong!Password';", sql);
    }

    [Fact]
    public void BuildCreateOrUpdateSql_MssqlMultiDatabase_EmitsGoBatchSeparators()
    {
        var svc = DatabaseUserService.Instance;

        var sql = svc.BuildCreateOrUpdateSql(DatabaseType.MSSQL, new UserManagementRequest
        {
            Username = "multi_user",
            Password = "Str0ng!Password",
            ActiveConnectionDatabase = "DbA",
            TargetDatabases = ["DbA", "DbB"],
            CreateServerLogin = true,
            Preset = DatabaseAccessPreset.ReadOnly
        });

        var lines = sql.Split('\n').Select(l => l.Trim()).ToList();
        Assert.Contains("GO", lines);
    }

    [Fact]
    public void BuildDropUserSql_Postgres_RevokesSequencesAndFunctionsInSchemaPublic()
    {
        var svc = DatabaseUserService.Instance;
        var sql = svc.BuildDropUserSql(DatabaseType.PostgreSQL, "old_role");

        Assert.Contains("REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA public FROM \"old_role\";", sql);
        Assert.Contains("REVOKE ALL PRIVILEGES ON ALL SEQUENCES IN SCHEMA public FROM \"old_role\";", sql);
        Assert.Contains("REVOKE ALL PRIVILEGES ON ALL FUNCTIONS IN SCHEMA public FROM \"old_role\";", sql);
        Assert.Contains("DROP ROLE IF EXISTS \"old_role\";", sql);
    }

    [Fact]
    public void ParseMySqlGrantLine_OnlyInspectsPrivilegesClauseAndGlobalScopeForSuper()
    {
        var grants1 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool super1 = false;
        DatabaseUserService.ParseMySqlGrantLine("GRANT USAGE ON *.* TO `update`@`%`", grants1, ref super1);
        Assert.False(super1);
        Assert.DoesNotContain("UPDATE", grants1);

        var grants2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool super2 = false;
        DatabaseUserService.ParseMySqlGrantLine("GRANT ALL PRIVILEGES ON `shop`.* TO `shop_admin`@`%`", grants2, ref super2);
        Assert.False(super2);
        Assert.Contains("SELECT", grants2);
        Assert.Contains("ALL PRIVILEGES", grants2);

        var grants3 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool super3 = false;
        DatabaseUserService.ParseMySqlGrantLine("GRANT ALL PRIVILEGES ON *.* TO `root`@`localhost` WITH GRANT OPTION", grants3, ref super3);
        Assert.True(super3);
        Assert.Contains("ALL PRIVILEGES", grants3);
    }

    [Fact]
    public void ParseMySqlCurrentUser_AzureUsernameWithAtSign_SplitsOnLastAt()
    {
        var (user, host) = DatabaseUserService.ParseMySqlCurrentUser("myadmin@myserver@%");
        Assert.Equal("myadmin@myserver", user);
        Assert.Equal("%", host);

        var (user2, host2) = DatabaseUserService.ParseMySqlCurrentUser("plain_user");
        Assert.Equal("plain_user", user2);
        Assert.Equal("%", host2);
    }
}
