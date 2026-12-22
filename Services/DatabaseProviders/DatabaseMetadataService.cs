using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Quell.Services.DatabaseProviders;

public sealed class DatabaseMetadataService
{
    private static DatabaseMetadataService? _instance;
    public static DatabaseMetadataService Instance => _instance ??= new DatabaseMetadataService();

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, TableSchemaDetail>> _tableCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, TableSchemaDetail>> _intellisenseColumnsCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, bool> _preloadedColumnSessions =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, byte> _inFlightColumnPreloads =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, List<TableMetadata>> _tablesListCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, List<TableMetadata>> _routinesCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, List<string>> _databasesCache =
        new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? IntelliSenseColumnsLoaded;

    private DatabaseMetadataService()
    {
        DatabaseSessionService.Instance.ConnectionChanged += OnConnectionChanged;
    }

    private void OnConnectionChanged()
    {
        var openKeys = new HashSet<string>(
            DatabaseSessionService.Instance.OpenSessions.Select(s => s.Key),
            StringComparer.OrdinalIgnoreCase);

        foreach (var key in _tableCache.Keys)
        {
            if (!openKeys.Contains(key))
            {
                InvalidateSession(key);
            }
        }
    }

    public void InvalidateTable(string tableName, string? sessionKey = null)
    {
        if (string.IsNullOrWhiteSpace(tableName)) return;

        string? resolvedKey = ResolveCacheSessionKey(sessionKey);
        if (string.IsNullOrEmpty(resolvedKey)) return;

        if (_tableCache.TryGetValue(resolvedKey, out var sessionTables))
        {
            var (schema, cleanTable) = ParseTableName(tableName);
            sessionTables.TryRemove(NormalizeCacheKey(schema, cleanTable), out _);
            sessionTables.TryRemove(cleanTable, out _);
        }

        if (_intellisenseColumnsCache.TryGetValue(resolvedKey, out var isTables))
        {
            var (schema, cleanTable) = ParseTableName(tableName);
            isTables.TryRemove(NormalizeCacheKey(schema, cleanTable), out _);
            isTables.TryRemove(cleanTable, out _);
        }
    }

    public void InvalidateSession(string? sessionKey = null)
    {
        string? resolvedKey = ResolveCacheSessionKey(sessionKey);
        if (string.IsNullOrEmpty(resolvedKey)) return;

        _tableCache.TryRemove(resolvedKey, out _);
        _intellisenseColumnsCache.TryRemove(resolvedKey, out _);
        _preloadedColumnSessions.TryRemove(resolvedKey, out _);
        _tablesListCache.TryRemove(resolvedKey, out _);
        _routinesCache.TryRemove(resolvedKey, out _);
        _databasesCache.TryRemove(resolvedKey, out _);
    }

    public void ClearAllCaches()
    {
        _tableCache.Clear();
        _intellisenseColumnsCache.Clear();
        _preloadedColumnSessions.Clear();
        _inFlightColumnPreloads.Clear();
        _tablesListCache.Clear();
        _routinesCache.Clear();
        _databasesCache.Clear();
    }

    public IReadOnlyList<TableMetadata> TryGetCachedTables(string? sessionKey = null)
    {
        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        if (!string.IsNullOrEmpty(cacheKey) && _tablesListCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.ToList();
        }
        return Array.Empty<TableMetadata>();
    }

    public bool HasPreloadedIntelliSenseColumns(string? sessionKey = null)
    {
        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        return !string.IsNullOrEmpty(cacheKey) && _preloadedColumnSessions.ContainsKey(cacheKey);
    }

    public async Task<List<TableMetadata>> GetTablesAsync(
        string? sessionKey = null,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        if (!forceRefresh && !string.IsNullOrEmpty(cacheKey) &&
            _tablesListCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.ToList();
        }

        var tables = await DatabaseSessionService.Instance
            .GetTablesAsync(sessionKey, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrEmpty(cacheKey) && tables.Count > 0)
        {
            _tablesListCache[cacheKey] = tables;
        }

        return tables;
    }

    public async Task<List<TableMetadata>> GetRoutinesAsync(
        string? sessionKey = null,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        if (!forceRefresh && !string.IsNullOrEmpty(cacheKey) &&
            _routinesCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.ToList();
        }

        var routines = await DatabaseSessionService.Instance
            .GetRoutinesAsync(sessionKey, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrEmpty(cacheKey) && routines.Count > 0)
        {
            _routinesCache[cacheKey] = routines;
        }

        return routines;
    }

    public async Task<List<string>> GetServerDatabasesAsync(
        string? sessionKey = null,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        if (!forceRefresh && !string.IsNullOrEmpty(cacheKey) &&
            _databasesCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.ToList();
        }

        var dbs = await DatabaseSessionService.Instance
            .GetServerDatabasesAsync(sessionKey, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrEmpty(cacheKey) && dbs.Count > 0)
        {
            _databasesCache[cacheKey] = dbs;
        }

        return dbs;
    }

    public TableSchemaDetail? TryGetCachedTableSchema(string tableName, string? sessionKey = null)
    {
        return LookupCachedSchemaInMap(_tableCache, tableName, sessionKey);
    }

    /// <summary>
    /// Fast IntelliSense lookup: checks full table schema cache first (includes FK/PK/Index metadata),
    /// then falls back to the lightweight bulk-preloaded column cache so columns appear instantaneously.
    /// </summary>
    public TableSchemaDetail? TryGetCachedIntelliSenseSchema(string tableName, string? sessionKey = null)
    {
        return LookupCachedSchemaInMap(_tableCache, tableName, sessionKey)
            ?? LookupCachedSchemaInMap(_intellisenseColumnsCache, tableName, sessionKey);
    }

