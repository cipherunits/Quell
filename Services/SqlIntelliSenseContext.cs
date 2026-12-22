using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Quell.Services.DatabaseProviders;
using Quell.Services.DemoData;

namespace Quell.Services;

public enum SqlCompletionContext
{
    General,
    Table,
    Column
}

public sealed record SqlTableReference(string TableName, string? Alias = null)
{
    public string BareTableName
    {
        get
        {
            int dot = TableName.LastIndexOf('.');
            return dot >= 0 && dot < TableName.Length - 1 ? TableName[(dot + 1)..] : TableName;
        }
    }
}

public sealed record SqlColumnSuggestion(
    string TableName,
    string FullTableName,
    string ColumnName,
    string DataType,
    bool IsPrimaryKey,
    bool IsForeignKey,
    string? ForeignKeyTarget);

public sealed record SqlSuggestionResult(
    List<SqlCompletionData> Items,
    List<string> MissingTablesToLoad,
    SqlCompletionContext Context,
    bool QualifiedColumnsOnly,
    bool HasSchemaDotContext);

/// <summary>
/// Pure SQL context parser, column-suggestion resolver, and ranking engine for editor IntelliSense.
/// </summary>
public static class SqlIntelliSenseContext
{
    private static readonly HashSet<string> TableContextKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "FROM", "JOIN", "INTO", "UPDATE", "TABLE", "TRUNCATE", "REFERENCES", "DESCRIBE", "DESC"
    };

    private static readonly HashSet<string> RoutineContextKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "EXEC", "EXECUTE", "CALL"
    };

    private static readonly HashSet<string> HighPriorityKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "INSERT", "UPDATE", "DELETE", "JOIN", "INNER JOIN", "LEFT JOIN",
        "CREATE", "TABLE", "GROUP BY", "ORDER BY", "HAVING", "LIMIT", "OFFSET", "UNION", "VALUES",
        "ALTER", "DROP", "EXEC", "WITH", "SET", "AND", "OR", "NOT", "IN", "AS", "BY", "ON", "TOP", "DISTINCT"
    };

    private static readonly HashSet<string> ClauseBoundaryKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "GROUP", "ORDER", "HAVING", "LIMIT", "OFFSET", "FETCH",
        "UNION", "INTERSECT", "EXCEPT", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS",
        "OUTER", "NATURAL", "ON", "USING", "SET", "VALUES", "INTO", "OUTPUT", "RETURNING",
        "WHEN", "THEN", "ELSE", "END", "CASE", "AND", "OR", "NOT", "AS", "IS", "WINDOW", "QUALIFY",
        "FOR", "OPTION", "GO", "DECLARE", "BEGIN", "COMMIT", "ROLLBACK",
        "WITH", "TOP", "DISTINCT", "PIVOT", "UNPIVOT", "TABLESAMPLE", "FORCE", "USE", "IGNORE",
        "APPLY", "LATERAL", "ONLY", "OPTIMIZE", "WAITFOR", "LOOP", "HASH", "MERGE", "REMOTE",
        "STRAIGHT_JOIN", "SEMI", "ANTI", "CONFLICT", "RETURNS", "OVER", "PARTITION", "PERCENT"
    };

    private static readonly HashSet<string> ColumnContextKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "DISTINCT", "TOP", "WHERE", "AND", "OR", "NOT", "ON", "SET", "HAVING",
        "BY", "WHEN", "THEN", "ELSE", "CASE", "LIKE", "ILIKE", "IN",
        "BETWEEN", "EXISTS", "OVER", "RETURNING", "OUTPUT"
    };

    private const string IdentifierPattern = @"(?:\[[^\]]+\]|""[^""]+""|`[^`]+`|[A-Za-z_][A-Za-z0-9_$#]*)";
    private const string QualifiedTablePattern = IdentifierPattern + @"(?:\s*\.\s*" + IdentifierPattern + @"){0,2}";

    private static readonly Regex TableRefRegex = new(
        @"\b(?:FROM|JOIN|UPDATE|INTO|DELETE\s+(?:TOP\s*\([^)]*\)\s*(?:PERCENT\s+)?)?(?:FROM\s+)?)\s*(" + QualifiedTablePattern + @")(?:\s+(?:AS\s+)?([A-Za-z_][A-Za-z0-9_]*))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FromListRegex = new(
        @"\bFROM\s+([^;]+?)(?=\b(?:WHERE|GROUP\s+BY|ORDER\s+BY|HAVING|LIMIT|OFFSET|UNION|INTERSECT|EXCEPT|SET|INNER\s+JOIN|LEFT\s+(?:OUTER\s+)?JOIN|RIGHT\s+(?:OUTER\s+)?JOIN|FULL\s+(?:OUTER\s+)?JOIN|CROSS\s+(?:JOIN|APPLY)|OUTER\s+APPLY|NATURAL\s+JOIN|JOIN|ON|RETURNING|OUTPUT|WITH\s*\()\b|$)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex SingleTableEntryRegex = new(
        @"^\s*(" + QualifiedTablePattern + @")(?:\s+(?:AS\s+)?([A-Za-z_][A-Za-z0-9_]*))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CteNameRegex = new(
        @"(?:\bWITH|,)\s*(" + IdentifierPattern + @")\s*(?:\([^)]*\))?\s+AS\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TokenRegex = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);

    public static bool IsTableContext(string? textBeforeWord)
    {
        if (string.IsNullOrWhiteSpace(textBeforeWord)) return false;

        string masked = StripTrailingOpeningQuote(MaskCommentsAndStrings(textBeforeWord));
        string lastToken = GetLastIdentifierToken(masked);
        return !string.IsNullOrEmpty(lastToken) && TableContextKeywords.Contains(lastToken);
    }

    public static bool IsRoutineContext(string? textBeforeWord)
    {
        if (string.IsNullOrWhiteSpace(textBeforeWord)) return false;

        string masked = StripTrailingOpeningQuote(MaskCommentsAndStrings(textBeforeWord));
        string lastToken = GetLastIdentifierToken(masked);
        return !string.IsNullOrEmpty(lastToken) && RoutineContextKeywords.Contains(lastToken);
    }

    /// <summary>
    /// Returns the identifier or alias immediately before a trailing dot (e.g. "p" from "WHERE p.",
    /// "dbo" from "FROM [dbo].[", or "dbo.Profiles" from "WHERE dbo.Profiles."), or null when not in qualified dot position.
    /// </summary>
    public static string? GetQualifierBeforeWord(string? textBeforeWord)
    {
        if (string.IsNullOrWhiteSpace(textBeforeWord)) return null;

        string trimmed = StripTrailingOpeningQuote(textBeforeWord);
        if (!trimmed.EndsWith('.')) return null;

        int end = trimmed.Length - 1;
        while (end > 0 && char.IsWhiteSpace(trimmed[end - 1])) end--;
        if (end <= 0) return null;

        int start = end;
        while (start > 0)
        {
            char c = trimmed[start - 1];
            if (char.IsLetterOrDigit(c) || c is '_' or '.' or '[' or ']' or '"' or '`')
            {
                start--;
            }
            else
            {
                break;
            }
        }

        string raw = trimmed.Substring(start, end - start).Trim();
        return string.IsNullOrWhiteSpace(raw) ? null : CleanQualifiedIdentifier(raw);
    }

    public static SqlCompletionContext DetectContext(string? textBeforeWord)
    {
        if (string.IsNullOrWhiteSpace(textBeforeWord)) return SqlCompletionContext.General;

        if (GetQualifierBeforeWord(textBeforeWord) != null)
        {
            return SqlCompletionContext.Column;
        }

        string masked = MaskCommentsAndStrings(textBeforeWord);
        string trimmed = StripTrailingOpeningQuote(masked);
        if (trimmed.Length == 0) return SqlCompletionContext.General;

        if (IsInsertColumnListContext(trimmed))
        {
            return SqlCompletionContext.Column;
        }

        char lastChar = trimmed[^1];
        if (lastChar is ',' or '(' or '=' or '<' or '>' or '!' or '+' or '-' or '*' or '/')
        {
            // Check if we're in a FROM clause right after a comma (e.g. "FROM Users, ")
            string? activeClause = GetActiveClauseKeyword(trimmed);
            if (lastChar == ',' && string.Equals(activeClause, "FROM", StringComparison.OrdinalIgnoreCase))
            {
                return SqlCompletionContext.Table;
            }
            if (activeClause != null && ColumnContextKeywords.Contains(activeClause))
            {
                return SqlCompletionContext.Column;
            }
        }

        string lastToken = GetLastIdentifierToken(trimmed);
        if (TableContextKeywords.Contains(lastToken))
        {
            return SqlCompletionContext.Table;
        }

        if (string.Equals(lastToken, "NOT", StringComparison.OrdinalIgnoreCase) &&
            IsPrecededByKeyword(trimmed, "IS"))
        {
            return SqlCompletionContext.General;
        }

        if (ColumnContextKeywords.Contains(lastToken))
        {
            return SqlCompletionContext.Column;
        }

        string? clause = GetActiveClauseKeyword(trimmed);
        if (string.Equals(clause, "NOT", StringComparison.OrdinalIgnoreCase) &&
            IsPrecededByKeyword(trimmed, "IS"))
        {
            return SqlCompletionContext.General;
        }

        if (clause != null && ColumnContextKeywords.Contains(clause))
        {
            return SqlCompletionContext.Column;
        }

        return SqlCompletionContext.General;
    }

    /// <summary>
    /// Isolates the single SQL statement containing caretOffset (split on semicolons outside quotes/comments).
    /// </summary>
    public static string ExtractCurrentStatement(string? fullSql, int caretOffset)
    {
        if (string.IsNullOrEmpty(fullSql)) return string.Empty;

        int safeCaret = Math.Clamp(caretOffset, 0, fullSql.Length);
        int stmtStart = 0;
        int stmtEnd = fullSql.Length;
        bool inSingleQuote = false;
        bool inLineComment = false;
        bool inBlockComment = false;

        for (int i = 0; i < fullSql.Length; i++)
        {
            char c = fullSql[i];
            char next = i + 1 < fullSql.Length ? fullSql[i + 1] : '\0';

            if (inLineComment)
            {
                if (c == '\n') inLineComment = false;
                continue;
            }
            if (inBlockComment)
            {
                if (c == '*' && next == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                continue;
            }
            if (inSingleQuote)
            {
                if (c == '\'' && next == '\'')
                {
                    i++;
                }
                else if (c == '\'')
                {
                    inSingleQuote = false;
                }
                continue;
            }

            if (c == '-' && next == '-')
            {
                inLineComment = true;
                i++;
                continue;
            }
            if (c == '/' && next == '*')
            {
                inBlockComment = true;
                i++;
                continue;
            }
            if (c == '\'')
            {
                inSingleQuote = true;
                continue;
            }

            if (c == ';')
            {
                if (i < safeCaret)
                {
                    stmtStart = i + 1;
                }
                else
                {
                    stmtEnd = i;
                    break;
                }
            }
        }

        return fullSql.Substring(stmtStart, Math.Max(0, stmtEnd - stmtStart));
    }

    public static List<SqlTableReference> ExtractTableReferences(string? statementSql)
    {
        var results = new List<SqlTableReference>();
        if (string.IsNullOrWhiteSpace(statementSql)) return results;

        string masked = MaskCommentsAndStrings(statementSql);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRef(string rawTable, string? rawAlias)
        {
            string table = CleanQualifiedIdentifier(rawTable);
            if (string.IsNullOrWhiteSpace(table) || ClauseBoundaryKeywords.Contains(table)) return;

            string? alias = null;
            if (!string.IsNullOrWhiteSpace(rawAlias))
            {
                string candidate = rawAlias.Trim();
                if (!ClauseBoundaryKeywords.Contains(candidate))
                {
                    alias = candidate;
                }
            }

            string key = $"{table}|{alias ?? string.Empty}";
            if (seen.Add(key))
            {
                results.Add(new SqlTableReference(table, alias));
            }
        }

        foreach (Match match in TableRefRegex.Matches(masked))
        {
            string tableGroup = match.Groups[1].Value;
            // Skip table-valued function invocations like "FROM dbo.MyFunc(1, 2)"
            int afterTable = match.Groups[1].Index + match.Groups[1].Length;
            int peek = afterTable;
            while (peek < masked.Length && char.IsWhiteSpace(masked[peek])) peek++;
            if (peek < masked.Length && masked[peek] == '(' &&
                !match.Value.StartsWith("INTO", StringComparison.OrdinalIgnoreCase) &&
                !match.Value.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Skip incomplete qualified prefixes ending with a dangling dot (e.g. "FROM sales.")
            if (peek < masked.Length && masked[peek] == '.')
            {
                continue;
            }

            AddRef(tableGroup, match.Groups[2].Success ? match.Groups[2].Value : null);
        }

        // Also handle comma-separated tables inside FROM a, b AS b1 (without splitting inside parens)
        foreach (Match fromMatch in FromListRegex.Matches(masked))
        {
            string listText = fromMatch.Groups[1].Value;
            foreach (string entry in SplitTopLevelCommas(listText))
            {
                var m = SingleTableEntryRegex.Match(entry);
                if (!m.Success) continue;

                int afterTable = m.Groups[1].Index + m.Groups[1].Length;
                int peek = afterTable;
                while (peek < entry.Length && char.IsWhiteSpace(entry[peek])) peek++;
                if (peek < entry.Length && (entry[peek] == '(' || entry[peek] == '.')) continue;

                AddRef(m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : null);
            }
        }

        return results;
    }

    public static HashSet<string> ExtractCteNames(string? statementSql)
    {
        var ctes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(statementSql)) return ctes;

        string masked = MaskCommentsAndStrings(statementSql);
        foreach (Match m in CteNameRegex.Matches(masked))
        {
            string name = CleanQualifiedIdentifier(m.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(name) && !ClauseBoundaryKeywords.Contains(name))
            {
                ctes.Add(name);
            }
        }
        return ctes;
    }

    public static List<SqlTableReference> MatchQualifierTables(
        IReadOnlyList<SqlTableReference> statementRefs,
        string qualifier,
        IReadOnlyList<TableMetadata> activeTables)
    {
        var matches = new List<SqlTableReference>();
        if (string.IsNullOrWhiteSpace(qualifier)) return matches;

        string cleanQual = CleanQualifiedIdentifier(qualifier);
        bool qualHasSchema = cleanQual.Contains('.');

        // 1. Alias match inside current statement (e.g. "p." for "FROM Profiles p")
        if (!qualHasSchema)
        {
            foreach (var r in statementRefs)
            {
                if (!string.IsNullOrWhiteSpace(r.Alias) &&
                    r.Alias.Equals(cleanQual, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(r);
                }
            }
            if (matches.Count > 0) return matches;
        }

        // 2. Exact table full-name match inside current statement (e.g. "dbo.Profiles.")
        foreach (var r in statementRefs)
        {
            if (r.TableName.Equals(cleanQual, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(r);
            }
        }
        if (matches.Count > 0) return matches;

        // 3. Bare table name match inside current statement (only when qualifier has no schema prefix)
        if (!qualHasSchema)
        {
            foreach (var r in statementRefs)
            {
                if (r.BareTableName.Equals(cleanQual, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(r);
                }
            }
            if (matches.Count > 0) return matches;
        }

        // 4. Fallback: match active database table directly (e.g. user typed "Profiles." before "FROM")
        var activeMatch = FindBestActiveTableMatch(cleanQual, activeTables);
        if (activeMatch != null)
        {
            matches.Add(new SqlTableReference(activeMatch.FullName));
        }

        return matches;
    }

    public static List<SqlColumnSuggestion> ResolveColumns(
        IReadOnlyList<SqlTableReference> targetTables,
        IReadOnlyList<TableMetadata> activeTables,
        Func<string, TableSchemaDetail?> cachedSchemaLookup,
        bool allowDemoFallback,
        out List<string> missingTableNames)
    {
        var suggestions = new List<SqlColumnSuggestion>();
        missingTableNames = new List<string>();
        var seenCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var tableRef in targetTables)
        {
            bool hasExplicitSchema = tableRef.TableName.Contains('.');
            var matchedMeta = FindBestActiveTableMatch(tableRef.TableName, activeTables);

            string lookupKey = matchedMeta?.FullName ?? tableRef.TableName;
            string displayTable = matchedMeta?.TableName ?? tableRef.BareTableName;

            TableSchemaDetail? schema = cachedSchemaLookup(lookupKey);
            if (schema == null && !string.Equals(lookupKey, tableRef.TableName, StringComparison.OrdinalIgnoreCase))
            {
                schema = cachedSchemaLookup(tableRef.TableName);
            }
            if (schema == null && !hasExplicitSchema)
            {
                schema = cachedSchemaLookup(tableRef.BareTableName);
            }

            if (schema != null && schema.Columns.Count > 0)
            {
                foreach (var col in schema.Columns)
                {
                    if (string.IsNullOrWhiteSpace(col.Name)) continue;
                    string dedupeKey = $"{schema.FullName}|{col.Name}";
                    if (!seenCols.Add(dedupeKey)) continue;

                    string? fkTarget = col.ForeignKey != null
                        ? $"{col.ForeignKey.TargetTable}.{col.ForeignKey.TargetColumn}"
                        : null;

                    suggestions.Add(new SqlColumnSuggestion(
                        schema.TableName,
                        schema.FullName,
                        col.Name,
                        col.FormattedDataType,
                        col.IsPrimaryKey,
                        col.IsForeignKey,
                        fkTarget));
                }
                continue;
            }

            if (allowDemoFallback && DemoDataProvider.IsSampleTableName(tableRef.BareTableName))
            {
                var sampleCols = DemoDataProvider.GetSampleSchemaColumns(tableRef.BareTableName);
                foreach (var col in sampleCols)
                {
                    if (string.IsNullOrWhiteSpace(col.Name)) continue;
                    string dedupeKey = $"{displayTable}|{col.Name}";
                    if (!seenCols.Add(dedupeKey)) continue;

                    suggestions.Add(new SqlColumnSuggestion(
                        displayTable,
                        displayTable,
                        col.Name,
                        col.DataType,
                        col.IsPrimaryKey,
                        col.IsForeignKey,
                        null));
                }
                continue;
            }

            if (seenMissing.Add(lookupKey))
            {
                missingTableNames.Add(lookupKey);
            }
        }

        return suggestions;
    }

    public static double GetKeywordPriority(string kw, string query)
    {
        double score = 100.0;
        if (kw.Equals("SELECT", StringComparison.OrdinalIgnoreCase)) score += 1000.0;
        else if (kw.Equals("FROM", StringComparison.OrdinalIgnoreCase)) score += 900.0;
        else if (kw.Equals("WHERE", StringComparison.OrdinalIgnoreCase)) score += 800.0;
        else if (kw.Equals("INSERT", StringComparison.OrdinalIgnoreCase) || kw.Equals("INSERT INTO", StringComparison.OrdinalIgnoreCase)) score += 750.0;
        else if (kw.Equals("UPDATE", StringComparison.OrdinalIgnoreCase)) score += 700.0;
        else if (kw.Equals("DELETE", StringComparison.OrdinalIgnoreCase) || kw.Equals("DELETE FROM", StringComparison.OrdinalIgnoreCase)) score += 650.0;
        else if (HighPriorityKeywords.Contains(kw)) score += 500.0;

        if (!string.IsNullOrEmpty(query) && kw.StartsWith(query, StringComparison.OrdinalIgnoreCase)) score += 300.0;
        return score;
    }

    public static double GetSnippetPriority(string snipKeyword, string query)
    {
        double score = 150.0;
        if (snipKeyword.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)) score += 950.0;
        else if (snipKeyword.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)) score += 700.0;
        else if (snipKeyword.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)) score += 680.0;

        if (!string.IsNullOrEmpty(query) && snipKeyword.StartsWith(query, StringComparison.OrdinalIgnoreCase)) score += 250.0;
        return score;
    }

    public static SqlSuggestionResult BuildSuggestions(
        string currentWord,
        bool showAll,
        string? textBefore,
        string? fullText,
        int caretOffset,
        IReadOnlyList<TableMetadata> activeTables,
        string? activeDatabaseName,
        IReadOnlyList<string> keywords,
        IReadOnlyList<SqlSnippet> snippets,
        Func<string, TableSchemaDetail?> cachedSchemaLookup,
        bool isConnected,
        bool allowDemoFallback,
        IReadOnlyList<TableMetadata>? activeRoutines = null)
    {
        currentWord ??= string.Empty;
        string effectiveSql = !string.IsNullOrEmpty(fullText)
            ? fullText
            : ((textBefore ?? string.Empty) + currentWord);
        int effectiveCaret = caretOffset >= 0 ? caretOffset : effectiveSql.Length;
        string currentStatement = ExtractCurrentStatement(effectiveSql, effectiveCaret);
        var statementRefs = ExtractTableReferences(currentStatement);
        var cteNames = ExtractCteNames(currentStatement);

        string? qualifier = GetQualifierBeforeWord(textBefore);
        var context = DetectContext(textBefore);
        bool inTableContext = context == SqlCompletionContext.Table;
        bool inColumnContext = context == SqlCompletionContext.Column;
        bool inRoutineContext = IsRoutineContext(textBefore);
        bool afterDeleteKeyword = !inTableContext &&
            string.Equals(GetLastIdentifierToken(StripTrailingOpeningQuote(MaskCommentsAndStrings(textBefore ?? string.Empty))), "DELETE", StringComparison.OrdinalIgnoreCase);

        List<SqlTableReference> columnTargetTables;
        bool hasSchemaDotContext = false;
        string? matchedSchemaName = null;
        if (!string.IsNullOrWhiteSpace(qualifier))
        {
            matchedSchemaName = ResolveSchemaQualifier(qualifier, activeTables, activeDatabaseName);
            bool matchesSchema = matchedSchemaName != null;
            bool matchesAlias = !qualifier.Contains('.') && statementRefs.Any(r =>
                !string.IsNullOrWhiteSpace(r.Alias) && r.Alias.Equals(qualifier, StringComparison.OrdinalIgnoreCase));
            bool matchesRealTable = FindBestActiveTableMatch(qualifier, activeTables) != null;

            if (matchesSchema && !matchesAlias && !matchesRealTable)
            {
                columnTargetTables = new List<SqlTableReference>();
                hasSchemaDotContext = true;
                inTableContext = true;
                inColumnContext = false;
            }
            else
            {
                columnTargetTables = SqlIntelliSenseContext.MatchQualifierTables(statementRefs, qualifier, activeTables);
                if (columnTargetTables.Count == 0 && matchesSchema)
                {
                    hasSchemaDotContext = true;
                    inTableContext = true;
                    inColumnContext = false;
                }
            }
        }
        else if (statementRefs.Count > 0 && !inTableContext)
        {
            columnTargetTables = statementRefs;
        }
        else
        {
            columnTargetTables = new List<SqlTableReference>();
        }

        // Remove known CTE names so we don't try to fetch non-existent DB tables
        var resolvableTargets = columnTargetTables
            .Where(t => t.TableName.Contains('.') || !cteNames.Contains(t.TableName))
            .ToList();

        List<string> missingTables = new();
        var resolvedColumns = resolvableTargets.Count > 0
            ? ResolveColumns(
                resolvableTargets,
                activeTables,
                cachedSchemaLookup,
                allowDemoFallback,
                out missingTables)
            : new List<SqlColumnSuggestion>();

        // Never spam background schema loads for partial words or tables that don't exist in activeTables
        var missingToLoad = new List<string>();
        if (isConnected)
        {
            if (missingTables.Count > 0)
            {
                foreach (var tbl in missingTables)
                {
                    if (activeTables.Count == 0 || FindBestActiveTableMatch(tbl, activeTables) != null)
                    {
                        missingToLoad.Add(tbl);
                    }
                }
            }
            else if (inTableContext && activeTables.Count > 0 && !string.IsNullOrWhiteSpace(currentWord))
            {
                // Smart preload: when user finishes typing a real table name after FROM/JOIN, warm its schema cache
                string lookupCandidate = hasSchemaDotContext && !string.IsNullOrWhiteSpace(matchedSchemaName)
                    ? $"{matchedSchemaName}.{currentWord}"
                    : currentWord;
                var exactTable = FindBestActiveTableMatch(lookupCandidate, activeTables);
                if (exactTable != null && cachedSchemaLookup(exactTable.FullName) == null)
                {
                    missingToLoad.Add(exactTable.FullName);
                }
            }
        }

        var matchingColumns = resolvedColumns
            .Where(c =>
                showAll ||
                string.IsNullOrEmpty(currentWord) ||
                c.ColumnName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                (currentWord.Length >= 2 && c.ColumnName.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0))
            .ToList();

        var columnNameCounts = matchingColumns
            .GroupBy(c => c.ColumnName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        bool qualifiedColumnsOnly = !string.IsNullOrWhiteSpace(qualifier) && columnTargetTables.Count > 0;

        var matchingTables = hasSchemaDotContext
            ? activeTables.Where(t =>
                t.SchemaName.Equals(matchedSchemaName, StringComparison.OrdinalIgnoreCase) &&
                (showAll ||
                 string.IsNullOrEmpty(currentWord) ||
                 t.TableName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                 (currentWord.Length >= 2 && t.TableName.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0)))
                .ToList()
            : qualifiedColumnsOnly
                ? new List<TableMetadata>()
                : showAll
                    ? activeTables.ToList()
                    : activeTables.Where(t =>
                        string.IsNullOrEmpty(currentWord) ||
                        t.TableName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                        t.FullName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                        (currentWord.Length >= 2 && (t.TableName.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     t.FullName.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0)))
                        .ToList();

        var matchingRoutines = (inRoutineContext && activeRoutines != null && activeRoutines.Count > 0)
            ? activeRoutines.Where(r =>
                showAll ||
                string.IsNullOrEmpty(currentWord) ||
                r.TableName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                r.FullName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                (currentWord.Length >= 2 && r.TableName.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList()
            : new List<TableMetadata>();

        bool suppressKeywordsAndSnippets = qualifiedColumnsOnly || hasSchemaDotContext;

        var matchingKeywords = suppressKeywordsAndSnippets
            ? new List<string>()
            : showAll
                ? keywords.ToList()
                : keywords
                    .Where(k => string.IsNullOrEmpty(currentWord) ||
                                k.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                                (currentWord.Length >= 2 && k.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0))
                    .OrderByDescending(k => GetKeywordPriority(k, currentWord))
                    .ThenBy(k => k.Length)
                    .ThenBy(k => k)
                    .ToList();

        var matchingSnippets = suppressKeywordsAndSnippets
            ? new List<SqlSnippet>()
            : showAll
                ? snippets.ToList()
                : snippets
                    .Where(s => string.IsNullOrEmpty(currentWord) ||
                                s.Keyword.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ||
                                (currentWord.Length >= 2 && (s.Keyword.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                             s.Description.IndexOf(currentWord, StringComparison.OrdinalIgnoreCase) >= 0)))
                    .OrderByDescending(s => GetSnippetPriority(s.Keyword, currentWord))
                    .ThenBy(s => s.Keyword.Length)
                    .ToList();

        var results = new List<SqlCompletionData>();
        string dbInfo = !string.IsNullOrEmpty(activeDatabaseName) ? $" [DB: {activeDatabaseName}]" : "";

        // 1. Columns
        foreach (var col in matchingColumns)
        {
            double priority;
            if (qualifiedColumnsOnly || inColumnContext)
            {
                priority = 3500.0;
                if (!string.IsNullOrEmpty(currentWord) && col.ColumnName.Equals(currentWord, StringComparison.OrdinalIgnoreCase))
                    priority += 900.0;
                else if (!string.IsNullOrEmpty(currentWord) && col.ColumnName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase))
                    priority += 500.0;
            }
            else
            {
                // In General context (e.g. "FROM Profiles W"), keep columns below clause keywords like WHERE/ORDER BY
                priority = 400.0;
                if (!string.IsNullOrEmpty(currentWord) && col.ColumnName.Equals(currentWord, StringComparison.OrdinalIgnoreCase))
                    priority += 200.0;
                else if (!string.IsNullOrEmpty(currentWord) && col.ColumnName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase))
                    priority += 100.0;
            }

            if (col.IsPrimaryKey) priority += 20.0;
            else if (col.IsForeignKey) priority += 10.0;

            string keyTag = col.IsPrimaryKey ? " • PK" : (col.IsForeignKey ? $" • FK -> {col.ForeignKeyTarget}" : string.Empty);
            string baseBadge = col.IsPrimaryKey ? "PK" : (col.IsForeignKey ? "FK" : "Column");
            string badge = columnNameCounts.TryGetValue(col.ColumnName, out int cnt) && cnt > 1
                ? $"{col.TableName} • {baseBadge}"
                : baseBadge;

            results.Add(new SqlCompletionData(
                text: col.ColumnName,
                description: $"Column: {col.FullTableName}.{col.ColumnName} ({col.DataType}{keyTag})",
                priority: priority,
                isSnippet: false,
                insertionText: col.ColumnName,
                category: badge,
                isTable: false,
                isColumn: true));
        }

        // 2. Statement aliases in Column context (e.g. "SELECT * FROM Profiles p WHERE p" -> suggest alias "p")
        if (inColumnContext && !qualifiedColumnsOnly)
        {
            var seenAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in statementRefs)
            {
                if (string.IsNullOrWhiteSpace(r.Alias) || !seenAliases.Add(r.Alias)) continue;
                bool match = showAll ||
                             string.IsNullOrEmpty(currentWord) ||
                             r.Alias.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase);
                if (!match) continue;

                double priority = r.Alias.Equals(currentWord, StringComparison.OrdinalIgnoreCase)
                    ? 3450.0
                    : 2800.0;

                results.Add(new SqlCompletionData(
                    text: r.Alias,
                    description: $"Alias for {r.TableName}",
                    priority: priority,
                    isSnippet: false,
                    insertionText: r.Alias,
                    category: "Alias",
                    isTable: true));
            }
        }

        // 3. Tables & Views
        foreach (var table in matchingTables)
        {
            bool exactName = !string.IsNullOrEmpty(currentWord) && table.TableName.Equals(currentWord, StringComparison.OrdinalIgnoreCase);
            bool prefixName = string.IsNullOrEmpty(currentWord) || table.TableName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase);

            double priority;
            if (inTableContext)
            {
                priority = 3000.0 + (exactName ? 800.0 : (prefixName ? 400.0 : 0.0));
            }
            else if (afterDeleteKeyword)
            {
                priority = 1100.0 + (exactName ? 400.0 : (prefixName ? 150.0 : 0.0));
            }
            else if (inColumnContext)
            {
                priority = 1200.0 + (exactName ? 500.0 : (prefixName ? 400.0 : 0.0));
            }
            else
            {
                priority = 500.0 + (exactName ? 300.0 : (prefixName ? 150.0 : 0.0));
            }

            results.Add(new SqlCompletionData(
                text: table.TableName,
                description: $"{table.DisplayType}: {table.FullName}{dbInfo}\nActive Database Table",
                priority: priority,
                isSnippet: false,
                insertionText: table.TableName,
                category: table.DisplayType,
                isTable: true));

            if (!hasSchemaDotContext &&
                !string.IsNullOrEmpty(table.SchemaName) &&
                !table.SchemaName.Equals("dbo", StringComparison.OrdinalIgnoreCase) &&
                !table.SchemaName.Equals("main", StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(currentWord) || table.FullName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase)))
            {
                results.Add(new SqlCompletionData(
                    text: table.FullName,
                    description: $"{table.DisplayType}: {table.FullName}{dbInfo}\nActive Database Table (Qualified)",
                    priority: priority - 10.0,
                    isSnippet: false,
                    insertionText: table.FullName,
                    category: table.DisplayType,
                    isTable: true));
            }
        }

        // 3b. Stored Procedures / Functions in EXEC/CALL context
        foreach (var routine in matchingRoutines)
        {
            double priority = 3300.0 + (string.IsNullOrEmpty(currentWord) || routine.TableName.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) ? 400.0 : 0.0);
            results.Add(new SqlCompletionData(
                text: routine.TableName,
                description: $"{routine.DisplayType}: {routine.FullName}{dbInfo}",
                priority: priority,
                isSnippet: false,
                insertionText: routine.TableName,
                category: routine.DisplayType,
                isTable: true));
        }

        // 4. Keywords
        foreach (var kw in matchingKeywords)
        {
            double priority = GetKeywordPriority(kw, currentWord);
            if (inTableContext || inRoutineContext)
            {
                priority = Math.Min(priority, 500.0);
            }
            results.Add(new SqlCompletionData(kw, description: $"SQL Keyword: {kw}", priority: priority, isSnippet: false));
        }

        // 5. Snippets
        foreach (var snip in matchingSnippets)
        {
            double priority = GetSnippetPriority(snip.Keyword, currentWord);
            if (inTableContext || inRoutineContext)
            {
                priority = Math.Min(priority, 400.0);
            }
            results.Add(new SqlCompletionData(
                text: snip.Keyword,
                description: $"{snip.Keyword} — {snip.Description}\nTemplate: {snip.Snippet}",
                priority: priority,
                isSnippet: true,
                insertionText: snip.Snippet,
                category: "Snippet"));
        }

        results.Sort((a, b) =>
        {
            int cmp = b.Priority.CompareTo(a.Priority);
            if (cmp != 0) return cmp;
            return string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase);
        });

        return new SqlSuggestionResult(results, missingToLoad, context, qualifiedColumnsOnly, hasSchemaDotContext);
    }

    /// <summary>
    /// Decides whether typing a non-word delimiter (Space, '[', '"', '`', ',', '(', '.') should automatically open IntelliSense.
    /// </summary>
    public static bool ShouldAutoTriggerOnDelimiter(
        char enteredChar,
        string? textBeforeCaret,
        string? fullText,
        int caretOffset,
        bool hasTables)
    {
        if (string.IsNullOrEmpty(textBeforeCaret)) return false;

        if (enteredChar == '.')
        {
            return GetQualifierBeforeWord(textBeforeCaret) != null;
        }

        string effectiveSql = !string.IsNullOrEmpty(fullText) ? fullText : textBeforeCaret;
        int safeCaret = caretOffset >= 0 ? caretOffset : effectiveSql.Length;
        string currentStmt = ExtractCurrentStatement(effectiveSql, safeCaret);
        var refs = ExtractTableReferences(currentStmt);
        bool hasStatementTables = refs.Count > 0;

        if (enteredChar is '[' or '"' or '`')
        {
            if (GetQualifierBeforeWord(textBeforeCaret) != null) return true;
            var ctx = DetectContext(textBeforeCaret);
            if (ctx == SqlCompletionContext.Table) return hasTables;
            if (ctx == SqlCompletionContext.Column) return hasStatementTables;
            return false;
        }

        if (enteredChar is ',' or '(')
        {
            var ctx = DetectContext(textBeforeCaret);
            if (ctx == SqlCompletionContext.Table) return hasTables;
            if (ctx == SqlCompletionContext.Column) return hasStatementTables;
            return false;
        }

        if (enteredChar == ' ')
        {
            if (IsRoutineContext(textBeforeCaret)) return true;

            var ctx = DetectContext(textBeforeCaret);
            if (ctx == SqlCompletionContext.Table)
            {
                return hasTables;
            }

            if (ctx == SqlCompletionContext.Column && hasStatementTables)
            {
                string trimmed = StripTrailingOpeningQuote(MaskCommentsAndStrings(textBeforeCaret));
                if (trimmed.Length == 0) return false;
                char lastChar = trimmed[^1];
                if (lastChar is ',' or '(' or '=' or '<' or '>' or '!' or '+' or '-' or '*' or '/')
                {
                    return true;
                }

                string lastToken = GetLastIdentifierToken(trimmed);
                return !string.IsNullOrEmpty(lastToken) && ColumnContextKeywords.Contains(lastToken);
            }
        }

        return false;
    }

    public static bool ShouldKeepOpenOnEmptyWord(
        string? textBeforeCaret,
        string? fullText,
        int caretOffset,
        bool hasTables)
    {
        if (string.IsNullOrWhiteSpace(textBeforeCaret)) return false;

        if (GetQualifierBeforeWord(textBeforeCaret) != null) return true;

        char lastChar = textBeforeCaret[^1];
        return ShouldAutoTriggerOnDelimiter(lastChar, textBeforeCaret, fullText, caretOffset, hasTables);
    }

    /// <summary>
    /// If the text immediately before a space ended with a table name in FROM/JOIN/INTO/UPDATE position,
    /// returns that table name so its column schema can be preloaded in the background.
    /// </summary>
    public static string? ExtractJustCompletedTableName(string? textBeforeCaret)
    {
        if (string.IsNullOrWhiteSpace(textBeforeCaret)) return null;
        string currentStmt = ExtractCurrentStatement(textBeforeCaret, textBeforeCaret.Length);
        var refs = ExtractTableReferences(currentStmt);
        if (refs.Count == 0) return null;

        string lastRef = refs[^1].TableName;
        string trimmed = MaskCommentsAndStrings(textBeforeCaret).TrimEnd();
        string cleanedTail = CleanQualifiedIdentifier(GetTrailingQualifiedIdentifier(trimmed));
        return !string.IsNullOrWhiteSpace(cleanedTail) &&
               (cleanedTail.Equals(lastRef, StringComparison.OrdinalIgnoreCase) ||
                cleanedTail.Equals(refs[^1].BareTableName, StringComparison.OrdinalIgnoreCase))
            ? lastRef
            : null;
    }

    public static string ComputeCommitInsertionText(SqlCompletionData selectedItem, char? nextChar, char? prevChar = null)
    {
        if (selectedItem.IsSnippet)
        {
            return selectedItem.InsertionText;
        }

        string closingQuote = prevChar switch
        {
            '[' when nextChar != ']' => "]",
            '"' when nextChar != '"' => "\"",
            '`' when nextChar != '`' => "`",
            _ => string.Empty
        };

        bool suppressSpace = nextChar.HasValue &&
            (char.IsWhiteSpace(nextChar.Value) || nextChar.Value is ',' or ')' or ';' or '.' or ']' or '"' or '`');
        return suppressSpace
            ? selectedItem.InsertionText + closingQuote
            : selectedItem.InsertionText + closingQuote + " ";
    }

    private static string? ResolveSchemaQualifier(
        string qualifier,
        IReadOnlyList<TableMetadata> activeTables,
        string? activeDatabaseName)
    {
        if (string.IsNullOrWhiteSpace(qualifier) || activeTables.Count == 0) return null;

        var directMatch = activeTables.FirstOrDefault(t =>
            !string.IsNullOrWhiteSpace(t.SchemaName) &&
            t.SchemaName.Equals(qualifier, StringComparison.OrdinalIgnoreCase));
        if (directMatch != null) return directMatch.SchemaName;

        int lastDot = qualifier.LastIndexOf('.');
        if (lastDot > 0 && lastDot < qualifier.Length - 1 &&
            FindBestActiveTableMatch(qualifier, activeTables) == null)
        {
            string candidateSchema = qualifier[(lastDot + 1)..];
            string prefixDb = qualifier[..lastDot];
            bool dbMatchesOrAny = string.IsNullOrWhiteSpace(activeDatabaseName) ||
                                  prefixDb.Equals(activeDatabaseName, StringComparison.OrdinalIgnoreCase) ||
                                  !prefixDb.Contains('.');
            if (dbMatchesOrAny)
            {
                var schemaMatch = activeTables.FirstOrDefault(t =>
                    !string.IsNullOrWhiteSpace(t.SchemaName) &&
                    t.SchemaName.Equals(candidateSchema, StringComparison.OrdinalIgnoreCase));
                if (schemaMatch != null) return schemaMatch.SchemaName;
            }
        }

        return null;
    }

    private static string StripTrailingOpeningQuote(string text)
    {
        string trimmed = text.TrimEnd();
        if (trimmed.Length > 0 && trimmed[^1] is '[' or '"' or '`')
        {
            return trimmed[..^1].TrimEnd();
        }
        return trimmed;
    }

    private static string GetTrailingQualifiedIdentifier(string trimmed)
    {
        int end = trimmed.Length;
        int start = end;
        while (start > 0)
        {
            char c = trimmed[start - 1];
            if (char.IsLetterOrDigit(c) || c is '_' or '.' or '[' or ']' or '"' or '`')
            {
                start--;
            }
            else
            {
                break;
            }
        }
        return start < end ? trimmed.Substring(start, end - start) : string.Empty;
    }

    private static TableMetadata? FindBestActiveTableMatch(string tableName, IReadOnlyList<TableMetadata> activeTables)
    {
        if (string.IsNullOrWhiteSpace(tableName) || activeTables.Count == 0) return null;

        string clean = CleanQualifiedIdentifier(tableName);
        bool hasSchema = clean.Contains('.');

        // 1. Exact FullName match always wins (handles multi-schema identical table names)
        var exact = activeTables.FirstOrDefault(t =>
            t.FullName.Equals(clean, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        // 2. If user specified an explicit schema, do NOT match a different schema by bare name
        if (hasSchema)
        {
            // Support 3-part names like db.schema.table by checking last 2 parts
            var parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3)
            {
                string twoPart = $"{parts[^2]}.{parts[^1]}";
                return activeTables.FirstOrDefault(t =>
                    t.FullName.Equals(twoPart, StringComparison.OrdinalIgnoreCase));
            }
            return null;
        }

        // 3. Unqualified name: prefer default schema (dbo/public/main) before falling back to first match
        var bareMatches = activeTables.Where(t =>
            t.TableName.Equals(clean, StringComparison.OrdinalIgnoreCase)).ToList();
        if (bareMatches.Count == 0) return null;
        if (bareMatches.Count == 1) return bareMatches[0];

        return bareMatches.FirstOrDefault(t =>
                   t.SchemaName.Equals("dbo", StringComparison.OrdinalIgnoreCase) ||
                   t.SchemaName.Equals("public", StringComparison.OrdinalIgnoreCase) ||
                   t.SchemaName.Equals("main", StringComparison.OrdinalIgnoreCase))
               ?? bareMatches[0];
    }

    /// <summary>
    /// Replaces SQL comments and single-quoted string literals with spaces while preserving line breaks and offsets.
    /// </summary>
    internal static string MaskCommentsAndStrings(string sql)
    {
        if (string.IsNullOrEmpty(sql)) return string.Empty;

        char[] chars = sql.ToCharArray();
        bool inSingleQuote = false;
        bool inLineComment = false;
        bool inBlockComment = false;

        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            char next = i + 1 < chars.Length ? chars[i + 1] : '\0';

            if (inLineComment)
            {
                if (c == '\n')
                {
                    inLineComment = false;
                }
                else if (c != '\r')
                {
                    chars[i] = ' ';
                }
                continue;
            }

            if (inBlockComment)
            {
                if (c == '*' && next == '/')
                {
                    chars[i] = ' ';
                    chars[i + 1] = ' ';
                    inBlockComment = false;
                    i++;
                }
                else if (c is not '\r' and not '\n')
                {
                    chars[i] = ' ';
                }
                continue;
            }

            if (inSingleQuote)
            {
                if (c == '\'' && next == '\'')
                {
                    chars[i] = ' ';
                    chars[i + 1] = ' ';
                    i++;
                }
                else if (c == '\'')
                {
                    chars[i] = ' ';
                    inSingleQuote = false;
                }
                else if (c is not '\r' and not '\n')
                {
                    chars[i] = ' ';
                }
                continue;
            }

            if (c == '-' && next == '-')
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                inLineComment = true;
                i++;
            }
            else if (c == '/' && next == '*')
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                inBlockComment = true;
                i++;
            }
            else if (c == '\'')
            {
                chars[i] = ' ';
                inSingleQuote = true;
            }
        }

        return new string(chars);
    }

    private static bool IsInsertColumnListContext(string maskedTrimmed)
    {
        string stmt = ExtractCurrentStatement(maskedTrimmed, maskedTrimmed.Length);
        var tokens = TokenRegex.Matches(stmt);
        int intoEnd = -1;
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            string tok = tokens[i].Value;
            if (tok.Equals("VALUES", StringComparison.OrdinalIgnoreCase) ||
                tok.Equals("SELECT", StringComparison.OrdinalIgnoreCase) ||
                tok.Equals("SET", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (tok.Equals("INTO", StringComparison.OrdinalIgnoreCase))
            {
                intoEnd = tokens[i].Index + tokens[i].Length;
                break;
            }
        }

        if (intoEnd < 0 || intoEnd >= stmt.Length) return false;

        int depth = 0;
        for (int i = intoEnd; i < stmt.Length; i++)
        {
            if (stmt[i] == '(') depth++;
            else if (stmt[i] == ')' && depth > 0) depth--;
        }
        return depth > 0;
    }

    private static bool IsPrecededByKeyword(string maskedTrimmed, string keyword)
    {
        string stmt = ExtractCurrentStatement(maskedTrimmed, maskedTrimmed.Length);
        var tokens = TokenRegex.Matches(stmt);
        if (tokens.Count < 2) return false;
        return tokens[^2].Value.Equals(keyword, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> SplitTopLevelCommas(string text)
    {
        var parts = new List<string>();
        int start = 0;
        int depth = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == ',' && depth == 0)
            {
                parts.Add(text.Substring(start, i - start));
                start = i + 1;
            }
        }

        parts.Add(text[start..]);
        return parts;
    }

    private static string GetLastIdentifierToken(string text)
    {
        string trimmed = text.TrimEnd();
        int end = trimmed.Length;
        int start = end;
        while (start > 0 && (char.IsLetterOrDigit(trimmed[start - 1]) || trimmed[start - 1] == '_'))
        {
            start--;
        }
        return start < end ? trimmed.Substring(start, end - start) : string.Empty;
    }

    private static string? GetActiveClauseKeyword(string maskedTextBeforeCaret)
    {
        string stmt = ExtractCurrentStatement(maskedTextBeforeCaret, maskedTextBeforeCaret.Length);
        var tokens = TokenRegex.Matches(stmt);
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            string tok = tokens[i].Value;
            if (ClauseBoundaryKeywords.Contains(tok))
            {
                return tok;
            }
        }
        return null;
    }

    private static string CleanQualifiedIdentifier(string raw)
    {
        var parts = raw.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim().Trim('[', ']', '"', '`'))
            .Where(p => !string.IsNullOrWhiteSpace(p));
        return string.Join(".", parts);
    }
}
