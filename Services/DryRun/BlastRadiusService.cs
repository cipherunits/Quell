using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Quell.Services.DatabaseProviders;
using Quell.Services.DemoData;
using Quell.ViewModels;

namespace Quell.Services.DryRun;

public enum DryRunSeverity
{
    Safe,
    Warning,
    Destructive,
    Blocked
}

public enum DryRunRowDiffKind
{
    Modified,
    Deleted,
    Added,
    CascadeImpacted
}

public enum BlastRadiusImpactRole
{
    Primary,
    Cascade,
    SetNull,
    SetDefault,
    NoAction,
    Blocked
}

public static class BlastRadiusImpactRoleExtensions
{
    public static string ToDisplayLabel(this BlastRadiusImpactRole role) => role switch
    {
        BlastRadiusImpactRole.Primary => "PRIMARY",
        BlastRadiusImpactRole.Cascade => "CASCADE",
        BlastRadiusImpactRole.SetNull => "SET NULL",
        BlastRadiusImpactRole.SetDefault => "SET DEFAULT",
        BlastRadiusImpactRole.NoAction => "NO ACTION",
        BlastRadiusImpactRole.Blocked => "BLOCKED",
        _ => "PRIMARY"
    };
}

public sealed class DryRunDiffCell
{
    public string ColumnName { get; init; } = string.Empty;
    public string BeforeValue { get; init; } = string.Empty;
    public string AfterValue { get; init; } = string.Empty;
    public bool IsChanged { get; init; }
}