    private static TableSchemaDetail? LookupCachedSchemaInMap(
        ConcurrentDictionary<string, ConcurrentDictionary<string, TableSchemaDetail>> cacheMap,
        string tableName,
        string? sessionKey)
    {
        if (string.IsNullOrWhiteSpace(tableName)) return null;

        var (schema, cleanTable) = ParseTableName(tableName);
        if (string.IsNullOrWhiteSpace(cleanTable)) return null;

        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        if (string.IsNullOrEmpty(cacheKey) || !cacheMap.TryGetValue(cacheKey, out var sessionTables))
        {
            return null;
        }

        string tableCacheKey = NormalizeCacheKey(schema, cleanTable);
        if (sessionTables.TryGetValue(tableCacheKey, out var cached))
        {
            return cached;
        }

        if (string.IsNullOrWhiteSpace(schema))
        {
            if (sessionTables.TryGetValue(cleanTable, out cached))
            {
                return cached;
            }
            return sessionTables.Values.FirstOrDefault(s =>
                s.TableName.Equals(cleanTable, StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    /// <summary>
    /// Ensures both the table list and bulk column metadata are warmed for instant IntelliSense on the given session.
    /// Safe to invoke concurrently; deduplicated per session.
    /// </summary>
    public async Task WarmSessionForIntelliSenseAsync(
        string? sessionKey = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            string? resolvedKey = ResolveCacheSessionKey(sessionKey);
            if (string.IsNullOrEmpty(resolvedKey)) return;

            var cachedTables = DatabaseSessionService.Instance.GetActiveCachedTables();
            if (cachedTables.Count == 0 || DatabaseSessionService.Instance.ActiveSession?.Key != resolvedKey)
            {
                await GetTablesAsync(resolvedKey, forceRefresh: false, cancellationToken).ConfigureAwait(false);
            }

            await PreloadIntelliSenseColumnsAsync(resolvedKey, forceRefresh: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseMetadataService] WarmSessionForIntelliSenseAsync error: {ex.Message}");
        }
    }

    /// <summary>
    /// Loads column names, data types, and primary-key flags for all tables in the active database
    /// in a single round-trip (MSSQL/PostgreSQL/MySQL) or fast local scan (SQLite) for instant IntelliSense.
    /// Does not overwrite the full _tableCache used by ER diagrams and FK inspectors.
    /// </summary>
    public async Task<int> PreloadIntelliSenseColumnsAsync(
        string? sessionKey = null,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        if (string.IsNullOrEmpty(cacheKey)) return 0;

        if (!forceRefresh && _preloadedColumnSessions.ContainsKey(cacheKey))
        {
            return _intellisenseColumnsCache.TryGetValue(cacheKey, out var existing)
                ? existing.Values.Distinct().Count()
                : 0;
        }

        if (!_inFlightColumnPreloads.TryAdd(cacheKey, 1))
        {
            return 0;
        }

        try
        {
            var (succeeded, groupedSchemas) = await DatabaseSessionService.Instance.ExecuteWithSessionAsync<(bool Succeeded, List<TableSchemaDetail> Schemas)>(
                cacheKey,
                async (session, ct) =>
                {
                    var list = await ExtractAllColumnsBulkAsync(session, ct).ConfigureAwait(false);
                    return (true, list);
                },
                fallback: (false, new List<TableSchemaDetail>()),
                cancellationToken).ConfigureAwait(false);

            if (succeeded)
            {
                if (groupedSchemas.Count > 0)
                {
                    var map = _intellisenseColumnsCache.GetOrAdd(
                        cacheKey,
                        _ => new ConcurrentDictionary<string, TableSchemaDetail>(StringComparer.OrdinalIgnoreCase));

                    foreach (var detail in groupedSchemas)
                    {
                        map[detail.FullName] = detail;
                        map[NormalizeCacheKey(detail.SchemaName, detail.TableName)] = detail;
                        // Only store bare name if no default-schema entry already occupies it
                        if (detail.SchemaName.Equals("dbo", StringComparison.OrdinalIgnoreCase) ||
                            detail.SchemaName.Equals("public", StringComparison.OrdinalIgnoreCase) ||
                            detail.SchemaName.Equals("main", StringComparison.OrdinalIgnoreCase) ||
                            !map.ContainsKey(detail.TableName))
                        {
                            map[detail.TableName] = detail;
                        }
                    }
                }

                _preloadedColumnSessions[cacheKey] = true;
                if (groupedSchemas.Count > 0)
                {
                    try
                    {
                        IntelliSenseColumnsLoaded?.Invoke(cacheKey);
                    }
                    catch { }
                }
            }

            return groupedSchemas.Count;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseMetadataService] PreloadIntelliSenseColumnsAsync error: {ex.Message}");
            return 0;
        }
        finally
        {
            _inFlightColumnPreloads.TryRemove(cacheKey, out _);
        }
    }

    private static async Task<List<TableSchemaDetail>> ExtractAllColumnsBulkAsync(
        OpenDatabaseSession session,
        CancellationToken cancellationToken)
    {
        var dbType = session.Config.DatabaseType;
        var grouped = new Dictionary<(string Schema, string Table), (List<ColumnMetadata> Columns, List<string> Pks)>();
        var keyComparer = new SchemaTableKeyComparer();
        grouped = new Dictionary<(string Schema, string Table), (List<ColumnMetadata> Columns, List<string> Pks)>(keyComparer);

        if (dbType == DatabaseType.SQLite)
        {
            var tableNames = new List<string>();
            using (var tblCmd = session.Connection.CreateCommand())
            {
                tblCmd.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%' ORDER BY name;";
                if (tblCmd is DbCommand dbTblCmd)
                {
                    await using var reader = await dbTblCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        string name = reader.GetString(0);
                        if (!string.IsNullOrWhiteSpace(name)) tableNames.Add(name);
                    }
                }
            }

            foreach (var tableName in tableNames)
            {
                var cols = new List<ColumnMetadata>();
                var pks = new List<string>();
                using var colCmd = session.Connection.CreateCommand();
                colCmd.CommandText = $"PRAGMA table_info('{EscapeSqlLiteral(tableName)}');";
                if (colCmd is DbCommand dbColCmd)
                {
                    await using var reader = await dbColCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    int ord = 1;
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        string colName = reader.GetString(1);
                        string colType = reader.IsDBNull(2) ? "TEXT" : reader.GetString(2);
                        if (string.IsNullOrWhiteSpace(colType)) colType = "TEXT";
                        bool notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                        bool isPk = !reader.IsDBNull(5) && reader.GetInt32(5) > 0;
                        if (isPk) pks.Add(colName);
                        cols.Add(new ColumnMetadata
                        {
                            Ordinal = ord++,
                            Name = colName,
                            DataType = colType,
                            IsNullable = !notNull && !isPk,
                            IsPrimaryKey = isPk
                        });
                    }
                }
                if (cols.Count > 0)
                {
                    grouped[("main", tableName)] = (cols, pks);
                }
            }
        }
        else
        {
            string primarySql = dbType switch
            {
                DatabaseType.MSSQL => @"
                    SELECT
                        c.TABLE_SCHEMA,
                        c.TABLE_NAME,
                        c.COLUMN_NAME,
                        c.DATA_TYPE,
                        c.CHARACTER_MAXIMUM_LENGTH,
                        c.NUMERIC_PRECISION,
                        c.NUMERIC_SCALE,
                        CASE WHEN pk.COLUMN_NAME IS NOT NULL THEN 1 ELSE 0 END AS IsPk
                    FROM INFORMATION_SCHEMA.COLUMNS c
                    LEFT JOIN (
                        SELECT DISTINCT kcu.TABLE_SCHEMA, kcu.TABLE_NAME, kcu.COLUMN_NAME
                        FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
                        INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                            ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
                           AND tc.TABLE_SCHEMA = kcu.TABLE_SCHEMA
                        WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY'
                    ) pk
                        ON pk.TABLE_SCHEMA = c.TABLE_SCHEMA
                       AND pk.TABLE_NAME = c.TABLE_NAME
                       AND pk.COLUMN_NAME = c.COLUMN_NAME
                    ORDER BY c.TABLE_SCHEMA, c.TABLE_NAME, c.ORDINAL_POSITION;",
                DatabaseType.PostgreSQL => @"
                    SELECT
                        c.table_schema,
                        c.table_name,
                        c.column_name,
                        c.data_type,
                        c.character_maximum_length,
                        c.numeric_precision,
                        c.numeric_scale,
                        CASE WHEN pk.column_name IS NOT NULL THEN 1 ELSE 0 END AS IsPk
                    FROM information_schema.columns c
                    LEFT JOIN (
                        SELECT DISTINCT kcu.table_schema, kcu.table_name, kcu.column_name
                        FROM information_schema.table_constraints tc
                        INNER JOIN information_schema.key_column_usage kcu
                            ON tc.constraint_name = kcu.constraint_name
                           AND tc.table_schema = kcu.table_schema
                        WHERE tc.constraint_type = 'PRIMARY KEY'
                    ) pk
                        ON pk.table_schema = c.table_schema
                       AND pk.table_name = c.table_name
                       AND pk.column_name = c.column_name
                    WHERE c.table_schema NOT IN ('pg_catalog', 'information_schema')
                    ORDER BY c.table_schema, c.table_name, c.ordinal_position;",
                DatabaseType.MySQL => @"
                    SELECT
                        TABLE_SCHEMA,
                        TABLE_NAME,
                        COLUMN_NAME,
                        DATA_TYPE,
                        CHARACTER_MAXIMUM_LENGTH,
                        NUMERIC_PRECISION,
                        NUMERIC_SCALE,
                        CASE WHEN COLUMN_KEY = 'PRI' THEN 1 ELSE 0 END AS IsPk
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_SCHEMA = DATABASE()
                    ORDER BY TABLE_NAME, ORDINAL_POSITION;",
                _ => string.Empty
            };

            string fallbackSql = dbType switch
            {
                DatabaseType.MSSQL => @"
                    SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, 0
                    FROM INFORMATION_SCHEMA.COLUMNS
                    ORDER BY TABLE_SCHEMA, TABLE_NAME, ORDINAL_POSITION;",
                DatabaseType.PostgreSQL => @"
                    SELECT table_schema, table_name, column_name, data_type, character_maximum_length, numeric_precision, numeric_scale, 0
                    FROM information_schema.columns
                    WHERE table_schema NOT IN ('pg_catalog', 'information_schema')
                    ORDER BY table_schema, table_name, ordinal_position;",
                _ => string.Empty
            };

            async Task ReadBulkAsync(string sql)
            {
                if (string.IsNullOrEmpty(sql)) return;
                using var cmd = session.Connection.CreateCommand();
                cmd.CommandText = sql;
                cmd.CommandTimeout = 10;
                if (cmd is DbCommand dbCmd)
                {
                    await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        string sch = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
                        string tbl = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                        string col = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                        if (string.IsNullOrWhiteSpace(tbl) || string.IsNullOrWhiteSpace(col)) continue;

                        string dt = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                        int? maxLen = reader.IsDBNull(4) ? null : SafeConvertInt(reader.GetValue(4));
                        int? numPrec = reader.IsDBNull(5) ? null : SafeConvertInt(reader.GetValue(5));
                        int? numScale = reader.IsDBNull(6) ? null : SafeConvertInt(reader.GetValue(6));
                        bool isPk = !reader.IsDBNull(7) && Convert.ToInt32(reader.GetValue(7)) != 0;

                        var key = (sch, tbl);
                        if (!grouped.TryGetValue(key, out var entry))
                        {
                            entry = (new List<ColumnMetadata>(), new List<string>());
                            grouped[key] = entry;
                        }

                        if (isPk && !entry.Pks.Contains(col, StringComparer.OrdinalIgnoreCase))
                        {
                            entry.Pks.Add(col);
                        }

                        entry.Columns.Add(new ColumnMetadata
                        {
                            Ordinal = entry.Columns.Count + 1,
                            Name = col,
                            DataType = dt,
                            MaxLength = maxLen,
                            NumericPrecision = numPrec,
                            NumericScale = numScale,
                            IsPrimaryKey = isPk
                        });
                    }
                }
            }

            try
            {
                await ReadBulkAsync(primarySql).ConfigureAwait(false);
            }
            catch
            {
                grouped.Clear();
                if (!string.IsNullOrEmpty(fallbackSql))
                {
                    await ReadBulkAsync(fallbackSql).ConfigureAwait(false);
                }
            }
        }

