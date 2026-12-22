using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Quell.Services.DatabaseProviders;

/// <summary>
/// Provides cross-engine user/role introspection, dialect-specific DDL/DCL generation,
/// and script execution for MSSQL, PostgreSQL, and MySQL/MariaDB.
/// </summary>
public sealed class DatabaseUserService
{
    private static DatabaseUserService? _instance;
    public static DatabaseUserService Instance => _instance ??= new DatabaseUserService();

    private DatabaseUserService()
    {
    }

    public static bool SupportsUserManagement(DatabaseType dbType) =>
        dbType is DatabaseType.MSSQL or DatabaseType.PostgreSQL or DatabaseType.MySQL;

    public static string QuoteIdentifier(string identifier, DatabaseType dbType)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return identifier;

        if (identifier.Contains('.'))
        {
            var parts = identifier.Split('.', StringSplitOptions.RemoveEmptyEntries);
            return string.Join(".", parts.Select(p => QuoteIdentifier(p, dbType)));
        }

        string clean = StripMatchingOuterQuotes(identifier.Trim());
        return dbType switch
        {
            DatabaseType.MSSQL => $"[{clean.Replace("]", "]]")}]",
            DatabaseType.MySQL => $"`{clean.Replace("`", "``")}`",
            DatabaseType.PostgreSQL or DatabaseType.SQLite => $"\"{clean.Replace("\"", "\"\"")}\"",
            _ => clean
        };
    }

    /// <summary>
    /// Quotes a single-part SQL identifier (username, login, role, database, or schema)
    /// without splitting on dots and without stripping unmatched trailing quote characters.
    /// </summary>
    public static string QuoteSingleIdentifier(string identifier, DatabaseType dbType)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return identifier;

        string clean = StripMatchingOuterQuotes(identifier.Trim());
        return dbType switch
        {
            DatabaseType.MSSQL => $"[{clean.Replace("]", "]]")}]",
            DatabaseType.MySQL => $"`{clean.Replace("`", "``")}`",
            DatabaseType.PostgreSQL or DatabaseType.SQLite => $"\"{clean.Replace("\"", "\"\"")}\"",
            _ => clean
        };
    }

    private static string StripMatchingOuterQuotes(string value)
    {
        if (value.Length >= 2)
        {
            if ((value[0] == '[' && value[^1] == ']') ||
                (value[0] == '"' && value[^1] == '"') ||
                (value[0] == '`' && value[^1] == '`'))
            {
                return value[1..^1];
            }
        }
        return value;
    }

    public static string EscapeLiteral(string value) =>
        (value ?? string.Empty).Replace("'", "''");

    public static string EscapeMySqlLiteral(string value) =>
        (value ?? string.Empty).Replace("\\", "\\\\").Replace("'", "''");

    public async Task<List<DatabasePrincipalInfo>> GetPrincipalsAsync(
        string? sessionKey = null,
        CancellationToken cancellationToken = default)
    {
        return await DatabaseSessionService.Instance.ExecuteWithSessionAsync(
            sessionKey,
            async (session, ct) =>
            {
                var dbType = session.Config.DatabaseType;
                if (!SupportsUserManagement(dbType))
                {
                    return new List<DatabasePrincipalInfo>();
                }

                return dbType switch
                {
                    DatabaseType.MSSQL => await GetMssqlPrincipalsAsync(session, ct).ConfigureAwait(false),
                    DatabaseType.PostgreSQL => await GetPostgresPrincipalsAsync(session, ct).ConfigureAwait(false),
                    DatabaseType.MySQL => await GetMySqlPrincipalsAsync(session, ct).ConfigureAwait(false),
                    _ => new List<DatabasePrincipalInfo>()
                };
            },
            new List<DatabasePrincipalInfo>(),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<PrincipalPermissionSnapshot> GetPrincipalPermissionsAsync(
        string principalName,
        string? host = "%",
        string? sessionKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(principalName))
        {
            return new PrincipalPermissionSnapshot();
        }

        return await DatabaseSessionService.Instance.ExecuteWithSessionAsync(
            sessionKey,
            async (session, ct) =>
            {
                return session.Config.DatabaseType switch
                {
                    DatabaseType.MSSQL => await GetMssqlPermissionsAsync(session, principalName, ct).ConfigureAwait(false),
                    DatabaseType.PostgreSQL => await GetPostgresPermissionsAsync(session, principalName, ct).ConfigureAwait(false),
                    DatabaseType.MySQL => await GetMySqlPermissionsAsync(session, principalName, host ?? "%", ct).ConfigureAwait(false),
                    _ => new PrincipalPermissionSnapshot()
                };
            },
            new PrincipalPermissionSnapshot(),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<UserOperationResult> ExecuteUserScriptAsync(
        string sql,
        string? sessionKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return new UserOperationResult
            {
                Success = false,
                Message = "No SQL script to execute.",
                ExecutedSql = string.Empty
            };
        }

        OpenDatabaseSession? session;
        if (!string.IsNullOrEmpty(sessionKey))
        {
            session = DatabaseSessionService.Instance.OpenSessions
                .FirstOrDefault(s => s.Key.Equals(sessionKey, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            session = DatabaseSessionService.Instance.ActiveSession
                ?? DatabaseSessionService.Instance.OpenSessions.FirstOrDefault();
        }

        if (session == null)
        {
            return new UserOperationResult
            {
                Success = false,
                Message = !string.IsNullOrEmpty(sessionKey)
                    ? "The selected database session is no longer open."
                    : "No open database session found.",
                ExecutedSql = sql
            };
        }

        try
        {
            // Split on batch separator GO for MSSQL if present, otherwise execute cleanly
            var batches = SplitSqlBatches(sql, session.Config.DatabaseType);
            if (batches.Count == 0)
            {
                return new UserOperationResult
                {
                    Success = false,
                    Message = "No executable SQL statements found in script.",
                    ExecutedSql = sql
                };
            }

            foreach (var batch in batches)
            {
                var res = await DatabaseSessionService.Instance
                    .ExecuteQueryAsync(batch, session.Key, cancellationToken)
                    .ConfigureAwait(false);

                if (!res.Success)
                {
                    string formatted = res.Exception != null
                        ? DatabaseExceptionFormatter.Format(res.Exception, session.Config)
                        : res.Message;

                    return new UserOperationResult
                    {
                        Success = false,
                        Message = formatted,
                        ExecutedSql = sql
                    };
                }
            }

            return new UserOperationResult
            {
                Success = true,
                Message = "User and permissions applied successfully.",
                ExecutedSql = sql
            };
        }
        catch (Exception ex)
        {
            return new UserOperationResult
            {
                Success = false,
                Message = DatabaseExceptionFormatter.Format(ex, session.Config),
                ExecutedSql = sql
            };
        }
    }

    public string BuildCreateOrUpdateSql(DatabaseType dbType, UserManagementRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Username))
        {
            return "-- Enter a username or role name to preview the generated SQL script.";
        }

        if (!SupportsUserManagement(dbType))
        {
            return "-- SQLite is an embedded file-based database and does not support SQL users or GRANT permissions.";
        }

        return dbType switch
        {
            DatabaseType.MSSQL => BuildMssqlScript(req),
            DatabaseType.PostgreSQL => BuildPostgresScript(req),
            DatabaseType.MySQL => BuildMySqlScript(req),
            _ => string.Empty
        };
    }

    public string BuildDropUserSql(
        DatabaseType dbType,
        string principalName,
        string? host = "%",
        bool isRole = false,
        bool dropServerLogin = false,
        IEnumerable<string>? targetDatabases = null,
        string? activeDatabase = null)
    {
        if (string.IsNullOrWhiteSpace(principalName) || !SupportsUserManagement(dbType))
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        switch (dbType)
        {
            case DatabaseType.MSSQL:
            {
                string trimmedName = principalName.Trim();
                string qUser = QuoteSingleIdentifier(trimmedName, DatabaseType.MSSQL);
                var dbs = (targetDatabases ?? Array.Empty<string>())
                    .Where(d => !string.IsNullOrWhiteSpace(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (dbs.Count == 0 && !string.IsNullOrWhiteSpace(activeDatabase))
                {
                    dbs.Add(activeDatabase);
                }

                foreach (var db in dbs)
                {
                    sb.AppendLine($"USE {QuoteSingleIdentifier(db, DatabaseType.MSSQL)};");
                    sb.AppendLine(isRole
                        ? $"DROP ROLE IF EXISTS {qUser};"
                        : $"DROP USER IF EXISTS {qUser};");
                    sb.AppendLine("GO");
                }

                if (dropServerLogin && !isRole)
                {
                    sb.AppendLine("USE [master];");
                    sb.AppendLine($"IF EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'{EscapeLiteral(trimmedName)}')");
                    sb.AppendLine($"    DROP LOGIN {qUser};");
                    sb.AppendLine("GO");
                }

                if (!string.IsNullOrWhiteSpace(activeDatabase))
                {
                    sb.AppendLine($"USE {QuoteSingleIdentifier(activeDatabase, DatabaseType.MSSQL)};");
                }
                break;
            }
            case DatabaseType.PostgreSQL:
            {
                string qRole = QuoteSingleIdentifier(principalName, DatabaseType.PostgreSQL);
                sb.AppendLine($"REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA public FROM {qRole};");
                sb.AppendLine($"REVOKE ALL PRIVILEGES ON ALL SEQUENCES IN SCHEMA public FROM {qRole};");
                sb.AppendLine($"REVOKE ALL PRIVILEGES ON ALL FUNCTIONS IN SCHEMA public FROM {qRole};");
                sb.AppendLine($"DROP ROLE IF EXISTS {qRole};");
                break;
            }
            case DatabaseType.MySQL:
            {
                string h = string.IsNullOrWhiteSpace(host) ? "%" : host.Trim();
                sb.AppendLine($"DROP USER IF EXISTS '{EscapeMySqlLiteral(principalName.Trim())}'@'{EscapeMySqlLiteral(h)}';");
                sb.AppendLine("FLUSH PRIVILEGES;");
                break;
            }
        }

        return sb.ToString().Trim();
    }

    private static string BuildMssqlScript(UserManagementRequest req)
    {
        var sb = new StringBuilder();
        string qUser = QuoteSingleIdentifier(req.Username.Trim(), DatabaseType.MSSQL);
        string litUser = EscapeLiteral(req.Username.Trim());
        bool isRole = req.AccountKind == DatabaseAccountKind.RoleOnly;

        var dbs = req.TargetDatabases
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (dbs.Count == 0 && !string.IsNullOrWhiteSpace(req.ActiveConnectionDatabase))
        {
            dbs.Add(req.ActiveConnectionDatabase);
        }

        if (!isRole && req.CreateServerLogin)
        {
            sb.AppendLine("-- 1. Server Login");
            if (req.IsEditMode)
            {
                if (!string.IsNullOrEmpty(req.Password))
                {
                    sb.AppendLine($"IF EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'{litUser}')");
                    sb.AppendLine($"    ALTER LOGIN {qUser} WITH PASSWORD = N'{EscapeLiteral(req.Password)}';");
                }
                else
                {
                    sb.AppendLine($"-- Password unchanged for login {qUser}");
                }
            }
            else
            {
                string pwd = string.IsNullOrEmpty(req.Password) ? "ChangeMe!123" : req.Password;
                sb.AppendLine($"IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'{litUser}')");
                sb.AppendLine($"    CREATE LOGIN {qUser} WITH PASSWORD = N'{EscapeLiteral(pwd)}', CHECK_POLICY = OFF;");
            }
            sb.AppendLine("GO");
            sb.AppendLine();
        }

        var desiredRoles = new HashSet<string>(req.SelectedEngineRoles, StringComparer.OrdinalIgnoreCase);
        if (req.Preset == DatabaseAccessPreset.ReadOnly)
        {
            desiredRoles.Add("db_datareader");
        }
        else if (req.Preset == DatabaseAccessPreset.ReadWrite)
        {
            desiredRoles.Add("db_datareader");
            desiredRoles.Add("db_datawriter");
        }
        else if (req.Preset == DatabaseAccessPreset.DeveloperDdl)
        {
            desiredRoles.Add("db_datareader");
            desiredRoles.Add("db_datawriter");
            desiredRoles.Add("db_ddladmin");
        }
        else if (req.Preset == DatabaseAccessPreset.AdminOwner)
        {
            desiredRoles.Add("db_owner");
        }

        var standardRoles = new[]
        {
            "db_datareader", "db_datawriter", "db_ddladmin",
            "db_securityadmin", "db_backupoperator", "db_owner"
        };

        string schema = string.IsNullOrWhiteSpace(req.TargetSchema) ? "dbo" : req.TargetSchema.Trim();
        string qSchema = QuoteSingleIdentifier(schema, DatabaseType.MSSQL);

        foreach (var db in dbs)
        {
            string qDb = QuoteSingleIdentifier(db, DatabaseType.MSSQL);
            sb.AppendLine($"-- Database: {db}");
            sb.AppendLine($"USE {qDb};");

            if (isRole)
            {
                sb.AppendLine($"IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'{litUser}' AND type = 'R')");
                sb.AppendLine($"    CREATE ROLE {qUser};");
            }
            else
            {
                sb.AppendLine($"IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'{litUser}')");
                if (req.CreateServerLogin)
                {
                    sb.AppendLine($"    CREATE USER {qUser} FOR LOGIN {qUser} WITH DEFAULT_SCHEMA = {qSchema};");
                }
                else if (!string.IsNullOrEmpty(req.Password))
                {
                    sb.AppendLine($"    CREATE USER {qUser} WITH PASSWORD = N'{EscapeLiteral(req.Password)}', DEFAULT_SCHEMA = {qSchema};");
                    if (req.IsEditMode)
                    {
                        sb.AppendLine("ELSE");
                        sb.AppendLine($"    ALTER USER {qUser} WITH PASSWORD = N'{EscapeLiteral(req.Password)}';");
                    }
                }
                else
                {
                    sb.AppendLine($"    CREATE USER {qUser} WITHOUT LOGIN WITH DEFAULT_SCHEMA = {qSchema};");
                }
            }

            if (req.ScopeMode == PermissionScopeMode.EntireDatabase)
            {
                foreach (var role in desiredRoles)
                {
                    sb.AppendLine($"ALTER ROLE {QuoteSingleIdentifier(role, DatabaseType.MSSQL)} ADD MEMBER {qUser};");
                }

                if (req.IsEditMode && req.ReplaceExistingPermissions)
                {
                    foreach (var stdRole in standardRoles.Where(r => !desiredRoles.Contains(r)))
                    {
                        sb.AppendLine($"IF IS_ROLEMEMBER(N'{stdRole}', N'{litUser}') = 1");
                        sb.AppendLine($"    ALTER ROLE {QuoteSingleIdentifier(stdRole, DatabaseType.MSSQL)} DROP MEMBER {qUser};");
                    }
                }

                var directGrants = CollectMssqlObjectPrivileges(req, skipCoveredByRoles: req.Preset != DatabaseAccessPreset.Custom);
                if (directGrants.Count > 0)
                {
                    string grantList = string.Join(", ", directGrants);
                    string grantOpt = req.WithGrantOption ? " WITH GRANT OPTION" : string.Empty;
                    sb.AppendLine($"GRANT {grantList} ON SCHEMA::{qSchema} TO {qUser}{grantOpt};");
                }
            }
            else
            {
                if (req.IsEditMode && req.ReplaceExistingPermissions)
                {
                    foreach (var stdRole in standardRoles)
                    {
                        sb.AppendLine($"IF IS_ROLEMEMBER(N'{stdRole}', N'{litUser}') = 1");
                        sb.AppendLine($"    ALTER ROLE {QuoteSingleIdentifier(stdRole, DatabaseType.MSSQL)} DROP MEMBER {qUser};");
                    }
                }

                foreach (var tbl in req.TablePrivileges.Where(t => t.HasAny))
                {
                    var perms = new List<string>();
                    if (tbl.Select) perms.Add("SELECT");
                    if (tbl.Insert) perms.Add("INSERT");
                    if (tbl.Update) perms.Add("UPDATE");
                    if (tbl.Delete) perms.Add("DELETE");

                    string qTable = QuoteIdentifier(tbl.TableName.Contains('.') ? tbl.TableName : $"{schema}.{tbl.TableName}", DatabaseType.MSSQL);
                    string grantOpt = req.WithGrantOption ? " WITH GRANT OPTION" : string.Empty;
                    sb.AppendLine($"GRANT {string.Join(", ", perms)} ON OBJECT::{qTable} TO {qUser}{grantOpt};");
                }
            }

            sb.AppendLine("GO");
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(req.ActiveConnectionDatabase))
        {
            sb.AppendLine($"USE {QuoteSingleIdentifier(req.ActiveConnectionDatabase, DatabaseType.MSSQL)};");
        }

        return sb.ToString().Trim();
    }

    private static List<string> CollectMssqlObjectPrivileges(UserManagementRequest req, bool skipCoveredByRoles)
    {
        var list = new List<string>();
        if (req.AllowSelect && !skipCoveredByRoles) list.Add("SELECT");
        if (req.AllowInsert && !skipCoveredByRoles) list.Add("INSERT");
        if (req.AllowUpdate && !skipCoveredByRoles) list.Add("UPDATE");
        if (req.AllowDelete && !skipCoveredByRoles) list.Add("DELETE");
        if (req.AllowExecute) list.Add("EXECUTE");
        if (req.AllowReferences) list.Add("REFERENCES");
        if (req.AllowAlter && !skipCoveredByRoles) list.Add("ALTER");
        return list;
    }

    private static string BuildPostgresScript(UserManagementRequest req)
    {
        var sb = new StringBuilder();
        string qRole = QuoteSingleIdentifier(req.Username.Trim(), DatabaseType.PostgreSQL);
        bool isRoleOnly = req.AccountKind == DatabaseAccountKind.RoleOnly;

        bool isSuper = req.SelectedEngineRoles.Contains("SUPERUSER", StringComparer.OrdinalIgnoreCase);
        bool createDb = req.SelectedEngineRoles.Contains("CREATEDB", StringComparer.OrdinalIgnoreCase);
        bool createRole = req.SelectedEngineRoles.Contains("CREATEROLE", StringComparer.OrdinalIgnoreCase);
        bool replication = req.SelectedEngineRoles.Contains("REPLICATION", StringComparer.OrdinalIgnoreCase);
        bool bypassRls = req.SelectedEngineRoles.Contains("BYPASSRLS", StringComparer.OrdinalIgnoreCase);

        var roleAttrs = new List<string> { isRoleOnly ? "NOLOGIN" : "LOGIN" };
        if (req.IsEditMode)
        {
            roleAttrs.Add(isSuper ? "SUPERUSER" : "NOSUPERUSER");
            roleAttrs.Add(createDb ? "CREATEDB" : "NOCREATEDB");
            roleAttrs.Add(createRole ? "CREATEROLE" : "NOCREATEROLE");
            roleAttrs.Add(replication ? "REPLICATION" : "NOREPLICATION");
            roleAttrs.Add(bypassRls ? "BYPASSRLS" : "NOBYPASSRLS");
        }
        else
        {
            if (isSuper) roleAttrs.Add("SUPERUSER");
            if (createDb) roleAttrs.Add("CREATEDB");
            if (createRole) roleAttrs.Add("CREATEROLE");
            if (replication) roleAttrs.Add("REPLICATION");
            if (bypassRls) roleAttrs.Add("BYPASSRLS");
        }

        if (!isRoleOnly && !string.IsNullOrEmpty(req.Password))
        {
            roleAttrs.Add($"PASSWORD '{EscapeLiteral(req.Password)}'");
        }

        sb.AppendLine(req.IsEditMode
            ? $"ALTER ROLE {qRole} WITH {string.Join(" ", roleAttrs)};"
            : $"CREATE ROLE {qRole} WITH {string.Join(" ", roleAttrs)};");

        var dbs = req.TargetDatabases
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (dbs.Count == 0 && !string.IsNullOrWhiteSpace(req.ActiveConnectionDatabase))
        {
            dbs.Add(req.ActiveConnectionDatabase);
        }

        foreach (var db in dbs)
        {
            string qDb = QuoteSingleIdentifier(db, DatabaseType.PostgreSQL);
            sb.AppendLine(req.Preset == DatabaseAccessPreset.AdminOwner
                ? $"GRANT ALL PRIVILEGES ON DATABASE {qDb} TO {qRole};"
                : $"GRANT CONNECT ON DATABASE {qDb} TO {qRole};");
        }

        // Optional built-in server role memberships (e.g. pg_read_all_data)
        foreach (var roleName in req.SelectedEngineRoles)
        {
            if (roleName.StartsWith("pg_", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"GRANT {QuoteSingleIdentifier(roleName, DatabaseType.PostgreSQL)} TO {qRole};");
            }
        }

        string schema = string.IsNullOrWhiteSpace(req.TargetSchema) ? "public" : req.TargetSchema.Trim();
        string qSchema = QuoteSingleIdentifier(schema, DatabaseType.PostgreSQL);
        string grantOpt = req.WithGrantOption ? " WITH GRANT OPTION" : string.Empty;

        sb.AppendLine();
        sb.AppendLine($"-- Active database schema privileges ({req.ActiveConnectionDatabase})");

        if (req.ScopeMode == PermissionScopeMode.EntireDatabase)
        {
            if (req.IsEditMode && req.ReplaceExistingPermissions)
            {
                sb.AppendLine($"REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA {qSchema} FROM {qRole};");
                sb.AppendLine($"REVOKE ALL PRIVILEGES ON ALL SEQUENCES IN SCHEMA {qSchema} FROM {qRole};");
            }

            if (req.Preset == DatabaseAccessPreset.AdminOwner)
            {
                sb.AppendLine($"GRANT ALL PRIVILEGES ON SCHEMA {qSchema} TO {qRole}{grantOpt};");
                sb.AppendLine($"GRANT ALL PRIVILEGES ON ALL TABLES IN SCHEMA {qSchema} TO {qRole}{grantOpt};");
                sb.AppendLine($"GRANT ALL PRIVILEGES ON ALL SEQUENCES IN SCHEMA {qSchema} TO {qRole}{grantOpt};");
                sb.AppendLine($"GRANT ALL PRIVILEGES ON ALL FUNCTIONS IN SCHEMA {qSchema} TO {qRole}{grantOpt};");
                if (req.IncludeDefaultPrivileges)
                {
                    sb.AppendLine($"ALTER DEFAULT PRIVILEGES IN SCHEMA {qSchema} GRANT ALL PRIVILEGES ON TABLES TO {qRole}{grantOpt};");
                    sb.AppendLine($"ALTER DEFAULT PRIVILEGES IN SCHEMA {qSchema} GRANT ALL PRIVILEGES ON SEQUENCES TO {qRole}{grantOpt};");
                }
            }
            else
            {
                bool allowSchemaCreate = req.AllowCreate || req.Preset == DatabaseAccessPreset.DeveloperDdl;
                sb.AppendLine(allowSchemaCreate
                    ? $"GRANT USAGE, CREATE ON SCHEMA {qSchema} TO {qRole}{grantOpt};"
                    : $"GRANT USAGE ON SCHEMA {qSchema} TO {qRole}{grantOpt};");

                var tablePrivs = CollectStandardTablePrivileges(req);
                if (tablePrivs.Count > 0)
                {
                    string privCsv = string.Join(", ", tablePrivs);
                    sb.AppendLine($"GRANT {privCsv} ON ALL TABLES IN SCHEMA {qSchema} TO {qRole}{grantOpt};");

                    if (req.IncludeDefaultPrivileges)
                    {
                        sb.AppendLine($"ALTER DEFAULT PRIVILEGES IN SCHEMA {qSchema} GRANT {privCsv} ON TABLES TO {qRole}{grantOpt};");
                    }
                }

                if (req.AllowInsert || req.AllowUpdate)
                {
                    sb.AppendLine($"GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA {qSchema} TO {qRole}{grantOpt};");
                    if (req.IncludeDefaultPrivileges)
                    {
                        sb.AppendLine($"ALTER DEFAULT PRIVILEGES IN SCHEMA {qSchema} GRANT USAGE, SELECT ON SEQUENCES TO {qRole}{grantOpt};");
                    }
                }

                if (req.AllowExecute)
                {
                    sb.AppendLine($"GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA {qSchema} TO {qRole}{grantOpt};");
                    if (req.IncludeDefaultPrivileges)
                    {
                        sb.AppendLine($"ALTER DEFAULT PRIVILEGES IN SCHEMA {qSchema} GRANT EXECUTE ON FUNCTIONS TO {qRole}{grantOpt};");
                    }
                }
            }
        }
        else
        {
            sb.AppendLine($"GRANT USAGE ON SCHEMA {qSchema} TO {qRole};");
            if (req.IsEditMode && req.ReplaceExistingPermissions)
            {
                sb.AppendLine($"REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA {qSchema} FROM {qRole};");
            }

            foreach (var tbl in req.TablePrivileges.Where(t => t.HasAny))
            {
                var perms = new List<string>();
                if (tbl.Select) perms.Add("SELECT");
                if (tbl.Insert) perms.Add("INSERT");
                if (tbl.Update) perms.Add("UPDATE");
                if (tbl.Delete) perms.Add("DELETE");

                string qTable = QuoteIdentifier(tbl.TableName.Contains('.') ? tbl.TableName : $"{schema}.{tbl.TableName}", DatabaseType.PostgreSQL);
                sb.AppendLine($"GRANT {string.Join(", ", perms)} ON TABLE {qTable} TO {qRole}{grantOpt};");
            }
        }

        return sb.ToString().Trim();
    }

    private static string BuildMySqlScript(UserManagementRequest req)
    {
        var sb = new StringBuilder();
        string user = EscapeMySqlLiteral(req.Username.Trim());
        string host = EscapeMySqlLiteral(string.IsNullOrWhiteSpace(req.Host) ? "%" : req.Host.Trim());
        string account = $"'{user}'@'{host}'";

        if (req.IsEditMode)
        {
            if (!string.IsNullOrEmpty(req.Password))
            {
                sb.AppendLine($"ALTER USER {account} IDENTIFIED BY '{EscapeMySqlLiteral(req.Password)}';");
            }
        }
        else
        {
            string pwd = EscapeMySqlLiteral(req.Password ?? string.Empty);
            sb.AppendLine($"CREATE USER IF NOT EXISTS {account} IDENTIFIED BY '{pwd}';");
        }

        var dbs = req.TargetDatabases
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (dbs.Count == 0 && !string.IsNullOrWhiteSpace(req.ActiveConnectionDatabase))
        {
            dbs.Add(req.ActiveConnectionDatabase);
        }

        string grantOpt = req.WithGrantOption ? " WITH GRANT OPTION" : string.Empty;

        foreach (var db in dbs)
        {
            string qDb = QuoteSingleIdentifier(db, DatabaseType.MySQL);

            if (req.IsEditMode && req.ReplaceExistingPermissions)
            {
                sb.AppendLine($"REVOKE ALL PRIVILEGES ON {qDb}.* FROM {account};");
            }

            if (req.ScopeMode == PermissionScopeMode.EntireDatabase)
            {
                if (req.Preset == DatabaseAccessPreset.AdminOwner)
                {
                    sb.AppendLine($"GRANT ALL PRIVILEGES ON {qDb}.* TO {account}{grantOpt};");
                }
                else
                {
                    var privs = CollectMySqlPrivileges(req);
                    if (privs.Count > 0)
                    {
                        sb.AppendLine($"GRANT {string.Join(", ", privs)} ON {qDb}.* TO {account}{grantOpt};");
                    }
                }
            }
            else
            {
                foreach (var tbl in req.TablePrivileges.Where(t => t.HasAny))
                {
                    var perms = new List<string>();
                    if (tbl.Select) perms.Add("SELECT");
                    if (tbl.Insert) perms.Add("INSERT");
                    if (tbl.Update) perms.Add("UPDATE");
                    if (tbl.Delete) perms.Add("DELETE");

                    string cleanTable = tbl.TableName.Contains('.')
                        ? tbl.TableName.Split('.').Last()
                        : tbl.TableName;
                    string qTable = QuoteSingleIdentifier(cleanTable, DatabaseType.MySQL);
                    sb.AppendLine($"GRANT {string.Join(", ", perms)} ON {qDb}.{qTable} TO {account}{grantOpt};");
                }
            }
        }

        sb.AppendLine("FLUSH PRIVILEGES;");
        return sb.ToString().Trim();
    }

    private static List<string> CollectStandardTablePrivileges(UserManagementRequest req)
    {
        var list = new List<string>();
        if (req.AllowSelect) list.Add("SELECT");
        if (req.AllowInsert) list.Add("INSERT");
        if (req.AllowUpdate) list.Add("UPDATE");
        if (req.AllowDelete) list.Add("DELETE");
        if (req.AllowReferences) list.Add("REFERENCES");
        return list;
    }

    private static List<string> CollectMySqlPrivileges(UserManagementRequest req)
    {
        var list = new List<string>();
        if (req.AllowSelect)
        {
            list.Add("SELECT");
            list.Add("SHOW VIEW");
        }
        if (req.AllowInsert) list.Add("INSERT");
        if (req.AllowUpdate) list.Add("UPDATE");
        if (req.AllowDelete) list.Add("DELETE");
        if (req.AllowExecute) list.Add("EXECUTE");
        if (req.AllowCreate)
        {
            list.Add("CREATE");
            list.Add("CREATE VIEW");
        }
        if (req.AllowAlter) list.Add("ALTER");
        if (req.AllowDrop) list.Add("DROP");
        if (req.AllowIndex) list.Add("INDEX");
        if (req.AllowReferences) list.Add("REFERENCES");
        return list;
    }

    private static List<string> SplitSqlBatches(string sql, DatabaseType dbType)
    {
        if (dbType != DatabaseType.MSSQL)
        {
            return new List<string> { sql };
        }

        var parts = Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
    }

    private static async Task<List<DatabasePrincipalInfo>> GetMssqlPrincipalsAsync(OpenDatabaseSession session, CancellationToken ct)
    {
        const string sql = @"
SELECT 
    dp.name AS Name,
    dp.type_desc AS PrincipalType,
    CASE WHEN dp.type IN ('S', 'U', 'E', 'X') THEN 1 ELSE 0 END AS CanLogin,
    ISNULL(STRING_AGG(r.name, ','), '') AS Roles
FROM sys.database_principals dp
LEFT JOIN sys.database_role_members drm ON dp.principal_id = drm.member_principal_id
LEFT JOIN sys.database_principals r ON drm.role_principal_id = r.principal_id
WHERE dp.type IN ('S', 'U', 'R', 'E', 'X')
  AND dp.principal_id > 4
  AND dp.name NOT LIKE '##%##'
  AND dp.is_fixed_role = 0
GROUP BY dp.name, dp.type_desc, dp.type
ORDER BY CASE WHEN dp.type = 'R' THEN 1 ELSE 0 END, dp.name;";

        var list = new List<DatabasePrincipalInfo>();
        using var cmd = session.Connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 8;

        if (cmd is DbCommand dbCmd)
        {
            await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                string name = reader.GetString(0);
                string typeDesc = reader.IsDBNull(1) ? "USER" : reader.GetString(1);
                bool canLogin = !reader.IsDBNull(2) && Convert.ToInt32(reader.GetValue(2)) == 1;
                string rolesRaw = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                var roles = rolesRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

                list.Add(new DatabasePrincipalInfo
                {
                    Name = name,
                    PrincipalType = typeDesc.Contains("ROLE", StringComparison.OrdinalIgnoreCase) ? "Role" : "User",
                    CanLogin = canLogin,
                    IsSuperUserOrOwner = roles.Contains("db_owner", StringComparer.OrdinalIgnoreCase),
                    AssignedRoles = roles
                });
            }
        }
        return list;
    }

    private static async Task<List<DatabasePrincipalInfo>> GetPostgresPrincipalsAsync(OpenDatabaseSession session, CancellationToken ct)
    {
        const string sql = @"
SELECT 
    r.rolname,
    r.rolcanlogin,
    r.rolsuper,
    COALESCE(string_agg(m.rolname, ','), '') AS member_of
FROM pg_roles r
LEFT JOIN pg_auth_members am ON r.oid = am.member
LEFT JOIN pg_roles m ON am.roleid = m.oid
WHERE r.rolname NOT LIKE 'pg_%'
GROUP BY r.rolname, r.rolcanlogin, r.rolsuper
ORDER BY r.rolcanlogin DESC, r.rolname;";

        var list = new List<DatabasePrincipalInfo>();
        using var cmd = session.Connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 8;

        if (cmd is DbCommand dbCmd)
        {
            await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                string name = reader.GetString(0);
                bool canLogin = !reader.IsDBNull(1) && reader.GetBoolean(1);
                bool isSuper = !reader.IsDBNull(2) && reader.GetBoolean(2);
                string rolesRaw = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                var roles = rolesRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

                list.Add(new DatabasePrincipalInfo
                {
                    Name = name,
                    PrincipalType = canLogin ? "User" : "Role",
                    CanLogin = canLogin,
                    IsSuperUserOrOwner = isSuper,
                    AssignedRoles = roles
                });
            }
        }
        return list;
    }

    private static async Task<List<DatabasePrincipalInfo>> GetMySqlPrincipalsAsync(OpenDatabaseSession session, CancellationToken ct)
    {
        var list = new List<DatabasePrincipalInfo>();
        try
        {
            const string sql = @"
SELECT User, Host, Super_priv, account_locked
FROM mysql.user
WHERE User <> '' AND User NOT LIKE 'mysql.%'
ORDER BY User, Host;";

            using var cmd = session.Connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = 8;

            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    string user = reader.GetString(0);
                    string host = reader.IsDBNull(1) ? "%" : reader.GetString(1);
                    bool isSuper = !reader.IsDBNull(2) && string.Equals(reader.GetString(2), "Y", StringComparison.OrdinalIgnoreCase);
                    bool isLocked = !reader.IsDBNull(3) && string.Equals(reader.GetString(3), "Y", StringComparison.OrdinalIgnoreCase);

                    list.Add(new DatabasePrincipalInfo
                    {
                        Name = user,
                        Host = host,
                        PrincipalType = "User",
                        CanLogin = !isLocked,
                        IsLocked = isLocked,
                        IsSuperUserOrOwner = isSuper,
                        AssignedRoles = isSuper ? new List<string> { "SUPER" } : new List<string>()
                    });
                }
            }
            return list;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fallback when mysql.user system table is restricted for non-admin sessions
            using var fallbackCmd = session.Connection.CreateCommand();
            fallbackCmd.CommandText = "SELECT CURRENT_USER();";
            var val = fallbackCmd is DbCommand dbc
                ? await dbc.ExecuteScalarAsync(ct).ConfigureAwait(false)
                : fallbackCmd.ExecuteScalar();

            string current = val?.ToString() ?? session.Config.Username;
            var (parsedUser, parsedHost) = ParseMySqlCurrentUser(current);
            list.Add(new DatabasePrincipalInfo
            {
                Name = parsedUser,
                Host = parsedHost,
                PrincipalType = "Current User",
                CanLogin = true
            });
            return list;
        }
    }

    internal static (string User, string Host) ParseMySqlCurrentUser(string current)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            return (string.Empty, "%");
        }

        int lastAt = current.LastIndexOf('@');
        if (lastAt <= 0)
        {
            return (current.Trim(), "%");
        }

        string user = current[..lastAt].Trim();
        string host = current[(lastAt + 1)..].Trim();
        return (user, string.IsNullOrEmpty(host) ? "%" : host);
    }

    private static async Task<PrincipalPermissionSnapshot> GetMssqlPermissionsAsync(
        OpenDatabaseSession session,
        string principalName,
        CancellationToken ct)
    {
        string litUser = EscapeLiteral(principalName);
        var roles = new List<string>();
        var grants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rawLines = new List<string>();

        string roleSql = $@"
SELECT r.name
FROM sys.database_role_members drm
INNER JOIN sys.database_principals u ON drm.member_principal_id = u.principal_id
INNER JOIN sys.database_principals r ON drm.role_principal_id = r.principal_id
WHERE u.name = N'{litUser}';";

        using (var cmd = session.Connection.CreateCommand())
        {
            cmd.CommandText = roleSql;
            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    string r = reader.GetString(0);
                    roles.Add(r);
                    rawLines.Add($"ROLE: {r}");
                }
            }
        }

        string permSql = $@"
