using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Quell.Services.DatabaseProviders;
using Quell.ViewModels;

namespace Quell.Services.DryRun;

public enum DmlOperationKind
{
    Unknown,
    Select,
    Update,
    Delete,
    Insert,
    Ddl,
    Unsupported
}

public sealed class DmlStatementInfo
{
    public DmlOperationKind Kind { get; init; } = DmlOperationKind.Unknown;
    public string RawSql { get; init; } = string.Empty;
    public string TargetTable { get; init; } = string.Empty;
    public string? TableAlias { get; init; }
    public string? FromJoinClause { get; init; }
    public string? WhereClause { get; init; }
    public Dictionary<string, string> SetAssignments { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsUnfilteredMutation { get; init; }
    public string? Warning { get; init; }
}

/// <summary>
/// Lightweight, multi-dialect SQL DML analyzer that extracts target tables, aliases,
/// SET assignments, and WHERE predicates while respecting comments and string literals.
/// </summary>
public static class SqlDmlAnalyzer
{
    private const string IdentPattern = @"(?:[\[\""`][^\]\""`]+[\]\""`]|[\w]+)(?:\s*\.\s*(?:[\[\""`][^\]\""`]+[\]\""`]|[\w]+))?";

    public static DmlStatementInfo Analyze(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return new DmlStatementInfo { Kind = DmlOperationKind.Unknown, RawSql = sql ?? string.Empty };
        }

        string trimmed = StripLeadingComments(sql).Trim().TrimEnd(';').Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return new DmlStatementInfo { Kind = DmlOperationKind.Unknown, RawSql = sql };
        }

        string masked = MaskLiteralsAndComments(trimmed);

        if (Regex.IsMatch(masked, @"^\s*(SELECT|WITH|SHOW|PRAGMA|EXPLAIN|DESCRIBE)\b", RegexOptions.IgnoreCase))
        {
            return new DmlStatementInfo
            {
                Kind = DmlOperationKind.Select,
                RawSql = sql
            };
        }

        if (Regex.IsMatch(masked, @"^\s*(DROP|TRUNCATE|ALTER|CREATE)\b", RegexOptions.IgnoreCase))
        {
            var ddlTableMatch = Regex.Match(trimmed, $@"^\s*(?:DROP|TRUNCATE|ALTER)\s+TABLE\s+({IdentPattern})", RegexOptions.IgnoreCase);
            return new DmlStatementInfo
            {
                Kind = DmlOperationKind.Ddl,
                RawSql = sql,
                TargetTable = ddlTableMatch.Success ? NormalizeIdentifier(ddlTableMatch.Groups[1].Value) : string.Empty,
                Warning = "DDL statements (DROP / TRUNCATE / ALTER) may auto-commit or acquire schema-level locks depending on the database engine."
            };
        }

        if (Regex.IsMatch(masked, @"^\s*DELETE\b", RegexOptions.IgnoreCase))
        {
            return AnalyzeDelete(sql, trimmed, masked);
        }

        if (Regex.IsMatch(masked, @"^\s*UPDATE\b", RegexOptions.IgnoreCase))
        {
            return AnalyzeUpdate(sql, trimmed, masked);
        }

        if (Regex.IsMatch(masked, @"^\s*INSERT\b", RegexOptions.IgnoreCase))
        {
            var insMatch = Regex.Match(trimmed, $@"^\s*INSERT\s+(?:INTO\s+)?({IdentPattern})", RegexOptions.IgnoreCase);
            return new DmlStatementInfo
            {
                Kind = DmlOperationKind.Insert,
                RawSql = sql,
                TargetTable = insMatch.Success ? NormalizeIdentifier(insMatch.Groups[1].Value) : string.Empty
            };
        }

        return new DmlStatementInfo
        {
            Kind = DmlOperationKind.Unsupported,
            RawSql = sql,
            Warning = "Only UPDATE, DELETE, and INSERT statements are supported for Blast-Radius Dry Run."
        };
    }

    private static DmlStatementInfo AnalyzeDelete(string rawSql, string trimmed, string masked)
    {
        // Form 1: DELETE [FROM] table [AS alias] [WHERE ...]
        // Form 2: DELETE alias FROM table [AS alias] [JOIN ...] [WHERE ...]
        string targetTable = string.Empty;
        string? alias = null;
        string? fromJoinClause = null;

        var joinDeleteMatch = Regex.Match(
            masked,
            $@"^\s*DELETE\s+(?!FROM\b)({IdentPattern})\s+FROM\s+({IdentPattern})(?:\s+(?:AS\s+)?([\w]+))?",
            RegexOptions.IgnoreCase);

        if (joinDeleteMatch.Success)
        {
            targetTable = ExtractSlice(trimmed, joinDeleteMatch.Groups[2]);
            alias = joinDeleteMatch.Groups[3].Success ? joinDeleteMatch.Groups[3].Value : ExtractSlice(trimmed, joinDeleteMatch.Groups[1]);
        }
        else
        {
            var simpleDeleteMatch = Regex.Match(
                masked,
                $@"^\s*DELETE\s+(?:FROM\s+)?({IdentPattern})(?:\s+(?:AS\s+)?(?!WHERE\b|USING\b|RETURNING\b|OUTPUT\b)([\w]+))?",
                RegexOptions.IgnoreCase);
            if (simpleDeleteMatch.Success)
            {
                targetTable = ExtractSlice(trimmed, simpleDeleteMatch.Groups[1]);
                if (simpleDeleteMatch.Groups[2].Success)
                {
                    alias = simpleDeleteMatch.Groups[2].Value;
                }
            }
        }

        string? whereClause = ExtractTopLevelWhere(trimmed, masked);

        return new DmlStatementInfo
        {
            Kind = DmlOperationKind.Delete,
            RawSql = rawSql,
            TargetTable = NormalizeIdentifier(targetTable),
            TableAlias = alias,
            FromJoinClause = fromJoinClause,
            WhereClause = whereClause,
            IsUnfilteredMutation = string.IsNullOrWhiteSpace(whereClause),
            Warning = string.IsNullOrWhiteSpace(whereClause)
                ? "No WHERE clause detected — this DELETE will remove EVERY row in the table!"
                : null
        };
    }

    private static DmlStatementInfo AnalyzeUpdate(string rawSql, string trimmed, string masked)
    {
        // Match: UPDATE <target> [AS <alias>] SET ... [FROM <realTable> [AS <alias>]] [WHERE ...]
        var headMatch = Regex.Match(
            masked,
            $@"^\s*UPDATE\s+({IdentPattern})(?:\s+(?:AS\s+)?(?!SET\b)([\w]+))?\s+SET\b",
            RegexOptions.IgnoreCase);

        string targetTable = headMatch.Success ? ExtractSlice(trimmed, headMatch.Groups[1]) : string.Empty;
        string? alias = headMatch.Success && headMatch.Groups[2].Success ? headMatch.Groups[2].Value : null;

        int setStart = headMatch.Success ? headMatch.Index + headMatch.Length : -1;
        int whereIdx = FindTopLevelKeywordIndex(masked, "WHERE", Math.Max(0, setStart));
        int fromIdx = FindTopLevelKeywordIndex(masked, "FROM", Math.Max(0, setStart));

        int setEnd = trimmed.Length;
        if (fromIdx > setStart && (whereIdx < 0 || fromIdx < whereIdx)) setEnd = fromIdx;
        else if (whereIdx > setStart) setEnd = whereIdx;

        var assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (setStart >= 0 && setEnd > setStart)
        {
            string setSegment = trimmed.Substring(setStart, setEnd - setStart).Trim();
            foreach (var part in SplitTopLevelCommas(setSegment))
            {
                int eqIdx = FindTopLevelEquals(part);
                if (eqIdx > 0)
                {
                    string col = part.Substring(0, eqIdx).Trim();
                    int dotIdx = col.LastIndexOf('.');
                    if (dotIdx >= 0 && dotIdx < col.Length - 1)
                    {
                        col = col.Substring(dotIdx + 1);
                    }
                    col = col.Trim('[', ']', '"', '`', ' ');
                    string expr = part.Substring(eqIdx + 1).Trim();
                    if (!string.IsNullOrEmpty(col))
                    {
                        assignments[col] = expr;
                    }
                }
            }
        }

        string? fromJoin = null;
        if (fromIdx > setStart)
        {
            int fromEnd = whereIdx > fromIdx ? whereIdx : trimmed.Length;
            fromJoin = trimmed.Substring(fromIdx + 4, fromEnd - (fromIdx + 4)).Trim();

            // Check if targetTable was actually an alias defined in FROM (MSSQL style: UPDATE u SET ... FROM dbo.Users u)
            if (alias == null && !string.IsNullOrWhiteSpace(targetTable))
            {
                var fromMatch = Regex.Match(fromJoin, $@"^({IdentPattern})\s+(?:AS\s+)?([\w]+)\b", RegexOptions.IgnoreCase);
                if (fromMatch.Success && string.Equals(fromMatch.Groups[2].Value, targetTable.Trim('[', ']', '"', '`'), StringComparison.OrdinalIgnoreCase))
                {
                    alias = targetTable.Trim('[', ']', '"', '`');
                    targetTable = fromMatch.Groups[1].Value;
                }
            }
        }

        string? whereClause = whereIdx >= 0 ? ExtractWhereFromIndex(trimmed, masked, whereIdx) : null;

        return new DmlStatementInfo
        {
            Kind = DmlOperationKind.Update,
            RawSql = rawSql,
            TargetTable = NormalizeIdentifier(targetTable),
            TableAlias = alias,
            FromJoinClause = fromJoin,
            WhereClause = whereClause,
            SetAssignments = assignments,
            IsUnfilteredMutation = string.IsNullOrWhiteSpace(whereClause),
            Warning = string.IsNullOrWhiteSpace(whereClause)
                ? "No WHERE clause detected — this UPDATE will modify EVERY row in the table!"
                : null
        };
    }

    public static string BuildBeforeSelectSql(DmlStatementInfo info, DatabaseType dbType, int previewLimit = 250)
    {
        if (string.IsNullOrWhiteSpace(info.TargetTable)) return string.Empty;

        string quotedTable = QueryResultTableViewModel.FormatIdentifier(info.TargetTable, dbType);
        string aliasSuffix = !string.IsNullOrWhiteSpace(info.TableAlias) ? $" AS {info.TableAlias}" : string.Empty;
        string selectPrefix = dbType == DatabaseType.MSSQL ? $"SELECT TOP {previewLimit}" : "SELECT";
        string selectCols = !string.IsNullOrWhiteSpace(info.TableAlias) ? $"{info.TableAlias}.*" : "*";
        string limitSuffix = dbType == DatabaseType.MSSQL ? string.Empty : $" LIMIT {previewLimit}";

        if (!string.IsNullOrWhiteSpace(info.FromJoinClause))
        {
            string wherePart = !string.IsNullOrWhiteSpace(info.WhereClause) ? $" WHERE {info.WhereClause}" : string.Empty;
            return $"{selectPrefix} {selectCols} FROM {info.FromJoinClause}{wherePart}{limitSuffix};";
        }

        string where = !string.IsNullOrWhiteSpace(info.WhereClause) ? $" WHERE {info.WhereClause}" : string.Empty;
        return $"{selectPrefix} {selectCols} FROM {quotedTable}{aliasSuffix}{where}{limitSuffix};";
    }

    public static string BuildCountSql(DmlStatementInfo info, DatabaseType dbType)
    {
        if (string.IsNullOrWhiteSpace(info.TargetTable)) return string.Empty;

        string quotedTable = QueryResultTableViewModel.FormatIdentifier(info.TargetTable, dbType);
        string aliasSuffix = !string.IsNullOrWhiteSpace(info.TableAlias) ? $" AS {info.TableAlias}" : string.Empty;

        if (!string.IsNullOrWhiteSpace(info.FromJoinClause))
        {
            string wherePart = !string.IsNullOrWhiteSpace(info.WhereClause) ? $" WHERE {info.WhereClause}" : string.Empty;
            return $"SELECT COUNT(*) FROM {info.FromJoinClause}{wherePart};";
        }

        string where = !string.IsNullOrWhiteSpace(info.WhereClause) ? $" WHERE {info.WhereClause}" : string.Empty;
        return $"SELECT COUNT(*) FROM {quotedTable}{aliasSuffix}{where};";
    }

    public static string BuildByKeysSelectSql(
        string tableName,
        IReadOnlyList<string> pkColumns,
        IReadOnlyList<QueryResultRow> referenceRows,
        DatabaseType dbType,
        int limit = 250)
    {
        if (string.IsNullOrWhiteSpace(tableName) || referenceRows.Count == 0) return string.Empty;

        string quotedTable = QueryResultTableViewModel.FormatIdentifier(tableName, dbType);

        if (pkColumns.Count == 1)
        {
            string pk = pkColumns[0];
            var vals = referenceRows
                .Select(r => r[pk])
                .Where(v => !string.IsNullOrWhiteSpace(v) && !v.Equals("NULL", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .Select(v => EditCellModalViewModel.FormatLiteralOrNumber(v, dbType))
                .ToList();

            if (vals.Count > 0)
            {
                string quotedPk = QueryResultTableViewModel.FormatIdentifier(pk, dbType);
                return $"SELECT * FROM {quotedTable} WHERE {quotedPk} IN ({string.Join(", ", vals)});";
            }
        }
        else if (pkColumns.Count > 1)
        {
            var clauses = new List<string>();
            foreach (var row in referenceRows.Take(limit))
            {
                var parts = new List<string>();
                foreach (var pk in pkColumns)
                {
                    string val = row[pk];
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        parts.Add($"{QueryResultTableViewModel.FormatIdentifier(pk, dbType)} = {EditCellModalViewModel.FormatLiteralOrNumber(val, dbType)}");
                    }
                }
                if (parts.Count == pkColumns.Count)
                {
                    clauses.Add($"({string.Join(" AND ", parts)})");
                }
            }
            if (clauses.Count > 0)
            {
                return $"SELECT * FROM {quotedTable} WHERE {string.Join(" OR ", clauses)};";
            }
        }

        return string.Empty;
    }

    private static string NormalizeIdentifier(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var parts = raw.Split('.');
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = parts[i].Trim().Trim('[', ']', '"', '`');
        }
        return string.Join(".", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    private static string ExtractSlice(string original, Group group)
    {
        if (!group.Success || group.Index + group.Length > original.Length) return string.Empty;
        return original.Substring(group.Index, group.Length);
    }

    private static string? ExtractTopLevelWhere(string original, string masked)
    {
        int whereIdx = FindTopLevelKeywordIndex(masked, "WHERE", 0);
        return whereIdx >= 0 ? ExtractWhereFromIndex(original, masked, whereIdx) : null;
    }

    private static string? ExtractWhereFromIndex(string original, string masked, int whereIdx)
    {
        int afterWhere = whereIdx + 5;
        if (afterWhere >= original.Length) return null;

        int endIdx = original.Length;
        foreach (var stopKw in new[] { "RETURNING", "OUTPUT", "ORDER", "LIMIT" })
        {
            int idx = FindTopLevelKeywordIndex(masked, stopKw, afterWhere);
            if (idx > afterWhere && idx < endIdx)
            {
                endIdx = idx;
            }
        }

        string clause = original.Substring(afterWhere, endIdx - afterWhere).Trim().TrimEnd(';').Trim();
        return string.IsNullOrWhiteSpace(clause) ? null : clause;
    }

    private static string StripLeadingComments(string sql)
    {
        int i = 0;
        while (i < sql.Length)
        {
            while (i < sql.Length && char.IsWhiteSpace(sql[i])) i++;
            if (i + 1 < sql.Length && sql[i] == '-' && sql[i + 1] == '-')
            {
                int nl = sql.IndexOf('\n', i);
                i = nl >= 0 ? nl + 1 : sql.Length;
                continue;
            }
            if (i + 1 < sql.Length && sql[i] == '/' && sql[i + 1] == '*')
            {
                int end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end >= 0 ? end + 2 : sql.Length;
                continue;
            }
            break;
        }
        return i < sql.Length ? sql.Substring(i) : string.Empty;
    }

    /// <summary>
    /// Masks string literals and comments with spaces (preserving exact character indices)
    /// so structural keyword searches never match inside quotes or comments.
    /// </summary>
    private static string MaskLiteralsAndComments(string sql)
    {
        var sb = new StringBuilder(sql.Length);
        int i = 0;
        while (i < sql.Length)
        {
            if (i + 1 < sql.Length && sql[i] == '-' && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n')
                {
                    sb.Append(' ');
                    i++;
                }
                continue;
            }

            if (i + 1 < sql.Length && sql[i] == '/' && sql[i + 1] == '*')
            {
                sb.Append("  ");
                i += 2;
                while (i < sql.Length)
                {
                    if (i + 1 < sql.Length && sql[i] == '*' && sql[i + 1] == '/')
                    {
                        sb.Append("  ");
                        i += 2;
                        break;
                    }
                    sb.Append(' ');
                    i++;
                }
                continue;
            }

            if (sql[i] == '\'')
            {
                sb.Append('\'');
                i++;
                while (i < sql.Length)
                {
                    if (sql[i] == '\'' && i + 1 < sql.Length && sql[i + 1] == '\'')
                    {
                        sb.Append("  ");
                        i += 2;
                        continue;
                    }
                    if (sql[i] == '\'')
                    {
                        sb.Append('\'');
                        i++;
                        break;
                    }
                    sb.Append(' ');
                    i++;
                }
                continue;
            }

            sb.Append(sql[i]);
            i++;
        }
        return sb.ToString();
    }

    private static int FindTopLevelKeywordIndex(string masked, string keyword, int startIndex)
    {
        int depth = 0;
        for (int i = startIndex; i <= masked.Length - keyword.Length; i++)
        {
            char c = masked[i];
            if (c == '(') { depth++; continue; }
            if (c == ')') { if (depth > 0) depth--; continue; }
            if (depth != 0) continue;

            bool leftBoundary = i == 0 || !IsIdentChar(masked[i - 1]);
            bool rightBoundary = i + keyword.Length == masked.Length || !IsIdentChar(masked[i + keyword.Length]);
            if (leftBoundary && rightBoundary &&
                string.Compare(masked, i, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                return i;
            }
        }
        return -1;
    }

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static List<string> SplitTopLevelCommas(string text)
    {
        var list = new List<string>();
        int depth = 0;
        bool inQuote = false;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\'' && (i == 0 || text[i - 1] != '\\')) inQuote = !inQuote;
            if (inQuote) continue;
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == ',' && depth == 0)
            {
                list.Add(text.Substring(start, i - start));
                start = i + 1;
            }
        }
        if (start < text.Length)
        {
            list.Add(text.Substring(start));
        }
        return list;
    }

    private static int FindTopLevelEquals(string text)
    {
        int depth = 0;
        bool inQuote = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\'') inQuote = !inQuote;
            if (inQuote) continue;
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == '=' && depth == 0) return i;
        }
        return -1;
    }
}
