using System;

namespace Quell.Services.DatabaseProviders;

public enum DatabaseType
{
    SQLite,
    PostgreSQL,
    MySQL,
    MSSQL
}

public static class DatabaseTypeExtensions
{
    public static DatabaseType Parse(string? value, DatabaseType defaultValue = DatabaseType.MSSQL)
    {
        if (TryParse(value, out var result))
        {
            return result;
        }
        return defaultValue;
    }

    public static bool TryParse(string? value, out DatabaseType result)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = DatabaseType.MSSQL;
            return false;
        }

        switch (value.Trim().ToUpperInvariant())
        {
            case "MSSQL":
            case "SQLSERVER":
            case "SQL SERVER":
                result = DatabaseType.MSSQL;
                return true;
            case "POSTGRESQL":
            case "POSTGRES":
            case "PG":
                result = DatabaseType.PostgreSQL;
                return true;
            case "MYSQL":
            case "MARIADB":
                result = DatabaseType.MySQL;
                return true;
            case "SQLITE":
                result = DatabaseType.SQLite;
                return true;
            default:
                result = DatabaseType.MSSQL;
                return false;
        }
    }

    public static string GetBadgeColor(this DatabaseType dbType) => dbType switch
    {
        DatabaseType.MSSQL => "#2563EB",
        DatabaseType.PostgreSQL => "#336791",
        DatabaseType.MySQL => "#00758F",
        DatabaseType.SQLite => "#003B57",
        _ => "#4B5563"
    };

    public static string ToDialectString(this DatabaseType dbType) => dbType switch
    {
        DatabaseType.MSSQL => "MSSQL",
        DatabaseType.PostgreSQL => "PostgreSQL",
        DatabaseType.MySQL => "MySQL",
        DatabaseType.SQLite => "SQLite",
        _ => "MSSQL"
    };
}

public enum ForeignKeyReferentialAction
{
    NoAction,
    Cascade,
    SetNull,
    SetDefault,
    Restrict
}

public static class ForeignKeyReferentialActionExtensions
{
    public static ForeignKeyReferentialAction Parse(
        string? value,
        ForeignKeyReferentialAction defaultValue = ForeignKeyReferentialAction.NoAction)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        return value.Trim().ToUpperInvariant().Replace('_', ' ') switch
        {
            "CASCADE" => ForeignKeyReferentialAction.Cascade,
            "SET NULL" => ForeignKeyReferentialAction.SetNull,
            "SET DEFAULT" => ForeignKeyReferentialAction.SetDefault,
            "RESTRICT" => ForeignKeyReferentialAction.Restrict,
            "NO ACTION" => ForeignKeyReferentialAction.NoAction,
            _ => defaultValue
        };
    }

    public static string ToSqlDisplay(this ForeignKeyReferentialAction action) => action switch
    {
        ForeignKeyReferentialAction.Cascade => "CASCADE",
        ForeignKeyReferentialAction.SetNull => "SET NULL",
        ForeignKeyReferentialAction.SetDefault => "SET DEFAULT",
        ForeignKeyReferentialAction.Restrict => "RESTRICT",
        ForeignKeyReferentialAction.NoAction => "NO ACTION",
        _ => "NO ACTION"
    };
}