SELECT dp.permission_name, dp.state_desc, dp.class_desc
FROM sys.database_permissions dp
INNER JOIN sys.database_principals p ON dp.grantee_principal_id = p.principal_id
WHERE p.name = N'{litUser}' AND dp.state IN ('G', 'W');";

        using (var cmd = session.Connection.CreateCommand())
        {
            cmd.CommandText = permSql;
            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    string perm = reader.GetString(0);
                    grants.Add(perm);
                    rawLines.Add($"{reader.GetString(1)} {perm} ({reader.GetString(2)})");
                }
            }
        }

        if (roles.Contains("db_datareader", StringComparer.OrdinalIgnoreCase)) grants.Add("SELECT");
        if (roles.Contains("db_datawriter", StringComparer.OrdinalIgnoreCase))
        {
            grants.Add("INSERT");
            grants.Add("UPDATE");
            grants.Add("DELETE");
        }
        if (roles.Contains("db_ddladmin", StringComparer.OrdinalIgnoreCase))
        {
            grants.Add("CREATE");
            grants.Add("ALTER");
            grants.Add("DROP");
        }
        if (roles.Contains("db_owner", StringComparer.OrdinalIgnoreCase))
        {
            grants.UnionWith(new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "EXECUTE", "CREATE", "ALTER", "DROP", "INDEX", "REFERENCES" });
        }

        return new PrincipalPermissionSnapshot
        {
            Found = true,
            AssignedRoles = roles,
            GrantedPrivileges = grants,
            RawGrantLines = rawLines,
            IsSuperUser = roles.Contains("db_owner", StringComparer.OrdinalIgnoreCase),
            InferredPreset = InferPreset(roles, grants, DatabaseType.MSSQL)
        };
    }

    private static async Task<PrincipalPermissionSnapshot> GetPostgresPermissionsAsync(
        OpenDatabaseSession session,
        string principalName,
        CancellationToken ct)
    {
        string litUser = EscapeLiteral(principalName);
        var roles = new List<string>();
        var grants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rawLines = new List<string>();
        bool canLogin = true;
        bool isSuper = false;

        string attrSql = $@"
SELECT rolcanlogin, rolsuper, rolcreatedb, rolcreaterole, rolreplication, rolbypassrls
FROM pg_roles
WHERE rolname = '{litUser}';";

        using (var cmd = session.Connection.CreateCommand())
        {
            cmd.CommandText = attrSql;
            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    canLogin = reader.GetBoolean(0);
                    isSuper = reader.GetBoolean(1);
                    if (isSuper) roles.Add("SUPERUSER");
                    if (reader.GetBoolean(2)) roles.Add("CREATEDB");
                    if (reader.GetBoolean(3)) roles.Add("CREATEROLE");
                    if (reader.GetBoolean(4)) roles.Add("REPLICATION");
                    if (reader.GetBoolean(5)) roles.Add("BYPASSRLS");
                }
            }
        }

        string memSql = $@"
