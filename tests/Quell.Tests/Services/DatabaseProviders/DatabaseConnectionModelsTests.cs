using Quell.Services.DatabaseProviders;

namespace Quell.Tests.Services.DatabaseProviders;

public class DatabaseConnectionModelsTests
{
    [Fact]
    public void ConnectionTestResult_DefaultsAndInit_WorkCorrectly()
    {
        var ex = new InvalidOperationException("boom");
        var res = new ConnectionTestResult
        {
            Success = true,
            Message = "OK",
            ServerVersion = "16.0",
            LatencyMs = 12,
            Exception = ex
        };

        Assert.True(res.Success);
        Assert.Equal("OK", res.Message);
        Assert.Equal("16.0", res.ServerVersion);
        Assert.Equal(12, res.LatencyMs);
        Assert.Same(ex, res.Exception);
    }

    [Fact]
    public void DatabaseConnectionConfig_ConnectionKeyAndDisplayName_HandleAllModes()
    {
        var withId = new DatabaseConnectionConfig { Id = 42, Server = "srv", Port = 5432, Database = "db" };
        Assert.Equal("id_42", withId.ConnectionKey);
        Assert.Equal("db", withId.DisplayName);

        var sqliteFile = new DatabaseConnectionConfig { DatabaseType = DatabaseType.SQLite, FilePath = @"C:\data\app.db" };
        Assert.Equal(@"sqlite_C:\data\app.db", sqliteFile.ConnectionKey);
        Assert.Equal("app.db", sqliteFile.DisplayName);

        var sqliteMem = new DatabaseConnectionConfig { DatabaseType = DatabaseType.SQLite, FilePath = "" };
        Assert.Equal(":memory:", sqliteMem.DisplayName);

        var serverNoDb = new DatabaseConnectionConfig { DatabaseType = DatabaseType.PostgreSQL, Server = "pg.local", Port = 5432, Database = "   " };
        Assert.Equal("pg.local", serverNoDb.DisplayName);
        Assert.Equal("PostgreSQL_pg.local_5432_   ", serverNoDb.ConnectionKey);
    }

    [Theory]
    [InlineData("MSSQL", true, DatabaseType.MSSQL)]
    [InlineData("sqlserver", true, DatabaseType.MSSQL)]
    [InlineData("SQL Server", true, DatabaseType.MSSQL)]
    [InlineData("PostgreSQL", true, DatabaseType.PostgreSQL)]
    [InlineData("postgres", true, DatabaseType.PostgreSQL)]
    [InlineData("PG", true, DatabaseType.PostgreSQL)]
    [InlineData("MySQL", true, DatabaseType.MySQL)]
    [InlineData("mariadb", true, DatabaseType.MySQL)]
    [InlineData("SQLite", true, DatabaseType.SQLite)]
    [InlineData("oracle", false, DatabaseType.MSSQL)]
    [InlineData("", false, DatabaseType.MSSQL)]
    [InlineData(null, false, DatabaseType.MSSQL)]
    public void DatabaseTypeExtensions_TryParseAndParse_WorkCorrectly(string? input, bool expectedOk, DatabaseType expected)
    {
        var ok = DatabaseTypeExtensions.TryParse(input, out var parsed);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expected, parsed);