        var results = new List<TableSchemaDetail>(grouped.Count);
        foreach (var kvp in grouped)
        {
            if (kvp.Value.Columns.Count == 0) continue;
            results.Add(new TableSchemaDetail(
                kvp.Key.Schema,
                kvp.Key.Table,
                "TABLE",
                dbType,
                kvp.Value.Columns,
                kvp.Value.Pks,
                Array.Empty<ForeignKeyRelation>()));
        }

        return results;
    }

    private static int? SafeConvertInt(object? val)
    {
        if (val == null || val == DBNull.Value) return null;
        try
        {
            long n = Convert.ToInt64(val);
            if (n > int.MaxValue) return int.MaxValue;
            if (n < int.MinValue) return int.MinValue;
            return (int)n;
        }
        catch
        {
            return null;
        }
    }

    private sealed class SchemaTableKeyComparer : IEqualityComparer<(string Schema, string Table)>
    {
        public bool Equals((string Schema, string Table) x, (string Schema, string Table) y)
            => string.Equals(x.Schema, y.Schema, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(x.Table, y.Table, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Schema, string Table) obj)
            => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Schema ?? string.Empty),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Table ?? string.Empty));
    }

    public async Task<TableSchemaDetail?> GetTableSchemaAsync(
        string tableName,
        string? sessionKey = null,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName)) return null;

        var (schema, cleanTable) = ParseTableName(tableName);
        if (string.IsNullOrWhiteSpace(cleanTable)) return null;

        string? cacheKey = ResolveCacheSessionKey(sessionKey);
        string tableCacheKey = NormalizeCacheKey(schema, cleanTable);

        if (!forceRefresh && !string.IsNullOrEmpty(cacheKey) &&
            _tableCache.TryGetValue(cacheKey, out var sessionTables))
        {
            if (sessionTables.TryGetValue(tableCacheKey, out var cached) ||
                (string.IsNullOrWhiteSpace(schema) && sessionTables.TryGetValue(cleanTable, out cached)))
            {
                return cached;
            }
        }

        var detail = await DatabaseSessionService.Instance.ExecuteWithSessionAsync<TableSchemaDetail?>(
            sessionKey,
            async (session, ct) => await ExtractTableSchemaInternalAsync(session, schema, cleanTable, ct).ConfigureAwait(false),
            fallback: null,
            cancellationToken).ConfigureAwait(false);

        if (detail != null && detail.Columns.Count > 0 && !string.IsNullOrEmpty(cacheKey))
        {
            var cachedMap = _tableCache.GetOrAdd(cacheKey, _ => new ConcurrentDictionary<string, TableSchemaDetail>(StringComparer.OrdinalIgnoreCase));
            cachedMap[tableCacheKey] = detail;
            cachedMap[detail.FullName] = detail;
            if (string.IsNullOrWhiteSpace(schema))
            {
                cachedMap[cleanTable] = detail;
            }
        }

        return detail;
    }

    public async Task<DatabaseSchemaSnapshot?> GetDatabaseSchemaSnapshotAsync(
        string? sessionKey = null,
        bool forceRefresh = false,
        IProgress<(int Processed, int Total, string CurrentTable)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var session = !string.IsNullOrEmpty(sessionKey)
            ? DatabaseSessionService.Instance.OpenSessions.FirstOrDefault(s => s.Key.Equals(sessionKey, StringComparison.OrdinalIgnoreCase))
            : DatabaseSessionService.Instance.ActiveSession;

        if (session == null || session.Connection.State != ConnectionState.Open)
        {
            return null;
        }

        var tables = await GetTablesAsync(session.Key, forceRefresh, cancellationToken).ConfigureAwait(false);
        var routines = await GetRoutinesAsync(session.Key, forceRefresh, cancellationToken).ConfigureAwait(false);

        var schemas = new Dictionary<string, TableSchemaDetail>(StringComparer.OrdinalIgnoreCase);
        int total = tables.Count;
        int processed = 0;

        foreach (var table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var detail = await GetTableSchemaAsync(table.FullName, session.Key, forceRefresh, cancellationToken).ConfigureAwait(false);
            if (detail != null)
            {
                schemas[table.FullName] = detail;
            }
            processed++;
            progress?.Report((processed, total, table.FullName));
        }

        return new DatabaseSchemaSnapshot
        {
            SessionKey = session.Key,
            DatabaseName = session.Config.Database,
            DatabaseType = session.DatabaseType,
            ServerVersion = session.ServerVersion,
            ExtractedAtUtc = DateTime.UtcNow,
            Tables = tables,
            Routines = routines,
            TableSchemas = schemas
        };
    }

    private async Task<TableSchemaDetail?> ExtractTableSchemaInternalAsync(
        OpenDatabaseSession session,
        string? schema,
        string cleanTable,
        CancellationToken cancellationToken)
    {
        try
        {
            var dbType = session.Config.DatabaseType;
            string effectiveSchema = schema ?? dbType switch
            {
                DatabaseType.MSSQL => "dbo",
                DatabaseType.PostgreSQL => "public",
                DatabaseType.MySQL => session.Config.Database,
                _ => "main"
            };

            var columns = await ExtractColumnsAsync(session, schema, cleanTable, cancellationToken).ConfigureAwait(false);
            if (columns.Count == 0)
            {
                return null;
            }
            List<string> pks;
            try
            {
                pks = await ExtractPrimaryKeysAsync(session, schema, cleanTable, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseMetadataService] ExtractPrimaryKeysAsync warning for '{cleanTable}': {ex.Message}");
                pks = new List<string>();
            }

            List<ForeignKeyRelation> fks;
            try
            {
                fks = await ExtractForeignKeysAsync(session, schema, cleanTable, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseMetadataService] ExtractForeignKeysAsync warning for '{cleanTable}': {ex.Message}");
                fks = new List<ForeignKeyRelation>();
            }

            var indexes = await ExtractIndexesAsync(session, schema, cleanTable, cancellationToken).ConfigureAwait(false);

            var uniqueColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var idx in indexes)
            {
                if (idx.IsUnique && idx.Columns.Count == 1)
                {
                    uniqueColumns.Add(idx.Columns[0]);
                }
            }

            var fkMap = new Dictionary<string, ForeignKeyRelation>(StringComparer.OrdinalIgnoreCase);
            foreach (var fk in fks)
            {
                if (!string.IsNullOrWhiteSpace(fk.ColumnName) && !fkMap.ContainsKey(fk.ColumnName))
                {
                    fkMap[fk.ColumnName] = fk;
                }
            }

            for (int i = 0; i < columns.Count; i++)
            {
                var col = columns[i];
                int pkIndex = pks.FindIndex(p => p.Equals(col.Name, StringComparison.OrdinalIgnoreCase));
                if (pkIndex >= 0)
                {
                    col.IsPrimaryKey = true;
                    col.PrimaryKeyOrdinal = pkIndex + 1;
                }

                if (fkMap.TryGetValue(col.Name, out var fk))
                {
                    col.IsForeignKey = true;
                    col.ForeignKey = fk;
                }

                if (uniqueColumns.Contains(col.Name))
                {
                    col.IsUnique = true;
                }
            }

            long? approxRows = null;
            var cachedTables = DatabaseSessionService.Instance.GetActiveCachedTables();
            var matchedTable = cachedTables.FirstOrDefault(t =>
                t.TableName.Equals(cleanTable, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(schema) || t.SchemaName.Equals(schema, StringComparison.OrdinalIgnoreCase)));

            if (matchedTable != null)
            {
                effectiveSchema = matchedTable.SchemaName;
                approxRows = matchedTable.RowCount;
            }

            string tableType = matchedTable?.TableType ?? "TABLE";

            return new TableSchemaDetail(
                effectiveSchema,
                cleanTable,
                tableType,
                dbType,
                columns,
                pks,
                fks,
                indexes,
                approxRows);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseMetadataService] ExtractTableSchemaInternalAsync error for '{cleanTable}': {ex.Message}");
            return null;
        }
    }

    private static async Task<List<ColumnMetadata>> ExtractColumnsAsync(
        OpenDatabaseSession session,
        string? schema,
        string cleanTable,
        CancellationToken cancellationToken)
    {
        var list = new List<ColumnMetadata>();
        bool hasSchema = !string.IsNullOrWhiteSpace(schema);
        var dbType = session.Config.DatabaseType;

        if (dbType == DatabaseType.SQLite)
        {
            using var cmd = session.Connection.CreateCommand();
            cmd.CommandText = hasSchema && !schema!.Equals("main", StringComparison.OrdinalIgnoreCase)
                ? $"PRAGMA \"{schema.Replace("\"", "\"\"")}\".table_info('{EscapeSqlLiteral(cleanTable)}');"
                : $"PRAGMA table_info('{EscapeSqlLiteral(cleanTable)}');";

            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                int ord = 1;
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    string colName = reader.GetString(1);
                    string colType = reader.IsDBNull(2) ? "TEXT" : reader.GetString(2);
                    if (string.IsNullOrWhiteSpace(colType)) colType = "TEXT";
                    bool notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                    string? dflt = reader.IsDBNull(4) ? null : reader.GetValue(4)?.ToString();
                    bool isPk = !reader.IsDBNull(5) && reader.GetInt32(5) > 0;
                    bool isIdentity = isPk && colType.Equals("INTEGER", StringComparison.OrdinalIgnoreCase);

                    list.Add(new ColumnMetadata
                    {
                        Ordinal = ord++,
                        Name = colName,
                        DataType = colType,
                        IsNullable = !notNull && !isPk,
                        IsPrimaryKey = isPk,
                        IsIdentity = isIdentity,
                        DefaultValue = dflt
                    });
                }
            }
            return list;
        }

        if (dbType == DatabaseType.MSSQL)
        {
            try
            {
                using var cmd = session.Connection.CreateCommand();
                cmd.CommandText = $@"
                    SELECT
                        c.column_id,
                        c.name,
                        t.name,
                        CASE
                            WHEN t.name IN ('nvarchar', 'nchar') AND c.max_length > 0 THEN c.max_length / 2
                            WHEN t.name IN ('varchar', 'char', 'varbinary', 'binary', 'nvarchar', 'nchar') THEN c.max_length
                            ELSE NULL
                        END AS MaxLength,
                        CASE WHEN t.name IN ('decimal', 'numeric') THEN CAST(c.precision AS INT) ELSE NULL END AS NumPrecision,
                        CASE WHEN t.name IN ('decimal', 'numeric') THEN CAST(c.scale AS INT) ELSE NULL END AS NumScale,
                        c.is_nullable,
                        c.is_identity,
                        dc.definition,
                        CAST(ep.value AS NVARCHAR(500))
                    FROM sys.columns c
                    INNER JOIN sys.types t ON c.user_type_id = t.user_type_id
                    INNER JOIN sys.objects o ON c.object_id = o.object_id
                    INNER JOIN sys.schemas s ON o.schema_id = s.schema_id
                    LEFT JOIN sys.default_constraints dc ON c.default_object_id = dc.object_id
                    LEFT JOIN sys.extended_properties ep ON ep.major_id = c.object_id AND ep.minor_id = c.column_id AND ep.name = 'MS_Description'
                    WHERE o.name = '{EscapeSqlLiteral(cleanTable)}'
                      AND o.type IN ('U', 'V')
                      {(hasSchema ? $"AND s.name = '{EscapeSqlLiteral(schema!)}'" : "")}
                    ORDER BY c.column_id;";

                if (cmd is DbCommand dbCmd)
                {
                    await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    var seenColNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        string colName = reader.GetString(1);
                        if (!seenColNames.Add(colName)) continue;

                        list.Add(new ColumnMetadata
                        {
                            Ordinal = reader.IsDBNull(0) ? list.Count + 1 : Convert.ToInt32(reader.GetValue(0)),
                            Name = colName,
                            DataType = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            MaxLength = reader.IsDBNull(3) ? null : SafeConvertInt(reader.GetValue(3)),
                            NumericPrecision = reader.IsDBNull(4) ? null : SafeConvertInt(reader.GetValue(4)),
                            NumericScale = reader.IsDBNull(5) ? null : SafeConvertInt(reader.GetValue(5)),
                            IsNullable = reader.IsDBNull(6) || Convert.ToBoolean(reader.GetValue(6)),
                            IsIdentity = !reader.IsDBNull(7) && Convert.ToBoolean(reader.GetValue(7)),
                            DefaultValue = reader.IsDBNull(8) ? null : reader.GetValue(8)?.ToString(),
                            Description = reader.IsDBNull(9) ? null : reader.GetValue(9)?.ToString()
                        });
                    }
                    if (list.Count > 0) return list;
                }
            }
            catch
            {
                list.Clear();
            }

            // Fallback to INFORMATION_SCHEMA.COLUMNS
            using var fbCmd = session.Connection.CreateCommand();
            fbCmd.CommandText = $@"
                SELECT ORDINAL_POSITION, COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH,
                       NUMERIC_PRECISION, NUMERIC_SCALE, IS_NULLABLE, COLUMN_DEFAULT
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_NAME = '{EscapeSqlLiteral(cleanTable)}'
                  {(hasSchema ? $"AND TABLE_SCHEMA = '{EscapeSqlLiteral(schema!)}'" : "")}
                ORDER BY ORDINAL_POSITION;";

            if (fbCmd is DbCommand dbFbCmd)
            {
                await using var reader = await dbFbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    list.Add(new ColumnMetadata
                    {
                        Ordinal = reader.IsDBNull(0) ? list.Count + 1 : Convert.ToInt32(reader.GetValue(0)),
                        Name = reader.GetString(1),
                        DataType = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                        MaxLength = reader.IsDBNull(3) ? null : Convert.ToInt32(reader.GetValue(3)),
                        NumericPrecision = reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4)),
                        NumericScale = reader.IsDBNull(5) ? null : Convert.ToInt32(reader.GetValue(5)),
                        IsNullable = reader.IsDBNull(6) || reader.GetString(6).Equals("YES", StringComparison.OrdinalIgnoreCase),
                        DefaultValue = reader.IsDBNull(7) ? null : reader.GetValue(7)?.ToString()
                    });
                }
            }
            return list;
        }

        if (dbType == DatabaseType.PostgreSQL)
        {
            using var cmd = session.Connection.CreateCommand();
            cmd.CommandText = $@"
                SELECT
                    ordinal_position,
                    column_name,
                    data_type,
                    character_maximum_length,
                    numeric_precision,
                    numeric_scale,
                    is_nullable,
                    column_default,
                    is_identity
                FROM information_schema.columns
                WHERE LOWER(table_name) = '{EscapeSqlLiteral(cleanTable.ToLowerInvariant())}'
                  {(hasSchema ? $"AND LOWER(table_schema) = '{EscapeSqlLiteral(schema!.ToLowerInvariant())}'" : "AND table_schema NOT IN ('pg_catalog', 'information_schema')")}
                ORDER BY ordinal_position;";

            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    string? dflt = reader.IsDBNull(7) ? null : reader.GetValue(7)?.ToString();
                    bool isIdentity = (!reader.IsDBNull(8) && reader.GetString(8).Equals("YES", StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(dflt) && dflt.StartsWith("nextval(", StringComparison.OrdinalIgnoreCase));

                    list.Add(new ColumnMetadata
                    {
                        Ordinal = reader.IsDBNull(0) ? list.Count + 1 : Convert.ToInt32(reader.GetValue(0)),
                        Name = reader.GetString(1),
                        DataType = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                        MaxLength = reader.IsDBNull(3) ? null : Convert.ToInt32(reader.GetValue(3)),
                        NumericPrecision = reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4)),
                        NumericScale = reader.IsDBNull(5) ? null : Convert.ToInt32(reader.GetValue(5)),
                        IsNullable = reader.IsDBNull(6) || reader.GetString(6).Equals("YES", StringComparison.OrdinalIgnoreCase),
                        DefaultValue = dflt,
                        IsIdentity = isIdentity
                    });
                }
            }
            return list;
        }

        if (dbType == DatabaseType.MySQL)
        {
            using var cmd = session.Connection.CreateCommand();
            cmd.CommandText = $@"
                SELECT
                    ORDINAL_POSITION,
                    COLUMN_NAME,
                    DATA_TYPE,
                    CHARACTER_MAXIMUM_LENGTH,
                    NUMERIC_PRECISION,
                    NUMERIC_SCALE,
                    IS_NULLABLE,
                    COLUMN_DEFAULT,
                    EXTRA,
                    COLUMN_COMMENT
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = {(hasSchema ? $"'{EscapeSqlLiteral(schema!)}'" : "DATABASE()")}
                  AND TABLE_NAME = '{EscapeSqlLiteral(cleanTable)}'
                ORDER BY ORDINAL_POSITION;";

            if (cmd is DbCommand dbCmd)
            {
                await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    string extra = reader.IsDBNull(8) ? string.Empty : reader.GetString(8);
                    list.Add(new ColumnMetadata
                    {
                        Ordinal = reader.IsDBNull(0) ? list.Count + 1 : Convert.ToInt32(reader.GetValue(0)),
                        Name = reader.GetString(1),
                        DataType = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                        MaxLength = reader.IsDBNull(3) ? null : Convert.ToInt32(reader.GetValue(3)),
                        NumericPrecision = reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4)),
                        NumericScale = reader.IsDBNull(5) ? null : Convert.ToInt32(reader.GetValue(5)),
                        IsNullable = reader.IsDBNull(6) || reader.GetString(6).Equals("YES", StringComparison.OrdinalIgnoreCase),
                        DefaultValue = reader.IsDBNull(7) ? null : reader.GetValue(7)?.ToString(),
                        IsIdentity = extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase),
                        Description = reader.IsDBNull(9) ? null : reader.GetString(9)
                    });
                }
            }
        }

        return list;
    }

    private static async Task<List<string>> ExtractPrimaryKeysAsync(
        OpenDatabaseSession session,
        string? schema,
        string cleanTable,
        CancellationToken cancellationToken)
    {
        bool hasSchema = !string.IsNullOrWhiteSpace(schema);
        string sql = session.Config.DatabaseType switch
        {
            DatabaseType.MSSQL => $@"
                SELECT kcu.COLUMN_NAME
                FROM INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                WHERE OBJECTPROPERTY(OBJECT_ID(kcu.CONSTRAINT_SCHEMA + '.' + kcu.CONSTRAINT_NAME), 'IsPrimaryKey') = 1
                  AND kcu.TABLE_NAME = '{EscapeSqlLiteral(cleanTable)}'
                  {(hasSchema ? $"AND kcu.TABLE_SCHEMA = '{EscapeSqlLiteral(schema!)}'" : "")}
                ORDER BY kcu.ORDINAL_POSITION;",
            DatabaseType.PostgreSQL => $@"
                SELECT kcu.column_name
                FROM information_schema.table_constraints tc
                JOIN information_schema.key_column_usage kcu
                  ON tc.constraint_name = kcu.constraint_name
                 AND tc.table_schema = kcu.table_schema
                WHERE tc.constraint_type = 'PRIMARY KEY'
                  AND LOWER(tc.table_name) = '{EscapeSqlLiteral(cleanTable.ToLowerInvariant())}'
                  {(hasSchema ? $"AND LOWER(tc.table_schema) = '{EscapeSqlLiteral(schema!.ToLowerInvariant())}'" : "AND tc.table_schema NOT IN ('pg_catalog', 'information_schema')")}
                ORDER BY kcu.ordinal_position;",
            DatabaseType.MySQL => $@"
                SELECT COLUMN_NAME
                FROM INFORMATION_SCHEMA.KEY_COLUMN_USAGE
                WHERE CONSTRAINT_NAME = 'PRIMARY'
                  AND TABLE_SCHEMA = {(hasSchema ? $"'{EscapeSqlLiteral(schema!)}'" : "DATABASE()")}
                  AND TABLE_NAME = '{EscapeSqlLiteral(cleanTable)}'
                ORDER BY ORDINAL_POSITION;",
            _ => hasSchema && !schema!.Equals("main", StringComparison.OrdinalIgnoreCase)
                ? $"PRAGMA \"{schema.Replace("\"", "\"\"")}\".table_info('{EscapeSqlLiteral(cleanTable)}');"
                : $"PRAGMA table_info('{EscapeSqlLiteral(cleanTable)}');"
        };

        using var cmd = session.Connection.CreateCommand();
        cmd.CommandText = sql;
        var pks = new List<string>();

        if (cmd is DbCommand dbCmd)
        {
            await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (session.Config.DatabaseType == DatabaseType.SQLite)
            {
                var pkEntries = new List<(int Order, string Name)>();
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    int pkIndex = reader.GetInt32(5);
                    if (pkIndex > 0)
                    {
                        pkEntries.Add((pkIndex, reader.GetString(1)));
                    }
                }
                pks.AddRange(pkEntries.OrderBy(e => e.Order).Select(e => e.Name));
            }
            else
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    pks.Add(reader.GetString(0));
                }
            }
        }

        return pks;
    }

    private static async Task<List<ForeignKeyRelation>> ExtractForeignKeysAsync(
        OpenDatabaseSession session,
        string? schema,
        string cleanTable,
        CancellationToken cancellationToken)
    {
        bool hasSchema = !string.IsNullOrWhiteSpace(schema);
        var results = new List<ForeignKeyRelation>();

        if (session.Config.DatabaseType == DatabaseType.SQLite)
        {
            var rawEntries = new List<(string ColumnName, string TargetTable, string? TargetColumn)>();
            using (var cmd = session.Connection.CreateCommand())
            {
                cmd.CommandText = hasSchema && !schema!.Equals("main", StringComparison.OrdinalIgnoreCase)
                    ? $"PRAGMA \"{schema.Replace("\"", "\"\"")}\".foreign_key_list('{EscapeSqlLiteral(cleanTable)}');"
                    : $"PRAGMA foreign_key_list('{EscapeSqlLiteral(cleanTable)}');";
                if (cmd is DbCommand dbCmd)
                {
                    await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        string targetTable = reader.GetString(2);
                        string fromCol = reader.GetString(3);
                        string? toCol = reader.IsDBNull(4) ? null : reader.GetString(4);
                        rawEntries.Add((fromCol, targetTable, toCol));
                    }
                }
            }

            foreach (var entry in rawEntries)
            {
                string resolvedTargetCol = entry.TargetColumn ?? string.Empty;
                if (string.IsNullOrWhiteSpace(resolvedTargetCol))
                {
                    using var pkCmd = session.Connection.CreateCommand();
                    pkCmd.CommandText = $"PRAGMA table_info('{EscapeSqlLiteral(entry.TargetTable)}');";
                    if (pkCmd is DbCommand dbPkCmd)
                    {
                        await using var pkReader = await dbPkCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        while (await pkReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            if (pkReader.GetInt32(5) > 0)
                            {
                                resolvedTargetCol = pkReader.GetString(1);
                                break;
                            }
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(resolvedTargetCol))
                {
                    results.Add(new ForeignKeyRelation
                    {
                        ColumnName = entry.ColumnName,
                        TargetTable = entry.TargetTable,
                        TargetColumn = resolvedTargetCol
                    });
                }
            }
            return results;
        }

        string sql = session.Config.DatabaseType switch
        {
            DatabaseType.MSSQL => $@"
                SELECT
                    col.name AS ColumnName,
                    CASE WHEN ref_sch.name = 'dbo' THEN ref_tab.name ELSE ref_sch.name + '.' + ref_tab.name END AS TargetTable,
                    ref_col.name AS TargetColumn,
                    fk.name AS ConstraintName
                FROM sys.foreign_keys fk
                INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
                INNER JOIN sys.tables tab ON tab.object_id = fk.parent_object_id
                INNER JOIN sys.schemas sch ON sch.schema_id = tab.schema_id
                INNER JOIN sys.columns col ON col.object_id = fkc.parent_object_id AND col.column_id = fkc.parent_column_id
                INNER JOIN sys.tables ref_tab ON ref_tab.object_id = fk.referenced_object_id
                INNER JOIN sys.schemas ref_sch ON ref_sch.schema_id = ref_tab.schema_id
                INNER JOIN sys.columns ref_col ON ref_col.object_id = fkc.referenced_object_id AND ref_col.column_id = fkc.referenced_column_id
                WHERE tab.name = '{EscapeSqlLiteral(cleanTable)}'
                  {(hasSchema ? $"AND sch.name = '{EscapeSqlLiteral(schema!)}'" : "")};",
            DatabaseType.PostgreSQL => $@"
                SELECT
                    kcu.column_name AS ColumnName,
                    CASE WHEN ccu.table_schema = 'public' THEN ccu.table_name ELSE ccu.table_schema || '.' || ccu.table_name END AS TargetTable,
                    ccu.column_name AS TargetColumn,
                    tc.constraint_name AS ConstraintName
                FROM information_schema.table_constraints AS tc
                JOIN information_schema.key_column_usage AS kcu
                  ON tc.constraint_name = kcu.constraint_name
                  AND tc.table_schema = kcu.table_schema
                JOIN information_schema.constraint_column_usage AS ccu
                  ON ccu.constraint_name = tc.constraint_name
                  AND ccu.constraint_schema = tc.constraint_schema
                WHERE tc.constraint_type = 'FOREIGN KEY'
                  AND LOWER(tc.table_name) = '{EscapeSqlLiteral(cleanTable.ToLowerInvariant())}'
                  {(hasSchema ? $"AND LOWER(tc.table_schema) = '{EscapeSqlLiteral(schema!.ToLowerInvariant())}'" : "AND tc.table_schema NOT IN ('pg_catalog', 'information_schema')")};",
            DatabaseType.MySQL => $@"
                SELECT
                    COLUMN_NAME AS ColumnName,
                    REFERENCED_TABLE_NAME AS TargetTable,
                    REFERENCED_COLUMN_NAME AS TargetColumn,
                    CONSTRAINT_NAME AS ConstraintName
                FROM INFORMATION_SCHEMA.KEY_COLUMN_USAGE
                WHERE TABLE_SCHEMA = {(hasSchema ? $"'{EscapeSqlLiteral(schema!)}'" : "DATABASE()")}
                  AND REFERENCED_TABLE_NAME IS NOT NULL
                  AND TABLE_NAME = '{EscapeSqlLiteral(cleanTable)}';",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(sql)) return results;

        using var fkCmd = session.Connection.CreateCommand();
        fkCmd.CommandText = sql;
        if (fkCmd is DbCommand dbFkCmd)
        {
            await using var reader = await dbFkCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                results.Add(new ForeignKeyRelation
                {
                    ColumnName = reader.GetString(0),
                    TargetTable = reader.GetString(1),
                    TargetColumn = reader.GetString(2),
                    ConstraintName = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
                });
            }
        }

        return results;
    }

    private static async Task<List<IndexMetadata>> ExtractIndexesAsync(
        OpenDatabaseSession session,
        string? schema,
        string cleanTable,
        CancellationToken cancellationToken)
    {
        var indexes = new List<IndexMetadata>();
        bool hasSchema = !string.IsNullOrWhiteSpace(schema);

        try
        {
            if (session.Config.DatabaseType == DatabaseType.SQLite)
            {
                var rawIdx = new List<(string Name, bool IsUnique, bool IsPk)>();
                using (var cmd = session.Connection.CreateCommand())
                {
                    cmd.CommandText = hasSchema && !schema!.Equals("main", StringComparison.OrdinalIgnoreCase)
                        ? $"PRAGMA \"{schema.Replace("\"", "\"\"")}\".index_list('{EscapeSqlLiteral(cleanTable)}');"
                        : $"PRAGMA index_list('{EscapeSqlLiteral(cleanTable)}');";
                    if (cmd is DbCommand dbCmd)
                    {
                        await using var reader = await dbCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            string name = reader.GetString(1);
                            bool isUnique = !reader.IsDBNull(2) && reader.GetInt32(2) != 0;
                            string origin = reader.FieldCount > 3 && !reader.IsDBNull(3) ? reader.GetString(3) : string.Empty;
                            rawIdx.Add((name, isUnique, origin.Equals("pk", StringComparison.OrdinalIgnoreCase)));
                        }
                    }
                }

                foreach (var idx in rawIdx)
                {
                    var cols = new List<string>();
                    using var colCmd = session.Connection.CreateCommand();
                    colCmd.CommandText = hasSchema && !schema!.Equals("main", StringComparison.OrdinalIgnoreCase)
                        ? $"PRAGMA \"{schema.Replace("\"", "\"\"")}\".index_info('{EscapeSqlLiteral(idx.Name)}');"
                        : $"PRAGMA index_info('{EscapeSqlLiteral(idx.Name)}');";
                    if (colCmd is DbCommand dbColCmd)
                    {
                        await using var reader = await dbColCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            if (!reader.IsDBNull(2))
                            {
                                cols.Add(reader.GetString(2));
                            }
                        }
                    }

                    indexes.Add(new IndexMetadata
                    {
                        Name = idx.Name,
                        IsUnique = idx.IsUnique,
                        IsPrimaryKey = idx.IsPk,
                        Columns = cols
                    });
                }
                return indexes;
            }

            string sql = session.Config.DatabaseType switch
            {
                DatabaseType.MSSQL => $@"
                    SELECT i.name, i.is_unique, i.is_primary_key, c.name
                    FROM sys.indexes i
                    INNER JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                    INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
                    INNER JOIN sys.tables t ON i.object_id = t.object_id
                    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
                    WHERE t.name = '{EscapeSqlLiteral(cleanTable)}'
                      {(hasSchema ? $"AND s.name = '{EscapeSqlLiteral(schema!)}'" : "")}
                      AND i.name IS NOT NULL
                      AND ic.is_included_column = 0
                    ORDER BY i.name, ic.key_ordinal;",
                DatabaseType.PostgreSQL => $@"
                    SELECT i.relname, ix.indisunique, ix.indisprimary, a.attname
                    FROM pg_class t
                    JOIN pg_namespace n ON n.oid = t.relnamespace
                    JOIN pg_index ix ON t.oid = ix.indrelid
                    JOIN pg_class i ON i.oid = ix.indexrelid
                    JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = ANY(ix.indkey)
                    WHERE LOWER(t.relname) = '{EscapeSqlLiteral(cleanTable.ToLowerInvariant())}'
                      {(hasSchema ? $"AND LOWER(n.nspname) = '{EscapeSqlLiteral(schema!.ToLowerInvariant())}'" : "AND n.nspname NOT IN ('pg_catalog', 'information_schema')")}
                    ORDER BY i.relname;",
                DatabaseType.MySQL => $@"
                    SELECT INDEX_NAME, (NON_UNIQUE = 0) AS IsUnique, (INDEX_NAME = 'PRIMARY') AS IsPk, COLUMN_NAME
                    FROM INFORMATION_SCHEMA.STATISTICS
                    WHERE TABLE_SCHEMA = {(hasSchema ? $"'{EscapeSqlLiteral(schema!)}'" : "DATABASE()")}
                      AND TABLE_NAME = '{EscapeSqlLiteral(cleanTable)}'
                    ORDER BY INDEX_NAME, SEQ_IN_INDEX;",
                _ => string.Empty
            };

            if (string.IsNullOrEmpty(sql)) return indexes;

            using var idxCmd = session.Connection.CreateCommand();
            idxCmd.CommandText = sql;
            if (idxCmd is DbCommand dbIdxCmd)
            {
                var grouped = new Dictionary<string, IndexMetadata>(StringComparer.OrdinalIgnoreCase);
                await using var reader = await dbIdxCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    string idxName = reader.GetString(0);
                    bool isUnique = !reader.IsDBNull(1) && Convert.ToBoolean(reader.GetValue(1));
                    bool isPk = !reader.IsDBNull(2) && Convert.ToBoolean(reader.GetValue(2));
                    string colName = reader.GetString(3);

                    if (!grouped.TryGetValue(idxName, out var meta))
                    {
                        meta = new IndexMetadata
                        {
                            Name = idxName,
                            IsUnique = isUnique,
                            IsPrimaryKey = isPk
                        };
                        grouped[idxName] = meta;
                        indexes.Add(meta);
                    }
                    meta.Columns.Add(colName);
                }
            }
        }
        catch
        {
            // Non-fatal: some restricted accounts cannot read index metadata
        }

        return indexes;
    }

    private static string? ResolveCacheSessionKey(string? sessionKey)
    {
        if (!string.IsNullOrWhiteSpace(sessionKey)) return sessionKey;
        return DatabaseSessionService.Instance.ActiveSession?.Key;
    }

    private static string NormalizeCacheKey(string? schema, string table)
        => string.IsNullOrWhiteSpace(schema) ? table : $"{schema}.{table}";

    internal static (string? Schema, string Table) ParseTableName(string tableName)
    {
        var parts = tableName
            .Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim().Trim('[', ']', '"', '`'))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToArray();

        if (parts.Length >= 2)
        {
            return (parts[^2], parts[^1]);
        }

        return (null, parts.Length == 1 ? parts[0] : tableName.Trim().Trim('[', ']', '"', '`'));
    }

    private static string EscapeSqlLiteral(string value) => value.Replace("'", "''");
}