SELECT m.rolname
FROM pg_auth_members am
JOIN pg_roles r ON am.member = r.oid
JOIN pg_roles m ON am.roleid = m.oid
WHERE r.rolname = '{litUser}';";

        using (var cmd = session.Connection.CreateCommand())
        {
            cmd.CommandText = memSql;
            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    string m = reader.GetString(0);
                    roles.Add(m);
                    rawLines.Add($"MEMBER OF: {m}");
                }
            }
        }

        string grantSql = $@"
SELECT DISTINCT privilege_type
FROM information_schema.role_table_grants
WHERE grantee = '{litUser}';";

        using (var cmd = session.Connection.CreateCommand())
        {
            cmd.CommandText = grantSql;
            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    string p = reader.GetString(0);
                    grants.Add(p);
                    rawLines.Add($"TABLE GRANT: {p}");
                }
            }
        }

        if (isSuper)
        {
            grants.UnionWith(new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "EXECUTE", "CREATE", "ALTER", "DROP", "REFERENCES" });
        }
        else if (roles.Contains("pg_read_all_data", StringComparer.OrdinalIgnoreCase))
        {
            grants.Add("SELECT");
        }

        return new PrincipalPermissionSnapshot
        {
            Found = true,
            CanLogin = canLogin,
            IsSuperUser = isSuper,
            AssignedRoles = roles,
            GrantedPrivileges = grants,
            RawGrantLines = rawLines,
            InferredPreset = InferPreset(roles, grants, DatabaseType.PostgreSQL)
        };
    }

    private static async Task<PrincipalPermissionSnapshot> GetMySqlPermissionsAsync(
        OpenDatabaseSession session,
        string principalName,
        string host,
        CancellationToken ct)
    {
        var grants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rawLines = new List<string>();
        bool isSuper = false;
        int grantRowsRead = 0;

        string sql = $"SHOW GRANTS FOR '{EscapeMySqlLiteral(principalName.Trim())}'@'{EscapeMySqlLiteral(host.Trim())}';";
        try
        {
            using var cmd = session.Connection.CreateCommand();
            cmd.CommandText = sql;
            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    string line = reader.GetString(0);
                    rawLines.Add(line);
                    grantRowsRead++;
                    ParseMySqlGrantLine(line, grants, ref isSuper);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            rawLines.Add($"-- Could not inspect SHOW GRANTS: {ex.Message}");
        }

        return new PrincipalPermissionSnapshot
        {
            Found = grantRowsRead > 0,
            IsSuperUser = isSuper,
            GrantedPrivileges = grants,
            RawGrantLines = rawLines,
            InferredPreset = InferPreset(Array.Empty<string>(), grants, DatabaseType.MySQL)
        };
    }

    internal static void ParseMySqlGrantLine(string line, HashSet<string> grants, ref bool isSuper)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        var match = Regex.Match(line, @"^\s*GRANT\s+(?<privs>.+?)\s+ON\s+(?<target>.+?)\s+TO\b", RegexOptions.IgnoreCase);
        if (!match.Success) return;

        string privClause = match.Groups["privs"].Value;
        string targetClause = match.Groups["target"].Value.Trim();

        if (privClause.Contains("ALL PRIVILEGES", StringComparison.OrdinalIgnoreCase))
        {
            if (targetClause.Equals("*.*", StringComparison.Ordinal))
            {
                isSuper = true;
            }
            grants.Add("ALL PRIVILEGES");
            grants.UnionWith(new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "EXECUTE", "CREATE", "ALTER", "DROP", "INDEX", "REFERENCES" });
            return;
        }

        foreach (var key in new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "EXECUTE", "CREATE", "ALTER", "DROP", "INDEX", "REFERENCES" })
        {
            if (Regex.IsMatch(privClause, $@"\b{key}\b", RegexOptions.IgnoreCase))
            {
                grants.Add(key);
            }
        }
    }

    internal static DatabaseAccessPreset InferPreset(
        IReadOnlyCollection<string> roles,
        HashSet<string> grants,
        DatabaseType dbType)
    {
        if (roles.Contains("db_owner", StringComparer.OrdinalIgnoreCase) ||
            roles.Contains("SUPERUSER", StringComparer.OrdinalIgnoreCase) ||
            roles.Contains("SUPER", StringComparer.OrdinalIgnoreCase) ||
            grants.Contains("ALL PRIVILEGES") ||
            grants.Contains("CONTROL"))
        {
            return DatabaseAccessPreset.AdminOwner;
        }

        if (roles.Contains("db_ddladmin", StringComparer.OrdinalIgnoreCase) ||
            (grants.Contains("SELECT") && grants.Contains("INSERT") && (grants.Contains("CREATE") || grants.Contains("ALTER"))))
        {
            return DatabaseAccessPreset.DeveloperDdl;
        }

        if ((roles.Contains("db_datareader", StringComparer.OrdinalIgnoreCase) && roles.Contains("db_datawriter", StringComparer.OrdinalIgnoreCase)) ||
            (grants.Contains("SELECT") && grants.Contains("INSERT") && grants.Contains("UPDATE") && grants.Contains("DELETE")))
        {
            return DatabaseAccessPreset.ReadWrite;
        }

        if (roles.Contains("db_datareader", StringComparer.OrdinalIgnoreCase) ||
            (grants.Count == 1 && grants.Contains("SELECT")) ||
            (dbType == DatabaseType.PostgreSQL && roles.Contains("pg_read_all_data", StringComparer.OrdinalIgnoreCase) && !grants.Contains("INSERT")))
        {
            return DatabaseAccessPreset.ReadOnly;
        }

        return DatabaseAccessPreset.Custom;
    }
}