        Assert.Equal(expectedOk ? expected : DatabaseType.SQLite, DatabaseTypeExtensions.Parse(input, DatabaseType.SQLite));
    }

    [Theory]
    [InlineData(DatabaseType.MSSQL, "#2563EB", "MSSQL")]
    [InlineData(DatabaseType.PostgreSQL, "#336791", "PostgreSQL")]
    [InlineData(DatabaseType.MySQL, "#00758F", "MySQL")]
    [InlineData(DatabaseType.SQLite, "#003B57", "SQLite")]
    public void DatabaseTypeExtensions_BadgeColorAndDialectString_MatchExpected(DatabaseType type, string color, string dialect)
    {
        Assert.Equal(color, type.GetBadgeColor());
        Assert.Equal(dialect, type.ToDialectString());
    }

    [Fact]
    public void TableMetadata_FullNameDisplayTypeAndFormattedRowCount_WorkCorrectly()
    {
        var tbl = new TableMetadata { SchemaName = "dbo", TableName = "Users", TableType = "BASE TABLE", RowCount = 1500 };
        Assert.Equal("dbo.Users", tbl.FullName);
        Assert.Equal("TABLE", tbl.DisplayType);
        Assert.True(tbl.IsTable);
        Assert.False(tbl.IsView);
        Assert.False(tbl.IsProcedure);
        Assert.Equal("1.5k", tbl.FormattedRowCount);

        var mainTbl = new TableMetadata { SchemaName = "main", TableName = "Notes", TableType = "VIEW", RowCount = 2_500_000 };
        Assert.Equal("Notes", mainTbl.FullName);
        Assert.Equal("VIEW", mainTbl.DisplayType);
        Assert.True(mainTbl.IsView);
        Assert.Equal("2.5m", mainTbl.FormattedRowCount);

        var proc = new TableMetadata { SchemaName = "", TableName = "sp_run", TableType = "FUNCTION", RowCount = -1 };
        Assert.Equal("sp_run", proc.FullName);
        Assert.Equal("PROC", proc.DisplayType);
        Assert.True(proc.IsProcedure);
        Assert.Equal(string.Empty, proc.FormattedRowCount);

        var small = new TableMetadata { TableName = "T", RowCount = 42 };
        Assert.Equal("42", small.FormattedRowCount);

        var nullRows = new TableMetadata { TableName = "T", RowCount = null };
        Assert.Equal(string.Empty, nullRows.FormattedRowCount);
    }

    [Fact]
    public void TargetDatabaseItem_ComputedPropertiesAndNotifications_WorkCorrectly()
    {
        var changed = new List<string?>();
        var item = new TargetDatabaseItem
        {
            DatabaseType = DatabaseType.PostgreSQL,
            Server = "pg.host",
            Port = 5432,
            DatabaseName = "analytics"
        };
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("#336791", item.BadgeColor);
        Assert.Equal("PostgreSQL", item.DialectTag);
        Assert.Equal("pg.host:5432", item.ServerSummary);
        Assert.Equal("analytics", item.FullDisplayName);
        Assert.Equal("analytics", item.ToString());

        item.DatabaseType = DatabaseType.SQLite;
        item.Server = @"C:\db\local.sqlite";
        item.DisplayName = "local.sqlite";

        Assert.Equal("SQLite", item.DialectTag);
        Assert.Equal("local.sqlite", item.ServerSummary);
        Assert.Equal("local.sqlite", item.FullDisplayName);
        Assert.Contains(nameof(TargetDatabaseItem.BadgeColor), changed);
        Assert.Contains(nameof(TargetDatabaseItem.DialectTag), changed);
        Assert.Contains(nameof(TargetDatabaseItem.ServerSummary), changed);
        Assert.Contains(nameof(TargetDatabaseItem.FullDisplayName), changed);

        item.IsLocalSqlite = true;
        Assert.Equal("Local SQLite", item.FullDisplayName);

        var switcher = new DatabaseSwitcherDbItem { Name = "master", IsCurrent = true };
        Assert.Equal("master", switcher.Name);
        Assert.True(switcher.IsCurrent);
    }

    [Fact]
    public void ColumnMetadata_FormattedDataType_FormatsLengthsPrecisionsAndFallbacks()
    {
        Assert.Equal("TEXT", new ColumnMetadata { DataType = "  " }.FormattedDataType);
        Assert.Equal("VARCHAR(50)", new ColumnMetadata { DataType = "VARCHAR(50)", MaxLength = 100 }.FormattedDataType);
        Assert.Equal("NVARCHAR(MAX)", new ColumnMetadata { DataType = "NVARCHAR", MaxLength = -1 }.FormattedDataType);
        Assert.Equal("NVARCHAR(120)", new ColumnMetadata { DataType = "NVARCHAR", MaxLength = 120 }.FormattedDataType);
        Assert.Equal("DECIMAL(18,2)", new ColumnMetadata { DataType = "DECIMAL", NumericPrecision = 18, NumericScale = 2 }.FormattedDataType);
        Assert.Equal("INT", new ColumnMetadata { DataType = "INT", NumericPrecision = 10, NumericScale = 0 }.FormattedDataType);
    }

    [Fact]
    public void TableSchemaDetail_LookupsNullGuardsAndToColumnTuples_WorkCaseInsensitively()
    {
        var cols = new List<ColumnMetadata>
        {
            new() { Ordinal = 1, Name = "Id", DataType = "INT", IsNullable = false, IsIdentity = true, IsPrimaryKey = true },
            new() { Ordinal = 2, Name = "RoleId", DataType = "INT", IsNullable = false, IsForeignKey = true },
            new() { Ordinal = 3, Name = "Name", DataType = "NVARCHAR", MaxLength = 100, IsNullable = true }
        };
        var fks = new List<ForeignKeyRelation>
        {
            new() { ColumnName = "RoleId", TargetTable = "Roles", TargetColumn = "Id", ConstraintName = "FK_Users_Roles" }
        };
        var idxs = new List<IndexMetadata>
        {
            new() { Name = "PK_Users", IsPrimaryKey = true, IsUnique = true, Columns = ["Id"] }
        };

        var detail = new TableSchemaDetail("MAIN", "Users", "TABLE", DatabaseType.SQLite, cols, ["Id"], fks, idxs, 100);

        Assert.Equal("Users", detail.FullName);
        Assert.Equal(100, detail.ApproximateRowCount);
        Assert.Single(detail.Indexes);
        Assert.NotNull(detail.GetColumn("id"));
        Assert.Null(detail.GetColumn("missing"));
        Assert.True(detail.IsColumnPrimaryKey("ID"));
        Assert.False(detail.IsColumnPrimaryKey("Name"));
        Assert.True(detail.IsColumnForeignKey("roleid"));
        Assert.Equal("Roles", detail.GetForeignKey("ROLEID")?.TargetTable);
        Assert.Equal("NVARCHAR(100)", detail.GetColumnDataType("name"));
        Assert.False(detail.IsColumnNullable("id"));
        Assert.True(detail.IsColumnNullable("name"));
        Assert.True(detail.IsColumnNullable("missing"));
        Assert.True(detail.IsColumnIdentity("id"));
        Assert.False(detail.IsColumnIdentity("missing"));

        var tuples = detail.ToColumnTuples();
        Assert.Equal(3, tuples.Count);
        Assert.Equal(("Name", "NVARCHAR(100)"), tuples[2]);

        var emptyFromNull = new TableSchemaDetail("dbo", "T", "TABLE", DatabaseType.MSSQL, null!, null!, null!);
        Assert.Empty(emptyFromNull.Columns);
        Assert.Empty(emptyFromNull.PrimaryKeyColumns);
        Assert.Empty(emptyFromNull.ForeignKeys);

        var snapshot = new DatabaseSchemaSnapshot
        {
            SessionKey = "k1",
            DatabaseName = "AppDb",
            DatabaseType = DatabaseType.SQLite,
            TableSchemas = new Dictionary<string, TableSchemaDetail>(StringComparer.OrdinalIgnoreCase)
            {
                ["Users"] = detail
            }
        };
        Assert.True(snapshot.TableSchemas.ContainsKey("users"));
    }
}