public sealed class DryRunDiffRow
{
    public int RowIndex { get; init; }
    public DryRunRowDiffKind DiffKind { get; init; }
    public string DiffKindLabel => DiffKind switch
    {
        DryRunRowDiffKind.Added => "ADDED",
        DryRunRowDiffKind.Deleted => "DELETED",
        DryRunRowDiffKind.Modified => "MODIFIED",
        DryRunRowDiffKind.CascadeImpacted => "CASCADE",
        _ => "CHANGED"
    };
    public string PrimaryKeyDisplay { get; init; } = string.Empty;
    public Dictionary<string, DryRunDiffCell> Cells { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public QueryResultRow? BeforeRow { get; init; }
    public QueryResultRow? AfterRow { get; init; }
}

public sealed class TableImpactSummary
{
    public string TableName { get; init; } = string.Empty;
    public bool IsPrimaryTarget { get; init; }
    public BlastRadiusImpactRole ImpactRole { get; init; } = BlastRadiusImpactRole.Primary;
    public DmlOperationKind OperationKind { get; init; } = DmlOperationKind.Unknown;
    public ForeignKeyReferentialAction? ReferentialAction { get; init; }
    public string ParentTable { get; init; } = string.Empty;
    public string ForeignKeyColumn { get; init; } = string.Empty;
    public string TargetColumn { get; init; } = string.Empty;
    public int AffectedRowCount { get; init; }
    public List<string> Columns { get; init; } = new();
    public List<DryRunDiffRow> DiffRows { get; init; } = new();
}

public sealed class BlastRadiusReport
{
    public bool Success { get; init; }
    public bool IsNoLockEstimate { get; init; }
    public bool IsPendingTransaction { get; set; }
    public bool IsCommitted { get; set; }
    public bool IsRolledBack { get; set; }
    public string Sql { get; init; } = string.Empty;
    public string SessionKey { get; init; } = string.Empty;
    public string DatabaseName { get; init; } = string.Empty;
    public DatabaseType DatabaseType { get; init; } = DatabaseType.MSSQL;
    public string TargetTable { get; init; } = string.Empty;
    public DmlOperationKind OperationKind { get; init; } = DmlOperationKind.Unknown;
    public DryRunSeverity Severity { get; init; } = DryRunSeverity.Safe;
    public string Headline { get; init; } = string.Empty;
    public string DetailsMessage { get; init; } = string.Empty;
    public string ExecutionTime { get; init; } = "0 ms";
    public List<string> Warnings { get; init; } = new();
    public List<TableImpactSummary> ImpactedTables { get; init; } = new();
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Executes Dry Run previews (either inside a real uncommitted database transaction or
/// via read-only No-Lock pre-flight SELECTs) and calculates downstream FK cascade blast radius
/// using DiagramCacheService / GetForeignKeyRelationsAsync.
/// </summary>
public class BlastRadiusService
{
    private static readonly Lazy<BlastRadiusService> _instance = new(() => new BlastRadiusService());
    public static BlastRadiusService Instance => _instance.Value;

    private sealed record ChildForeignKeyEdge(
        string ChildTable,
        string ChildColumn,
        string ParentTable,
        string ParentColumn,
        ForeignKeyReferentialAction DeleteRule,
        ForeignKeyReferentialAction UpdateRule);

    private BlastRadiusService() { }

    public async Task<BlastRadiusReport> ExecuteDryRunAsync(
        string sql,
        string? sessionKey,
        string databaseName,
        DatabaseType dbType,
        bool noLockEstimate,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var info = SqlDmlAnalyzer.Analyze(sql);

        if (info.Kind == DmlOperationKind.Select || info.Kind == DmlOperationKind.Unknown || info.Kind == DmlOperationKind.Unsupported)
        {
            return new BlastRadiusReport
            {
                Success = false,
                IsNoLockEstimate = noLockEstimate,
                Sql = sql,
                SessionKey = sessionKey ?? string.Empty,
                DatabaseName = databaseName,
                DatabaseType = dbType,
                OperationKind = info.Kind,
                Severity = DryRunSeverity.Warning,
                Headline = "Dry Run applies to UPDATE, DELETE, or INSERT queries",
                ErrorMessage = info.Warning ?? "Select or highlight an UPDATE, DELETE, or INSERT statement to preview its blast radius, or click Run (F5) for SELECT queries."
            };
        }

        if (info.Kind == DmlOperationKind.Ddl)
        {
            return new BlastRadiusReport
            {
                Success = false,
                IsNoLockEstimate = noLockEstimate,
                Sql = sql,
                SessionKey = sessionKey ?? string.Empty,
                DatabaseName = databaseName,
                DatabaseType = dbType,
                TargetTable = info.TargetTable,
                OperationKind = info.Kind,
                Severity = DryRunSeverity.Blocked,
                Headline = $"DDL statement detected on '{info.TargetTable}' — Dry Run blocked",
                ErrorMessage = info.Warning ?? "DDL statements cannot be safely previewed via Dry Run."
            };
        }

        // Demo Mode fallback when disconnected
        if (string.IsNullOrWhiteSpace(sessionKey) || !DatabaseSessionService.Instance.IsSessionOpen(sessionKey))
        {
            return BuildDemoDryRunReport(info, databaseName, dbType, noLockEstimate, sw);
        }

        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(info.Warning))
        {
            warnings.Add(info.Warning);
        }

        if (dbType == DatabaseType.SQLite)
        {
            bool fkOn = await DatabaseSessionService.Instance.IsSqliteForeignKeysEnabledAsync(sessionKey, cancellationToken).ConfigureAwait(false);
            if (!fkOn)
            {
                warnings.Add("SQLite PRAGMA foreign_keys is currently OFF on this connection — schema FK cascade/restrict rules are shown below from metadata, though SQLite will not enforce them unless enabled.");
            }
        }

        try
        {
            if (noLockEstimate)
            {
                return await ExecuteNoLockEstimateAsync(info, sessionKey, databaseName, dbType, warnings, sw, cancellationToken).ConfigureAwait(false);
            }

            return await ExecuteTransactionalDryRunAsync(info, sessionKey, databaseName, dbType, warnings, sw, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (!noLockEstimate)
            {
                await DatabaseSessionService.Instance.RollbackDryRunTransactionAsync(sessionKey).ConfigureAwait(false);
            }
            throw;
        }
        catch (Exception ex)
        {
            if (!noLockEstimate)
            {
                await DatabaseSessionService.Instance.RollbackDryRunTransactionAsync(sessionKey).ConfigureAwait(false);
            }
            sw.Stop();
            return new BlastRadiusReport
            {
                Success = false,
                IsNoLockEstimate = noLockEstimate,
                Sql = sql,
                SessionKey = sessionKey,
                DatabaseName = databaseName,
                DatabaseType = dbType,
                TargetTable = info.TargetTable,
                OperationKind = info.Kind,
                Severity = DryRunSeverity.Blocked,
                Headline = "Dry Run failed",
                ErrorMessage = ex.Message,
                ExecutionTime = $"{sw.ElapsedMilliseconds} ms",
                Warnings = warnings
            };
        }
    }

    private async Task<BlastRadiusReport> ExecuteTransactionalDryRunAsync(
        DmlStatementInfo info,
        string sessionKey,
        string databaseName,
        DatabaseType dbType,
        List<string> warnings,
        Stopwatch sw,
        CancellationToken ct)
    {
        var (begun, beginMsg) = await DatabaseSessionService.Instance.BeginDryRunTransactionAsync(info.RawSql, sessionKey, ct).ConfigureAwait(false);
        if (!begun)
        {
            return new BlastRadiusReport
            {
                Success = false,
                Sql = info.RawSql,
                SessionKey = sessionKey,
                DatabaseName = databaseName,
                DatabaseType = dbType,
                TargetTable = info.TargetTable,
                OperationKind = info.Kind,
                Severity = DryRunSeverity.Blocked,
                Headline = "Could not start Dry Run transaction",
                ErrorMessage = beginMsg,
                Warnings = warnings
            };
        }

        // Helper for executing queries inside the open Dry Run transaction
        Task<QueryExecutionResult> RunTx(string q) =>
            DatabaseSessionService.Instance.ExecuteInDryRunTransactionAsync(q, sessionKey, ct);

        var pkCols = !string.IsNullOrWhiteSpace(info.TargetTable)
            ? await DatabaseSessionService.Instance.GetPrimaryKeyColumnsAsync(info.TargetTable, sessionKey, ct).ConfigureAwait(false)
            : new List<string>();

        var beforeRows = new List<QueryResultRow>();
        var beforeColumns = new List<string>();
        int primaryCount = 0;

        if (!string.IsNullOrWhiteSpace(info.TargetTable) && info.Kind is DmlOperationKind.Update or DmlOperationKind.Delete)
        {
            string countSql = SqlDmlAnalyzer.BuildCountSql(info, dbType);
            if (!string.IsNullOrEmpty(countSql))
            {
                var countRes = await RunTx(countSql).ConfigureAwait(false);
                if (countRes.Success && countRes.Rows.Count > 0 && countRes.ColumnNames.Count > 0)
                {
                    int.TryParse(countRes.Rows[0][countRes.ColumnNames[0]], out primaryCount);
                }
            }

            string beforeSql = SqlDmlAnalyzer.BuildBeforeSelectSql(info, dbType, 250);
            if (!string.IsNullOrEmpty(beforeSql))
            {
                var beforeRes = await RunTx(beforeSql).ConfigureAwait(false);
                if (beforeRes.Success)
                {
                    beforeColumns = beforeRes.ColumnNames;
                    beforeRows = beforeRes.Rows;
                    if (primaryCount == 0 && beforeRows.Count > 0)
                    {
                        primaryCount = beforeRows.Count;
                    }
                }
            }
        }

        // Compute downstream FK blast radius BEFORE running the mutation so child snapshots are captured intact
        var reverseGraph = await BuildReverseFkGraphAsync(sessionKey, ct).ConfigureAwait(false);
        var childImpacts = await ComputeCascadeImpactsAsync(
            info,
            beforeRows,
            pkCols,
            reverseGraph,
            RunTx,
            dbType,
            ct).ConfigureAwait(false);

        // Execute the user's mutation inside the uncommitted transaction
        var mutRes = await RunTx(info.RawSql).ConfigureAwait(false);
        if (!mutRes.Success)
        {
            await DatabaseSessionService.Instance.RollbackDryRunTransactionAsync(sessionKey).ConfigureAwait(false);
            sw.Stop();

            bool hasBlockingChild = childImpacts.Any(c => c.ImpactRole == BlastRadiusImpactRole.Blocked && c.AffectedRowCount > 0);
            string errHeadline = hasBlockingChild
                ? $"Mutation blocked by Foreign Key constraints on '{info.TargetTable}'"
                : $"Dry Run rolled back — SQL error on '{info.TargetTable}'";

            return new BlastRadiusReport
            {
                Success = false,
                IsPendingTransaction = false,
                IsRolledBack = true,
                Sql = info.RawSql,
                SessionKey = sessionKey,
                DatabaseName = databaseName,
                DatabaseType = dbType,
                TargetTable = info.TargetTable,
                OperationKind = info.Kind,
                Severity = DryRunSeverity.Blocked,
                Headline = errHeadline,
                DetailsMessage = mutRes.Message,
                ErrorMessage = mutRes.Message,
                ExecutionTime = $"{sw.ElapsedMilliseconds} ms",
                Warnings = warnings,
                ImpactedTables = childImpacts
            };
        }

        if (mutRes.RowCount > 0 && primaryCount == 0)
        {
            primaryCount = mutRes.RowCount;
        }
        else if (info.Kind is DmlOperationKind.Update or DmlOperationKind.Delete && mutRes.RowCount > 0)
        {
            // Trust actual RecordsAffected from the DB transaction if larger/more exact (e.g. JOINs)
            primaryCount = mutRes.RowCount;
        }

        // Capture AFTER snapshot inside the still-uncommitted transaction
        var afterRows = new List<QueryResultRow>();
        var afterColumns = new List<string>(beforeColumns);

        if (!string.IsNullOrWhiteSpace(info.TargetTable))
        {
            if (info.Kind == DmlOperationKind.Update && beforeRows.Count > 0 && pkCols.Count > 0)
            {
                string byKeysSql = SqlDmlAnalyzer.BuildByKeysSelectSql(info.TargetTable, pkCols, beforeRows, dbType, 250);
                if (!string.IsNullOrEmpty(byKeysSql))
                {
                    var afterRes = await RunTx(byKeysSql).ConfigureAwait(false);
                    if (afterRes.Success)
                    {
                        afterRows = afterRes.Rows;
                        if (afterColumns.Count == 0) afterColumns = afterRes.ColumnNames;
                    }
                }
            }
            else if (info.Kind == DmlOperationKind.Update)
            {
                string afterSql = SqlDmlAnalyzer.BuildBeforeSelectSql(info, dbType, 250);
                if (!string.IsNullOrEmpty(afterSql))
                {
                    var afterRes = await RunTx(afterSql).ConfigureAwait(false);
                    if (afterRes.Success)
                    {
                        afterRows = afterRes.Rows;
                        if (afterColumns.Count == 0) afterColumns = afterRes.ColumnNames;
                    }
                }
            }
            else if (info.Kind == DmlOperationKind.Insert)
            {
                string quotedTbl = QueryResultTableViewModel.FormatIdentifier(info.TargetTable, dbType);
                string tailSql = dbType == DatabaseType.MSSQL
                    ? $"SELECT TOP {Math.Max(1, Math.Min(250, primaryCount))} * FROM {quotedTbl}{(pkCols.Count > 0 ? $" ORDER BY {QueryResultTableViewModel.FormatIdentifier(pkCols[0], dbType)} DESC" : "")};"
                    : $"SELECT * FROM {quotedTbl}{(pkCols.Count > 0 ? $" ORDER BY {QueryResultTableViewModel.FormatIdentifier(pkCols[0], dbType)} DESC" : "")} LIMIT {Math.Max(1, Math.Min(250, primaryCount))};";
                var afterRes = await RunTx(tailSql).ConfigureAwait(false);
                if (afterRes.Success)
                {
                    afterRows = afterRes.Rows;
                    afterColumns = afterRes.ColumnNames;
                }
            }
        }

        var primaryDiffRows = BuildPrimaryDiffRows(info, beforeColumns.Count > 0 ? beforeColumns : afterColumns, beforeRows, afterRows, pkCols);
        var impactedTables = new List<TableImpactSummary>
        {
            new()
            {
                TableName = string.IsNullOrWhiteSpace(info.TargetTable) ? "(Target)" : info.TargetTable,
                IsPrimaryTarget = true,
                ImpactRole = BlastRadiusImpactRole.Primary,
                OperationKind = info.Kind,
                AffectedRowCount = primaryCount,
                Columns = beforeColumns.Count > 0 ? beforeColumns : afterColumns,
                DiffRows = primaryDiffRows
            }
        };
        impactedTables.AddRange(childImpacts.Where(c => c.AffectedRowCount > 0 || c.ImpactRole == BlastRadiusImpactRole.Blocked));

        sw.Stop();
        var (severity, headline) = BuildSummaryHeadline(info.Kind, info.TargetTable, primaryCount, impactedTables, isNoLock: false);

        return new BlastRadiusReport
        {
            Success = true,
            IsNoLockEstimate = false,
            IsPendingTransaction = true,
            Sql = info.RawSql,
            SessionKey = sessionKey,
            DatabaseName = databaseName,
            DatabaseType = dbType,
            TargetTable = info.TargetTable,
            OperationKind = info.Kind,
            Severity = severity,
            Headline = headline,
            DetailsMessage = $"Transaction open (uncommitted) · {mutRes.Message}",
            ExecutionTime = $"{sw.ElapsedMilliseconds} ms",
            Warnings = warnings,
            ImpactedTables = impactedTables
        };
    }

    private async Task<BlastRadiusReport> ExecuteNoLockEstimateAsync(
        DmlStatementInfo info,
        string sessionKey,
        string databaseName,
        DatabaseType dbType,
        List<string> warnings,
        Stopwatch sw,
        CancellationToken ct)
    {
        Task<QueryExecutionResult> RunReadOnly(string q) =>
            DatabaseSessionService.Instance.ExecuteQueryAsync(q, sessionKey, ct);

        var pkCols = !string.IsNullOrWhiteSpace(info.TargetTable)
            ? await DatabaseSessionService.Instance.GetPrimaryKeyColumnsAsync(info.TargetTable, sessionKey, ct).ConfigureAwait(false)
            : new List<string>();

        var beforeRows = new List<QueryResultRow>();
        var beforeColumns = new List<string>();
        int primaryCount = 0;

        if (!string.IsNullOrWhiteSpace(info.TargetTable) && info.Kind is DmlOperationKind.Update or DmlOperationKind.Delete)
        {
            string countSql = SqlDmlAnalyzer.BuildCountSql(info, dbType);
            if (!string.IsNullOrEmpty(countSql))
            {
                var countRes = await RunReadOnly(countSql).ConfigureAwait(false);
                if (!countRes.Success)
                {
                    sw.Stop();
                    return new BlastRadiusReport
                    {
                        Success = false,
                        IsNoLockEstimate = true,
                        Sql = info.RawSql,
                        SessionKey = sessionKey,
                        DatabaseName = databaseName,
                        DatabaseType = dbType,
                        TargetTable = info.TargetTable,
                        OperationKind = info.Kind,
                        Severity = DryRunSeverity.Blocked,
                        Headline = "No-Lock Estimate failed",
                        ErrorMessage = countRes.Message,
                        ExecutionTime = $"{sw.ElapsedMilliseconds} ms",
                        Warnings = warnings
                    };
                }
                if (countRes.Rows.Count > 0 && countRes.ColumnNames.Count > 0)
                {
                    int.TryParse(countRes.Rows[0][countRes.ColumnNames[0]], out primaryCount);
                }
            }

            string beforeSql = SqlDmlAnalyzer.BuildBeforeSelectSql(info, dbType, 250);
            if (!string.IsNullOrEmpty(beforeSql))
            {
                var beforeRes = await RunReadOnly(beforeSql).ConfigureAwait(false);
                if (beforeRes.Success)
                {
                    beforeColumns = beforeRes.ColumnNames;
                    beforeRows = beforeRes.Rows;
                }
            }
        }
        else if (info.Kind == DmlOperationKind.Insert)
        {
            warnings.Add("No-Lock Estimate cannot evaluate INSERT triggers/defaults without a transaction; uncheck 'No-Lock' for exact INSERT preview.");
            primaryCount = 1;
        }

        var reverseGraph = await BuildReverseFkGraphAsync(sessionKey, ct).ConfigureAwait(false);
        var childImpacts = await ComputeCascadeImpactsAsync(
            info,
            beforeRows,
            pkCols,
            reverseGraph,
            RunReadOnly,
            dbType,
            ct).ConfigureAwait(false);

        // Simulate After rows in-memory for No-Lock UPDATE
        var simulatedAfterRows = info.Kind == DmlOperationKind.Update
            ? SimulateUpdateRows(beforeRows, beforeColumns, info.SetAssignments)
            : new List<QueryResultRow>();

        var primaryDiffRows = BuildPrimaryDiffRows(info, beforeColumns, beforeRows, simulatedAfterRows, pkCols);
        var impactedTables = new List<TableImpactSummary>
        {
            new()
            {
                TableName = string.IsNullOrWhiteSpace(info.TargetTable) ? "(Target)" : info.TargetTable,
                IsPrimaryTarget = true,
                ImpactRole = BlastRadiusImpactRole.Primary,
                OperationKind = info.Kind,
                AffectedRowCount = primaryCount,
                Columns = beforeColumns,
                DiffRows = primaryDiffRows
            }
        };
        impactedTables.AddRange(childImpacts.Where(c => c.AffectedRowCount > 0 || c.ImpactRole == BlastRadiusImpactRole.Blocked));

        sw.Stop();
        var (severity, headline) = BuildSummaryHeadline(info.Kind, info.TargetTable, primaryCount, impactedTables, isNoLock: true);
        if (childImpacts.Any(c => c.ImpactRole == BlastRadiusImpactRole.Blocked && c.AffectedRowCount > 0))
        {
            severity = DryRunSeverity.Blocked;
        }

        return new BlastRadiusReport
        {
            Success = true,
            IsNoLockEstimate = true,
            IsPendingTransaction = false,
            Sql = info.RawSql,
            SessionKey = sessionKey,
            DatabaseName = databaseName,
            DatabaseType = dbType,
            TargetTable = info.TargetTable,
            OperationKind = info.Kind,
            Severity = severity,
            Headline = headline,
            DetailsMessage = "No-Lock Estimate (read-only pre-flight SELECT — zero locks held on database)",
            ExecutionTime = $"{sw.ElapsedMilliseconds} ms",
            Warnings = warnings,
            ImpactedTables = impactedTables
        };
    }

    private async Task<Dictionary<string, List<ChildForeignKeyEdge>>> BuildReverseFkGraphAsync(string sessionKey, CancellationToken ct)
    {
        var reverseGraph = new Dictionary<string, List<ChildForeignKeyEdge>>(StringComparer.OrdinalIgnoreCase);

        // 1. Prefer DiagramCacheService if warm and not stale
        var cachedTables = DatabaseSessionService.Instance.GetActiveCachedTables();
        if (cachedTables.Count == 0)
        {
            cachedTables = await DatabaseSessionService.Instance.GetTablesAsync(sessionKey, ct).ConfigureAwait(false);
        }

        var tableNames = cachedTables.Select(t => t.TableName).ToList();
        if (DiagramCacheService.Instance.TryGet(sessionKey, out var diagramData) &&
            diagramData != null &&
            (tableNames.Count == 0 || !DiagramCacheService.Instance.IsStale(sessionKey, tableNames)))
        {
            foreach (var tbl in diagramData.Tables)
            {
                foreach (var col in tbl.Columns)
                {
                    if (!col.IsForeignKey || string.IsNullOrWhiteSpace(col.ReferencedTable) || string.IsNullOrWhiteSpace(col.ReferencedColumn))
                        continue;

                    AddEdge(reverseGraph, new ChildForeignKeyEdge(
                        tbl.FullName.StartsWith("main.", StringComparison.OrdinalIgnoreCase) || tbl.FullName.StartsWith("dbo.", StringComparison.OrdinalIgnoreCase)
                            ? tbl.TableName : tbl.FullName,
                        col.ColumnName,
                        StripDefaultSchema(col.ReferencedTable),
                        col.ReferencedColumn,
                        col.DeleteRule,
                        col.UpdateRule));
                }
            }
            if (reverseGraph.Count > 0) return reverseGraph;
        }

        // 2. Fallback: query GetForeignKeyRelationsAsync across tables (bounded concurrency = 4)
        var userTables = cachedTables
            .Where(t => !t.TableType.Contains("VIEW", StringComparison.OrdinalIgnoreCase))
            .ToList();

        using var sem = new SemaphoreSlim(4);
        var edgesBag = new ConcurrentBag<ChildForeignKeyEdge>();

        var tasks = userTables.Select(async tbl =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var fks = await DatabaseSessionService.Instance.GetForeignKeyRelationsAsync(tbl.FullName, sessionKey, ct).ConfigureAwait(false);
                foreach (var fk in fks)
                {
                    edgesBag.Add(new ChildForeignKeyEdge(
                        StripDefaultSchema(tbl.FullName),
                        fk.ColumnName,
                        StripDefaultSchema(fk.TargetTable),
                        fk.TargetColumn,
                        fk.DeleteRule,
                        fk.UpdateRule));
                }
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        foreach (var edge in edgesBag)
        {
            AddEdge(reverseGraph, edge);
        }

        return reverseGraph;
    }

    private static void AddEdge(Dictionary<string, List<ChildForeignKeyEdge>> graph, ChildForeignKeyEdge edge)
    {
        string key = StripDefaultSchema(edge.ParentTable);
        if (!graph.TryGetValue(key, out var list))
        {
            list = new List<ChildForeignKeyEdge>();
            graph[key] = list;
        }
        list.Add(edge);
    }

    private async Task<List<TableImpactSummary>> ComputeCascadeImpactsAsync(
        DmlStatementInfo info,
        List<QueryResultRow> primaryBeforeRows,
        List<string> primaryPkCols,
        Dictionary<string, List<ChildForeignKeyEdge>> reverseGraph,
        Func<string, Task<QueryExecutionResult>> queryRunner,
        DatabaseType dbType,
        CancellationToken ct)
    {
        var results = new List<TableImpactSummary>();
        if (string.IsNullOrWhiteSpace(info.TargetTable) || primaryBeforeRows.Count == 0)
            return results;

        if (info.Kind is not (DmlOperationKind.Delete or DmlOperationKind.Update))
            return results;

        var queue = new Queue<(string TableName, List<QueryResultRow> Rows, int Depth)>();
        queue.Enqueue((StripDefaultSchema(info.TargetTable), primaryBeforeRows, 0));

        var visitedEdges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const int maxDepth = 5;

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (parentTable, parentRows, depth) = queue.Dequeue();
            if (depth >= maxDepth || parentRows.Count == 0) continue;

            if (!reverseGraph.TryGetValue(StripDefaultSchema(parentTable), out var childEdges))
                continue;

            foreach (var edge in childEdges)
            {
                string edgeKey = $"{edge.ChildTable}.{edge.ChildColumn}->{edge.ParentTable}.{edge.ParentColumn}";
                if (!visitedEdges.Add(edgeKey)) continue;

                // For UPDATE at depth 0, only traverse if the referenced parent column is actually being updated
                if (depth == 0 && info.Kind == DmlOperationKind.Update &&
                    !info.SetAssignments.ContainsKey(edge.ParentColumn))
                {
                    continue;
                }

                ForeignKeyReferentialAction rule = info.Kind == DmlOperationKind.Delete ? edge.DeleteRule : edge.UpdateRule;
                var parentKeyValues = parentRows
                    .Select(r => r[edge.ParentColumn])
                    .Where(v => !string.IsNullOrWhiteSpace(v) && !v.Equals("NULL", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(500)
                    .ToList();

                if (parentKeyValues.Count == 0) continue;

                string quotedChild = QueryResultTableViewModel.FormatIdentifier(edge.ChildTable, dbType);
                string quotedChildCol = QueryResultTableViewModel.FormatIdentifier(edge.ChildColumn, dbType);
                string inList = string.Join(", ", parentKeyValues.Select(v => EditCellModalViewModel.FormatLiteralOrNumber(v, dbType)));

                int childCount = 0;
                var countRes = await queryRunner($"SELECT COUNT(*) FROM {quotedChild} WHERE {quotedChildCol} IN ({inList});").ConfigureAwait(false);
                if (countRes.Success && countRes.Rows.Count > 0 && countRes.ColumnNames.Count > 0)
                {
                    int.TryParse(countRes.Rows[0][countRes.ColumnNames[0]], out childCount);
                }

                if (childCount == 0) continue;

                string selectChildSql = dbType == DatabaseType.MSSQL
                    ? $"SELECT TOP 150 * FROM {quotedChild} WHERE {quotedChildCol} IN ({inList});"
                    : $"SELECT * FROM {quotedChild} WHERE {quotedChildCol} IN ({inList}) LIMIT 150;";
                var childRowsRes = await queryRunner(selectChildSql).ConfigureAwait(false);
                var childRows = childRowsRes.Success ? childRowsRes.Rows : new List<QueryResultRow>();
                var childCols = childRowsRes.Success ? childRowsRes.ColumnNames : new List<string>();

                var impactRole = rule switch
                {
                    ForeignKeyReferentialAction.Cascade => BlastRadiusImpactRole.Cascade,
                    ForeignKeyReferentialAction.SetNull => BlastRadiusImpactRole.SetNull,
                    ForeignKeyReferentialAction.SetDefault => BlastRadiusImpactRole.SetDefault,
                    _ => BlastRadiusImpactRole.Blocked
                };

                var diffRows = childRows.Select((cr, idx) =>
                {
                    var cells = new Dictionary<string, DryRunDiffCell>(StringComparer.OrdinalIgnoreCase);
                    foreach (var col in childCols)
                    {
                        string before = cr[col];
                        string after = impactRole == BlastRadiusImpactRole.Cascade && info.Kind == DmlOperationKind.Delete
                            ? "(deleted)"
                            : (impactRole == BlastRadiusImpactRole.SetNull && col.Equals(edge.ChildColumn, StringComparison.OrdinalIgnoreCase)
                                ? "NULL"
                                : before);

                        cells[col] = new DryRunDiffCell
                        {
                            ColumnName = col,
                            BeforeValue = before,
                            AfterValue = after,
                            IsChanged = !string.Equals(before, after, StringComparison.Ordinal)
                        };
                    }

                    return new DryRunDiffRow
                    {
                        RowIndex = idx + 1,
                        DiffKind = impactRole == BlastRadiusImpactRole.Cascade && info.Kind == DmlOperationKind.Delete
                            ? DryRunRowDiffKind.Deleted
                            : DryRunRowDiffKind.CascadeImpacted,
                        PrimaryKeyDisplay = cr.Id > 0 ? $"Id = {cr.Id}" : $"Row #{idx + 1}",
                        Cells = cells,
                        BeforeRow = cr
                    };
                }).ToList();

                results.Add(new TableImpactSummary
                {
                    TableName = edge.ChildTable,
                    IsPrimaryTarget = false,
                    ImpactRole = impactRole,
                    OperationKind = info.Kind,
                    ReferentialAction = rule,
                    ParentTable = edge.ParentTable,
                    ForeignKeyColumn = edge.ChildColumn,
                    TargetColumn = edge.ParentColumn,
                    AffectedRowCount = childCount,
                    Columns = childCols,
                    DiffRows = diffRows
                });

                // Only CASCADE propagates deletion/key-update down to grandchildren
                if (impactRole == BlastRadiusImpactRole.Cascade && childRows.Count > 0)
                {
                    queue.Enqueue((edge.ChildTable, childRows, depth + 1));
                }
            }
        }

        return results;
    }

    private static List<QueryResultRow> SimulateUpdateRows(
        List<QueryResultRow> beforeRows,
        List<string> columns,
        Dictionary<string, string> setAssignments)
    {
        var simulated = new List<QueryResultRow>(beforeRows.Count);
        foreach (var src in beforeRows)
        {
            var copy = new QueryResultRow { RowIndex = src.RowIndex, Id = src.Id };
            foreach (var col in columns)
            {
                string val = src[col];
                if (setAssignments.TryGetValue(col, out var expr))
                {
                    val = EvaluateSimpleSqlLiteral(expr);
                }
                copy.SetRawValue(col, val);
            }
            simulated.Add(copy);
        }
        return simulated;
    }

    private static string EvaluateSimpleSqlLiteral(string expr)
    {
        string t = expr.Trim();
        if (t.Equals("NULL", StringComparison.OrdinalIgnoreCase)) return "NULL";
        if ((t.StartsWith("'") && t.EndsWith("'") && t.Length >= 2) ||
            (t.StartsWith("N'", StringComparison.OrdinalIgnoreCase) && t.EndsWith("'") && t.Length >= 3))
        {
            int start = t.StartsWith("N'", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            return t.Substring(start, t.Length - start - 1).Replace("''", "'");
        }
        if (double.TryParse(t, out _)) return t;
        return $"(expr: {t})";
    }

    private static List<DryRunDiffRow> BuildPrimaryDiffRows(
        DmlStatementInfo info,
        List<string> columns,
        List<QueryResultRow> beforeRows,
        List<QueryResultRow> afterRows,
        List<string> pkCols)
    {
        var list = new List<DryRunDiffRow>();

        if (info.Kind == DmlOperationKind.Delete)
        {
            for (int i = 0; i < beforeRows.Count; i++)
            {
                var br = beforeRows[i];
                var cells = new Dictionary<string, DryRunDiffCell>(StringComparer.OrdinalIgnoreCase);
                foreach (var col in columns)
                {
                    cells[col] = new DryRunDiffCell
                    {
                        ColumnName = col,
                        BeforeValue = br[col],
                        AfterValue = "(deleted)",
                        IsChanged = true
                    };
                }
                list.Add(new DryRunDiffRow
                {
                    RowIndex = i + 1,
                    DiffKind = DryRunRowDiffKind.Deleted,
                    PrimaryKeyDisplay = FormatPkDisplay(br, pkCols, i + 1),
                    Cells = cells,
                    BeforeRow = br
                });
            }
            return list;
        }

        if (info.Kind == DmlOperationKind.Insert)
        {
            for (int i = 0; i < afterRows.Count; i++)
            {
                var ar = afterRows[i];
                var cells = new Dictionary<string, DryRunDiffCell>(StringComparer.OrdinalIgnoreCase);
                foreach (var col in columns)
                {
                    cells[col] = new DryRunDiffCell
                    {
                        ColumnName = col,
                        BeforeValue = "(new)",
                        AfterValue = ar[col],
                        IsChanged = true
                    };
                }
                list.Add(new DryRunDiffRow
                {
                    RowIndex = i + 1,
                    DiffKind = DryRunRowDiffKind.Added,
                    PrimaryKeyDisplay = FormatPkDisplay(ar, pkCols, i + 1),
                    Cells = cells,
                    AfterRow = ar
                });
            }
            return list;
        }

        // UPDATE: pair beforeRows & afterRows by PK if possible, else by index
        var afterByPk = new Dictionary<string, QueryResultRow>(StringComparer.OrdinalIgnoreCase);
        if (pkCols.Count > 0)
        {
            foreach (var ar in afterRows)
            {
                string key = string.Join("|", pkCols.Select(pk => ar[pk]));
                afterByPk[key] = ar;
            }
        }

        for (int i = 0; i < beforeRows.Count; i++)
        {
            var br = beforeRows[i];
            QueryResultRow? ar = null;
            if (pkCols.Count > 0)
            {
                string key = string.Join("|", pkCols.Select(pk => br[pk]));
                afterByPk.TryGetValue(key, out ar);
            }
            ar ??= i < afterRows.Count ? afterRows[i] : null;

            var cells = new Dictionary<string, DryRunDiffCell>(StringComparer.OrdinalIgnoreCase);
            foreach (var col in columns)
            {
                string bVal = br[col];
                string aVal = ar != null ? ar[col] : bVal;
                cells[col] = new DryRunDiffCell
                {
                    ColumnName = col,
                    BeforeValue = bVal,
                    AfterValue = aVal,
                    IsChanged = !string.Equals(bVal, aVal, StringComparison.Ordinal)
                };
            }

            list.Add(new DryRunDiffRow
            {
                RowIndex = i + 1,
                DiffKind = DryRunRowDiffKind.Modified,
                PrimaryKeyDisplay = FormatPkDisplay(br, pkCols, i + 1),
                Cells = cells,
                BeforeRow = br,
                AfterRow = ar
            });
        }

        return list;
    }

    private static string FormatPkDisplay(QueryResultRow row, List<string> pkCols, int fallbackIndex)
    {
        if (pkCols.Count > 0)
        {
            return string.Join(", ", pkCols.Select(pk => $"{pk}={row[pk]}"));
        }
        string idCol = QueryResultTableViewModel.FindIdColumn(row);
        if (!string.IsNullOrEmpty(idCol) && !string.IsNullOrEmpty(row[idCol]))
        {
            return $"{idCol}={row[idCol]}";
        }
        return $"Row #{fallbackIndex}";
    }

    private static (DryRunSeverity Severity, string Headline) BuildSummaryHeadline(
        DmlOperationKind kind,
        string targetTable,
        int primaryCount,
        List<TableImpactSummary> impactedTables,
        bool isNoLock)
    {
        string verb = kind switch
        {
            DmlOperationKind.Delete => "Deleting",
            DmlOperationKind.Update => "Updating",
            DmlOperationKind.Insert => "Inserting",
            _ => "Modifying"
        };

        var children = impactedTables.Where(t => !t.IsPrimaryTarget && t.AffectedRowCount > 0).ToList();
        string tableLabel = string.IsNullOrWhiteSpace(targetTable) ? "target table" : targetTable;

        string childText = children.Count > 0
            ? " impacts " + string.Join(" and ", children.Select(c => $"{c.AffectedRowCount} row(s) in {c.TableName} ({c.ImpactRole.ToDisplayLabel()})"))
            : " (no downstream foreign-key cascades)";

        string prefix = isNoLock ? "[No-Lock Estimate] " : "";
        string headline = $"{prefix}{verb} {primaryCount} row(s) in {tableLabel}{childText}";

        DryRunSeverity severity = DryRunSeverity.Safe;
        if (children.Any(c => c.ImpactRole == BlastRadiusImpactRole.Blocked))
        {
            severity = DryRunSeverity.Blocked;
        }
        else if (kind == DmlOperationKind.Delete || children.Count > 0 || primaryCount > 25)
        {
            severity = DryRunSeverity.Destructive;
        }
        else if (primaryCount > 0)
        {
            severity = DryRunSeverity.Warning;
        }

        return (severity, headline);
    }

    private static string StripDefaultSchema(string name)
    {
        string clean = name.Trim().Trim('[', ']', '"', '`');
        if (clean.StartsWith("dbo.", StringComparison.OrdinalIgnoreCase)) return clean.Substring(4);
        if (clean.StartsWith("public.", StringComparison.OrdinalIgnoreCase)) return clean.Substring(7);
        if (clean.StartsWith("main.", StringComparison.OrdinalIgnoreCase)) return clean.Substring(5);
        return clean;
    }

    private static BlastRadiusReport BuildDemoDryRunReport(
        DmlStatementInfo info,
        string databaseName,
        DatabaseType dbType,
        bool noLockEstimate,
        Stopwatch sw)
    {
        string table = string.IsNullOrWhiteSpace(info.TargetTable) ? "Users" : StripDefaultSchema(info.TargetTable);
        var (dataset, _) = DemoDataProvider.GetSampleTable(table);
        var rows = dataset.Rows.Take(2).ToList();

        var afterRows = info.Kind == DmlOperationKind.Update
            ? SimulateUpdateRows(rows, dataset.Columns, info.SetAssignments)
            : new List<QueryResultRow>();

        var diffRows = BuildPrimaryDiffRows(info, dataset.Columns, rows, afterRows, dataset.PrimaryKeys);
        var impacted = new List<TableImpactSummary>
        {
            new()
            {
                TableName = dataset.TableName,
                IsPrimaryTarget = true,
                ImpactRole = BlastRadiusImpactRole.Primary,
                OperationKind = info.Kind,
                AffectedRowCount = rows.Count,
                Columns = dataset.Columns,
                DiffRows = diffRows
            }
        };

        if (dataset.TableName.Equals("Users", StringComparison.OrdinalIgnoreCase))
        {
            var (orders, _) = DemoDataProvider.GetSampleTable("Orders");
            var matchedOrders = orders.Rows.Where(o => rows.Any(u => u["ID"] == o["USER_ID"])).ToList();
            if (matchedOrders.Count > 0)
            {
                bool isDelete = info.Kind == DmlOperationKind.Delete;
                impacted.Add(new TableImpactSummary
                {
                    TableName = "Orders",
                    IsPrimaryTarget = false,
                    ImpactRole = isDelete ? BlastRadiusImpactRole.Cascade : BlastRadiusImpactRole.NoAction,
                    OperationKind = info.Kind,
                    ReferentialAction = isDelete ? ForeignKeyReferentialAction.Cascade : ForeignKeyReferentialAction.NoAction,
                    ParentTable = "Users",
                    ForeignKeyColumn = "USER_ID",
                    TargetColumn = "ID",
                    AffectedRowCount = matchedOrders.Count,
                    Columns = orders.Columns,
                    DiffRows = matchedOrders.Select((r, idx) => new DryRunDiffRow
                    {
                        RowIndex = idx + 1,
                        DiffKind = info.Kind == DmlOperationKind.Delete ? DryRunRowDiffKind.Deleted : DryRunRowDiffKind.CascadeImpacted,
                        PrimaryKeyDisplay = $"ID={r["ID"]}",
                        Cells = orders.Columns.ToDictionary(c => c, c => new DryRunDiffCell
                        {
                            ColumnName = c,
                            BeforeValue = r[c],
                            AfterValue = info.Kind == DmlOperationKind.Delete ? "(deleted)" : r[c],
                            IsChanged = info.Kind == DmlOperationKind.Delete
                        }, StringComparer.OrdinalIgnoreCase),
                        BeforeRow = r
                    }).ToList()
                });
            }
        }

        sw.Stop();
        var (severity, headline) = BuildSummaryHeadline(info.Kind, dataset.TableName, rows.Count, impacted, noLockEstimate);
        return new BlastRadiusReport
        {
            Success = true,
            IsNoLockEstimate = noLockEstimate,
            IsPendingTransaction = !noLockEstimate,
            Sql = info.RawSql,
            SessionKey = "DEMO",
            DatabaseName = string.IsNullOrWhiteSpace(databaseName) ? "Sample DB (Demo)" : databaseName,
            DatabaseType = dbType,
            TargetTable = dataset.TableName,
            OperationKind = info.Kind,
            Severity = severity,
            Headline = $"{headline} [Demo Preview]",
            DetailsMessage = "Demo preview against sample dataset (connect to a database for live transactions).",
            ExecutionTime = $"{sw.ElapsedMilliseconds} ms",
            Warnings = new List<string> { "Demo Mode: previewing against local sample data." },
            ImpactedTables = impacted
        };
    }
}
