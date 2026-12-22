using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Services.TimeMachine;

/// <summary>
/// Generates dialect-accurate inverse SQL (UPDATE / INSERT) for Grid Time-Machine undo
/// using pre-mutation OriginalValues and deleted row snapshots.
/// </summary>
public static class InverseSqlGenerator
{
    public static string BuildInverseForSingleUpdate(
        string tableName,
        string columnName,
        string newValue,
        QueryResultRow row,
        DatabaseType dbType,
        IReadOnlyList<string>? primaryKeys)
    {
        return BuildInverseForBatchUpdate(tableName, new[] { columnName }, newValue, new[] { row }, dbType, primaryKeys);
    }

    public static string BuildInverseForBatchUpdate(
        string tableName,
        IReadOnlyList<string> columns,
        string newValue,
        IReadOnlyList<QueryResultRow> rows,
        DatabaseType dbType,
        IReadOnlyList<string>? primaryKeys)
    {
        if (string.IsNullOrWhiteSpace(tableName) || columns.Count == 0 || rows.Count == 0)
            return string.Empty;

        string escapedTable = QueryResultTableViewModel.FormatIdentifier(tableName, dbType);
        var statements = new List<string>(rows.Count);

        foreach (var row in rows)
        {
            var setClauses = new List<string>();
            foreach (var col in columns)
            {
                string originalVal = row.OriginalValues.TryGetValue(col, out var ov) ? ov : row[col];
                string literal = EditCellModalViewModel.FormatLiteral(originalVal, dbType);
                setClauses.Add($"{QueryResultTableViewModel.FormatIdentifier(col, dbType)} = {literal}");
            }

            // Build WHERE against the row's post-edit state (so if a PK column was edited, WHERE matches the new PK in DB)
            string whereClause = BuildWhereAfterUpdate(row, columns, newValue, dbType, primaryKeys);
            statements.Add($"UPDATE {escapedTable} SET {string.Join(", ", setClauses)} WHERE {whereClause};");
        }

        return string.Join("\n", statements);
    }

    public static string BuildInverseForDelete(
        string tableName,
        IReadOnlyList<QueryResultRow> deletedRows,
        IReadOnlyList<string>? columnOrder,
        DatabaseType dbType,
        bool hasIdentityColumn)
    {
        if (string.IsNullOrWhiteSpace(tableName) || deletedRows.Count == 0)
            return string.Empty;

        string escapedTable = QueryResultTableViewModel.FormatIdentifier(tableName, dbType);

        var cols = (columnOrder != null && columnOrder.Count > 0
                ? columnOrder
                : deletedRows[0].Values.Keys.ToList())
            .Where(c => !string.Equals(c, "ROW #", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(c, "RowIndex", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (cols.Count == 0) return string.Empty;

        string colList = string.Join(", ", cols.Select(c => QueryResultTableViewModel.FormatIdentifier(c, dbType)));
        string pgOverride = dbType == DatabaseType.PostgreSQL && hasIdentityColumn
            ? " OVERRIDING SYSTEM VALUE"
            : string.Empty;

        var sb = new StringBuilder();
        if (dbType == DatabaseType.MSSQL && hasIdentityColumn)
        {
            sb.AppendLine($"SET IDENTITY_INSERT {escapedTable} ON;");
        }

        foreach (var row in deletedRows)
        {
            var values = cols.Select(c =>
            {
                string raw = row.OriginalValues.TryGetValue(c, out var ov) ? ov : row[c];
                return EditCellModalViewModel.FormatLiteralOrNumber(raw, dbType);
            });
            sb.AppendLine($"INSERT INTO {escapedTable} ({colList}){pgOverride} VALUES ({string.Join(", ", values)});");
        }

        if (dbType == DatabaseType.MSSQL && hasIdentityColumn)
        {
            sb.AppendLine($"SET IDENTITY_INSERT {escapedTable} OFF;");
        }

        return sb.ToString().TrimEnd();
    }

    private static string BuildWhereAfterUpdate(
        QueryResultRow row,
        IReadOnlyList<string> editedColumns,
        string newValue,
        DatabaseType dbType,
        IReadOnlyList<string>? primaryKeys)
    {
        string GetEffectivePostEditValue(string col) =>
            editedColumns.Contains(col, StringComparer.OrdinalIgnoreCase) ? newValue : row[col];

        if (primaryKeys != null && primaryKeys.Count > 0)
        {
            var pkConditions = new List<string>();
            foreach (var pk in primaryKeys)
            {
                string val = GetEffectivePostEditValue(pk);
                if (!string.IsNullOrEmpty(val))
                {
                    pkConditions.Add(FormatCondition(pk, val, dbType));
                }
            }
            if (pkConditions.Count > 0)
            {
                return string.Join(" AND ", pkConditions);
            }
        }

        string idCol = QueryResultTableViewModel.FindIdColumn(row);
        if (!string.IsNullOrEmpty(idCol) && !string.IsNullOrEmpty(GetEffectivePostEditValue(idCol)))
        {
            return FormatCondition(idCol, GetEffectivePostEditValue(idCol), dbType);
        }

        var conditions = new List<string>();
        foreach (var kvp in row.Values)
        {
            if (string.Equals(kvp.Key, "Row #", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(kvp.Key, "RowIndex", StringComparison.OrdinalIgnoreCase)) continue;
            string effective = GetEffectivePostEditValue(kvp.Key);
            if (string.IsNullOrEmpty(effective)) continue;

            conditions.Add(FormatCondition(kvp.Key, effective, dbType));
            if (conditions.Count >= 4) break;
        }

        return conditions.Count > 0 ? string.Join(" AND ", conditions) : "1 = 1";
    }

    private static string FormatCondition(string col, string val, DatabaseType dbType)
    {
        string escapedCol = QueryResultTableViewModel.FormatIdentifier(col, dbType);
        if (string.Equals(val, "NULL", StringComparison.OrdinalIgnoreCase))
        {
            return $"{escapedCol} IS NULL";
        }
        return $"{escapedCol} = {EditCellModalViewModel.FormatLiteralOrNumber(val, dbType)}";
    }
}
