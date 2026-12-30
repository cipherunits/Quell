using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using Quell.ViewModels;
using Quell.Services.DatabaseProviders;

namespace Quell.Services;

public class ConnectionRecord
{
    public int Id { get; set; }
    public string Server { get; set; } = "localhost";
    public int Port { get; set; } = 1433;
    public string DatabaseName { get; set; } = "master";
    public string AuthType { get; set; } = "SQL Server Authentication";
    public string Username { get; set; } = "sa";
    public string Password { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; } = DatabaseType.MSSQL;
    public string LastConnectedAt { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public string ConfigFilePath { get; set; } = string.Empty;

    public string DisplayTitle => DatabaseType == DatabaseType.SQLite
        ? (string.IsNullOrWhiteSpace(DatabaseName) || DatabaseName == "main" || DatabaseName == "master"
            ? (string.IsNullOrWhiteSpace(Path.GetFileName(Server)) || Server == "localhost" ? "SQLite DB" : Path.GetFileName(Server))
            : DatabaseName)
        : (!string.IsNullOrWhiteSpace(DatabaseName) ? DatabaseName : Server);

    public string BadgeColor => DatabaseType.GetBadgeColor();

    public bool IsActive { get; set; }
    public string StatusBadgeText => IsActive ? "ACTIVE" : "SAVED";
    public string StatusBadgeColor => IsActive ? "#10B981" : "#6B7280";

    public ConnectionRecord Clone() => new()
    {
        Id = Id,
        Server = Server,
        Port = Port,
        DatabaseName = DatabaseName,
        AuthType = AuthType,
        Username = Username,
        Password = Password,
        DatabaseType = DatabaseType,
        LastConnectedAt = LastConnectedAt,
        FolderName = FolderName,
        ConfigFilePath = ConfigFilePath,
        IsActive = IsActive
    };
}

public class ConnectionFolderRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsExpanded { get; set; } = true;
    public string DirectoryPath { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
}

public class QueryHistoryRecord
{
    public int Id { get; set; }
    public string QueryText { get; set; } = string.Empty;
    public string ExecutedAt { get; set; } = string.Empty;
    public string ExecutionTime { get; set; } = string.Empty;
    public int RowCount { get; set; }
    public string Status { get; set; } = "Success";
    public string DatabaseName { get; set; } = string.Empty;
}

public class SavedQueryRecord
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public bool IsPinned { get; set; }
    public string UpdatedAt { get; set; } = string.Empty;
}

public class SavedQueryFolderRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsExpanded { get; set; } = true;
    public string DirectoryPath { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
}

public class DialectKeywordRecord
{
    public int Id { get; set; }
    public string Dialect { get; set; } = "General";
    public string Keyword { get; set; } = string.Empty;
    public string Category { get; set; } = "Keyword";
}

public class ShortcutDbRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string KeyGesture { get; set; } = string.Empty;
    public string DefaultGesture { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class PanelCustomizationRecord
{
    // Text Editor
    public string EditorBackground { get; set; } = "Default";
    public string EditorForeground { get; set; } = "Default";
    public double EditorFontSize { get; set; } = 13.0;
    public bool EditorShowLineNumbers { get; set; } = true;

    // Sidebar Multi-part
    public string SidebarBackground { get; set; } = "Default";
    public string SidebarHeaderBackground { get; set; } = "Default";
    public string SidebarItemHoverBackground { get; set; } = "Default";
    public string SidebarTextColor { get; set; } = "Default";
    public string SidebarBorderColor { get; set; } = "Default";

    // Buttons
    public string ButtonAccentColor { get; set; } = "Default";
    public string ButtonBackgroundColor { get; set; } = "Default";
    public string ButtonTextColor { get; set; } = "Default";
    public string ButtonBorderColor { get; set; } = "Default";

    // Borders & Splitters
    public string BorderColor { get; set; } = "Default";
    public string SplitterColor { get; set; } = "Default";

    // Legacy / Shared Table
    public string TableBackground { get; set; } = "Default";

    // Terminal Multi-part
    public string TerminalBackground { get; set; } = "Default";
    public string TerminalForeground { get; set; } = "Default";
}

public class TableCustomizationRecord
{
    public string UiModel { get; set; } = "ExcelClassic";
    public double RowHeight { get; set; } = 20.0;
    public double HeaderHeight { get; set; } = 26.0;
    public double GutterWidth { get; set; } = 56.0;
    public double FontSize { get; set; } = 11.0;
    public string TableBackground { get; set; } = "Default";
    public string AlternatingRowColor { get; set; } = "Default";
    public string CellTextColor { get; set; } = "Default";
    public string HeaderBackground { get; set; } = "Default";
    public string HeaderTextColor { get; set; } = "Default";
    public string GutterBackground { get; set; } = "Default";
    public string GutterTextColor { get; set; } = "Default";
    public string GridLinesColor { get; set; } = "Default";
    public string SelectionColor { get; set; } = "Default";
    public bool ShowGridLines { get; set; } = true;
    public bool ShowAlternatingRowColors { get; set; } = true;
    public bool ShowFormulaBar { get; set; } = true;
    public bool ShowExcelColumnLetters { get; set; } = true;
    public bool ShowColumnDataTypes { get; set; } = false;
    public bool ShowExcelStatusStats { get; set; } = true;
    public string StripingMode { get; set; } = "Rows";
    public string GridLinesMode { get; set; } = "All";
}

public enum GridMutationType
{
    Update,
    BatchUpdate,
    Delete,
    BatchDelete
}

public static class GridMutationTypeExtensions
{
    public static string ToStorageString(this GridMutationType mutationType) => mutationType switch
    {
        GridMutationType.Update => "UPDATE",
        GridMutationType.BatchUpdate => "BATCH_UPDATE",
        GridMutationType.Delete => "DELETE",
        GridMutationType.BatchDelete => "BATCH_DELETE",
        _ => "UPDATE"
    };

    public static GridMutationType Parse(string? value, GridMutationType defaultValue = GridMutationType.Update)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        return value.Trim().ToUpperInvariant().Replace(' ', '_') switch
        {
            "UPDATE" => GridMutationType.Update,
            "BATCH_UPDATE" or "PASTE" => GridMutationType.BatchUpdate,
            "DELETE" => GridMutationType.Delete,
            "BATCH_DELETE" => GridMutationType.BatchDelete,
            _ => defaultValue
        };
    }

    public static bool IsDelete(this GridMutationType mutationType) =>
        mutationType is GridMutationType.Delete or GridMutationType.BatchDelete;

    public static string ToDisplayLabel(this GridMutationType mutationType) => mutationType switch
    {
        GridMutationType.Update => "Update",
        GridMutationType.BatchUpdate => "Batch Update",
        GridMutationType.Delete => "Delete",
        GridMutationType.BatchDelete => "Batch Delete",
        _ => "Update"
    };
}

public class GridMutationAuditRecord
{
    public int Id { get; set; }
    public string SessionKey { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; } = DatabaseType.MSSQL;
    public string TableName { get; set; } = string.Empty;
    public GridMutationType OperationType { get; set; } = GridMutationType.Update;
    public string ForwardSql { get; set; } = string.Empty;
    public string InverseSql { get; set; } = string.Empty;
    public int AffectedRowCount { get; set; } = 1;
    public string SummaryText { get; set; } = string.Empty;
    public string ExecutedAt { get; set; } = string.Empty;
    public int IsUndone { get; set; }
    public string? UndoneAt { get; set; }
}

internal sealed class DatabaseTypeHandler : SqlMapper.TypeHandler<DatabaseType>
{
    public override void SetValue(System.Data.IDbDataParameter parameter, DatabaseType value)
    {
        parameter.Value = value.ToDialectString();
    }

    public override DatabaseType Parse(object value)
    {
        return DatabaseTypeExtensions.Parse(value?.ToString());
    }
}

internal sealed class GridMutationTypeHandler : SqlMapper.TypeHandler<GridMutationType>
{
    public override void SetValue(System.Data.IDbDataParameter parameter, GridMutationType value)
    {
        parameter.Value = value.ToStorageString();
    }

    public override GridMutationType Parse(object value)
    {
        return GridMutationTypeExtensions.Parse(value?.ToString());
    }
}

public class DatabaseStorageService
{
    static DatabaseStorageService()
    {
        SqlMapper.AddTypeHandler(new DatabaseTypeHandler());
        SqlMapper.AddTypeHandler(new GridMutationTypeHandler());
    }

    private static DatabaseStorageService? _instance;
    public static DatabaseStorageService Instance => _instance ??= new DatabaseStorageService();

    private readonly string _connectionString;
    private readonly System.Threading.SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _settingsCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _settingsLoaded;

    private List<ConnectionRecord>? _cachedRecentConnections;
    private readonly object _connsLock = new();

    private List<QueryHistoryRecord>? _cachedQueryHistory;
    private readonly object _historyLock = new();

    private List<ShortcutDbRecord>? _cachedShortcuts;
    private readonly object _shortcutsLock = new();

    public string DatabasePath { get; }
    public bool IsFirstRun { get; private set; }

    public static string ResolveDatabasePath()
    {
        string? envPath = Environment.GetEnvironmentVariable("QUELL_DB_PATH");
        if (string.IsNullOrWhiteSpace(envPath))
        {
            envPath = Environment.GetEnvironmentVariable("FDB_STUDIO_DB_PATH");
        }
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            var dir = Path.GetDirectoryName(envPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return envPath;
        }

        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                string appFolder = Path.Combine(appData, "Quell");
                if (!Directory.Exists(appFolder))
                {
                    Directory.CreateDirectory(appFolder);
                }

                string quellDbPath = Path.Combine(appFolder, "quell.db");
                if (!File.Exists(quellDbPath))
                {
                    string oldDbPath = Path.Combine(appData, "FdbStudio", "fdb_studio.db");
                    if (File.Exists(oldDbPath))
                    {
                        try
                        {
                            File.Copy(oldDbPath, quellDbPath, overwrite: false);
                        }
                        catch
                        {
                            // Ignore copy error
                        }
                    }
                }

                string testFile = Path.Combine(appFolder, ".perm_test");
                File.WriteAllText(testFile, "1");
                File.Delete(testFile);

                return quellDbPath;
            }
        }
        catch
        {
            // AppData not writable in current environment (sandbox/container), fallback below
        }

        string fallbackDir = Path.Combine(Directory.GetCurrentDirectory(), "data");
        if (!Directory.Exists(fallbackDir))
        {
            try
            {
                Directory.CreateDirectory(fallbackDir);
            }
            catch
            {
                fallbackDir = AppDomain.CurrentDomain.BaseDirectory;
            }
        }
        return Path.Combine(fallbackDir, "quell.db");
    }
    public DatabaseStorageService()
    {
        DatabasePath = ResolveDatabasePath();
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public Task InitializeAsync()
    {
        return InitializeWithProgressAsync(null);
    }

    public Task InitializeWithProgressAsync(Action<double, string>? reportProgress)
    {
        if (_initialized)
        {
            reportProgress?.Invoke(100, "Studio Database Ready.");
            return Task.CompletedTask;
        }

        // Always execute initialization off any UI SynchronizationContext so _initLock
        // can never deadlock if invoked from an Avalonia UI thread without an active pump
        // or stall the UI thread during startup SQLite DDL migrations.
        return Task.Run(async () =>
        {
            await _initLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await InitializeWithProgressCoreAsync(reportProgress).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseStorageService] Initialization error: {ex.Message}");
                reportProgress?.Invoke(100, "Ready (with fallback mode).");
            }
            finally
            {
                _initLock.Release();
            }
        });
    }

    private async Task InitializeWithProgressCoreAsync(Action<double, string>? reportProgress)
    {
        if (_initialized)
        {
            reportProgress?.Invoke(100, "Studio Database Ready.");
            return;
        }

        reportProgress?.Invoke(10, "Opening SQLite Database connection...");
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync().ConfigureAwait(false);

            // Check if database was already initialized on a previous run
            bool isAlreadyInitialized = false;
            try
            {
                var initVal = await connection.ExecuteScalarAsync<string>(
                    "SELECT Value FROM AppSettings WHERE Key = 'DatabaseInitialized';");
                isAlreadyInitialized = initVal == "true" || initVal == "1";
            }
            catch
            {
                // AppSettings table does not exist -> First run
                isAlreadyInitialized = false;
            }

            IsFirstRun = !isAlreadyInitialized;

            if (!isAlreadyInitialized)
            {
                // FIRST RUN INITIALIZATION: Run schema setup and seed keywords
                reportProgress?.Invoke(20, "First-time setup: Initializing SQLite database schema...");

                string sqlFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "init_database.sql");
                if (!File.Exists(sqlFilePath))
                {
                    sqlFilePath = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "init_database.sql");
                }

                if (File.Exists(sqlFilePath))
                {
                    string fullSql = await File.ReadAllTextAsync(sqlFilePath);
                    await ExecuteInitScriptStepsAsync(connection, fullSql, reportProgress);
                }
                else
                {
                    string? embeddedSql = null;
                    try
                    {
                        var assetUri = new Uri("avares://Quell/Assets/init_database.sql");
                        if (Avalonia.Platform.AssetLoader.Exists(assetUri))
                        {
                            using var stream = Avalonia.Platform.AssetLoader.Open(assetUri);
                            using var reader = new StreamReader(stream);
                            embeddedSql = await reader.ReadToEndAsync();
                        }
                    }
                    catch
                    {
                        // Ignore embedded asset error and use fallback schema
                    }

                    if (!string.IsNullOrWhiteSpace(embeddedSql))
                    {
                        await ExecuteInitScriptStepsAsync(connection, embeddedSql, reportProgress);
                    }
                    else
                    {
                        reportProgress?.Invoke(30, "Running core SQLite schema initialization...");
                        await ExecuteFallbackSchemaAsync(connection);
                    }
                }

                // Mark database as initialized in AppSettings so it NEVER re-runs init script again
                await connection.ExecuteAsync(@"
                    INSERT OR REPLACE INTO AppSettings (Key, Value, UpdatedAt) 
                    VALUES ('DatabaseInitialized', 'true', datetime('now'));
                    INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) 
                    VALUES ('Theme', 'Light', datetime('now'));
                    INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) 
                    VALUES ('KeywordColor', 'Blue', datetime('now'));
                    INSERT OR REPLACE INTO AppSettings (Key, Value, UpdatedAt) 
                    VALUES ('InstalledAt', datetime('now'), datetime('now'));
                ");

                reportProgress?.Invoke(85, "Initial SQLite setup complete.");
            }
            else
            {
                // SUBSEQUENT RUNS: Skip all init scripts & preserve user data
                reportProgress?.Invoke(40, "SQLite database ready. Loading cached configurations...");
            }

            // Schema migrations / safety checks (safe for both first-run and existing installs)
            try
            {
                await connection.ExecuteAsync("ALTER TABLE Connections ADD COLUMN DatabaseType TEXT DEFAULT 'MSSQL';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync(@"
                    UPDATE Connections SET DatabaseType = 'PostgreSQL' WHERE UPPER(DatabaseType) IN ('POSTGRES', 'POSTGRESQL', 'PG');
                    UPDATE Connections SET DatabaseType = 'MSSQL' WHERE UPPER(DatabaseType) IN ('MSSQL', 'SQLSERVER', 'SQL SERVER');
                    UPDATE Connections SET DatabaseType = 'MySQL' WHERE UPPER(DatabaseType) IN ('MYSQL', 'MARIADB');
                    UPDATE Connections SET DatabaseType = 'SQLite' WHERE UPPER(DatabaseType) = 'SQLITE';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE Connections ADD COLUMN Password TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE QueryHistory ADD COLUMN DatabaseName TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE SavedQueries ADD COLUMN FolderName TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE SavedQueries ADD COLUMN IsPinned INTEGER NOT NULL DEFAULT 0;");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync(@"
                    CREATE TABLE IF NOT EXISTS SavedQueryFolders (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Name TEXT NOT NULL UNIQUE,
                        IsExpanded INTEGER NOT NULL DEFAULT 1,
                        DirectoryPath TEXT DEFAULT '',
                        CreatedAt TEXT NOT NULL
                    );");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE SavedQueryFolders ADD COLUMN DirectoryPath TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE SavedQueries ADD COLUMN FilePath TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE Connections ADD COLUMN FolderName TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE Connections ADD COLUMN ConfigFilePath TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync(@"
                    CREATE TABLE IF NOT EXISTS ConnectionFolders (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Name TEXT NOT NULL UNIQUE,
                        IsExpanded INTEGER NOT NULL DEFAULT 1,
                        DirectoryPath TEXT DEFAULT '',
                        CreatedAt TEXT NOT NULL
                    );");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("ALTER TABLE ConnectionFolders ADD COLUMN DirectoryPath TEXT DEFAULT '';");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync("DELETE FROM QueryHistory WHERE ExecutedAt < datetime('now', '-30 days');");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync(@"
                    CREATE TABLE IF NOT EXISTS UserShortcuts (
                        Id TEXT PRIMARY KEY,
                        Name TEXT NOT NULL,
                        Category TEXT NOT NULL,
                        KeyGesture TEXT NOT NULL,
                        DefaultGesture TEXT NOT NULL,
                        Description TEXT,
                        UpdatedAt TEXT NOT NULL
                    );");
            }
            catch { }

            try
            {
                await connection.ExecuteAsync(@"
                    CREATE TABLE IF NOT EXISTS GridMutationAudit (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        SessionKey TEXT NOT NULL,
                        DatabaseName TEXT NOT NULL,
                        DatabaseType TEXT NOT NULL,
                        TableName TEXT NOT NULL,
                        OperationType TEXT NOT NULL,
                        ForwardSql TEXT NOT NULL,
                        InverseSql TEXT NOT NULL,
                        AffectedRowCount INTEGER NOT NULL,
                        SummaryText TEXT NOT NULL,
                        ExecutedAt TEXT NOT NULL,
                        IsUndone INTEGER NOT NULL DEFAULT 0,
                        UndoneAt TEXT
                    );
                    CREATE INDEX IF NOT EXISTS idx_grid_audit_session ON GridMutationAudit(SessionKey, IsUndone, Id DESC);");
            }
            catch { }

            try
            {
                await LoadAllSettingsAsync(connection);
            }
            catch { }

            _initialized = true;

            reportProgress?.Invoke(90, "Pre-caching active SQL dialect keywords...");
            await SqlKeywordsService.Instance.LoadKeywordsFromDatabaseAsync().ConfigureAwait(false);

            reportProgress?.Invoke(100, "Studio Environment Ready ΓÇö SQLite Engine Initialized.");
    }

    /// <summary>
    /// Loads all key-value pairs from AppSettings in a single round-trip into the in-memory cache.
    /// </summary>
    public async Task LoadAllSettingsAsync(SqliteConnection? existingConnection = null)
    {
        try
        {
            if (existingConnection != null)
            {
                var rows = await existingConnection.QueryAsync<(string Key, string Value)>("SELECT Key, Value FROM AppSettings;");
                foreach (var (k, v) in rows)
                {
                    if (k != null) _settingsCache[k] = v ?? string.Empty;
                }
            }
            else
            {
                await InitializeAsync();
                await using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();
                var rows = await connection.QueryAsync<(string Key, string Value)>("SELECT Key, Value FROM AppSettings;");
                foreach (var (k, v) in rows)
                {
                    if (k != null) _settingsCache[k] = v ?? string.Empty;
                }
            }
            _settingsLoaded = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] LoadAllSettingsAsync error: {ex.Message}");
        }
    }

    /// <summary>
    /// Unified high-performance startup routine executed during the splash screen sequence.
    /// Runs SQLite schema initialization/migrations, pre-caches all settings, applies theme,
    /// pre-caches SQL dialect keywords, shortcuts, saved connections, and query history.
    /// </summary>
    /// Unified high-performance startup routine executed during the splash screen sequence.
    /// Runs SQLite schema initialization/migrations, pre-caches all settings, applies theme,
    /// pre-caches SQL dialect keywords, shortcuts, saved connections, and query history.
    /// </summary>
    public Task PreloadStartupDataAsync(Action<double, string>? reportProgress)
    {
        return PreloadStartupDataAsync(reportProgress == null ? null : (p, s, sub) =>
        {
            reportProgress(p, s);
            return Task.CompletedTask;
        });
    }

    public async Task PreloadStartupDataAsync(Func<double, string, string, Task>? reportProgress = null)
    {
        if (reportProgress != null)
            await reportProgress(10, "Opening SQLite Storage Engine...", "Verifying database file and initial connections...").ConfigureAwait(false);

        await InitializeWithProgressAsync((p, s) =>
        {
            // Map the schema init progress from 10 to 30
            double mapped = 10 + (p * 0.2);
            reportProgress?.Invoke(mapped, s, "Verifying schema tables and migrations...");
        }).ConfigureAwait(false);

        if (reportProgress != null)
            await reportProgress(32, "Loading Preferences & Settings...", "Reading AppSettings cache from SQLite...").ConfigureAwait(false);
        await LoadAllSettingsAsync().ConfigureAwait(false);

        if (reportProgress != null)
            await reportProgress(45, "Detecting GPU Hardware...", "Resolving DirectX 11 / ANGLE hardware pipeline...").ConfigureAwait(false);
        await HardwareGraphicsService.Instance.InitializeAsync().ConfigureAwait(false);

        if (reportProgress != null)
            await reportProgress(58, "Applying Appearance & Themes...", "Configuring Light/Dark palette and syntax colors...").ConfigureAwait(false);
        string theme = await GetThemeAsync().ConfigureAwait(false);
        ThemeService.Instance.ApplyTheme(theme);
        string keywordColor = await GetKeywordColorAsync().ConfigureAwait(false);
        ThemeService.Instance.SetKeywordColor(keywordColor);
        var panelCustom = await GetPanelCustomizationAsync().ConfigureAwait(false);
        ThemeService.Instance.ApplyPanelCustomization(panelCustom);
        var tableCustom = await GetTableCustomizationAsync().ConfigureAwait(false);
        ThemeService.Instance.ApplyTableCustomization(tableCustom);

        if (reportProgress != null)
            await reportProgress(70, "Pre-caching Keyboard Shortcuts...", "Loading key gestures and shortcut map...").ConfigureAwait(false);
        await ShortcutService.Instance.InitializeAsync().ConfigureAwait(false);

        if (reportProgress != null)
            await reportProgress(74, "Detecting System Shells & CLIs...", "Scanning available PowerShell, CMD, Git Bash, WSL, Bash, Zsh...").ConfigureAwait(false);
        await Quell.Services.Terminal.ShellDetectorService.Instance.PreloadShellsAsync((info) =>
        {
            Console.WriteLine($"[ShellDetector] {info}");
        }).ConfigureAwait(false);

        if (reportProgress != null)
            await reportProgress(78, "Loading Multi-Dialect SQL Lexers...", "Pre-caching MSSQL, PostgreSQL, MySQL, SQLite keywords...").ConfigureAwait(false);
        await SqlKeywordsService.Instance.LoadKeywordsFromDatabaseAsync().ConfigureAwait(false);

        if (reportProgress != null)
            await reportProgress(84, "Pre-caching Saved Connections...", "Pre-loading database tree nodes...").ConfigureAwait(false);
        await GetRecentConnectionsAsync(forceReload: true).ConfigureAwait(false);

        if (reportProgress != null)
            await reportProgress(88, "Pre-caching Execution History...", "Loading recent query logs & workspace state...").ConfigureAwait(false);
        await GetQueryHistoryAsync(forceReload: true).ConfigureAwait(false);
    }

    private static async Task ExecuteInitScriptStepsAsync(SqliteConnection connection, string fullSql, Action<double, string>? reportProgress)
    {
        var stepSections = fullSql.Split(new[] { "-- [STEP " }, StringSplitOptions.RemoveEmptyEntries);

        double baseProgress = 15;
        double progressIncrement = 70.0 / Math.Max(1, stepSections.Length);

        for (int i = 0; i < stepSections.Length; i++)
        {
            string section = stepSections[i];
            int lineEndIndex = section.IndexOf('\n');
            string stepTitle = lineEndIndex > 0 ? section[..lineEndIndex].Trim() : $"Step {i + 1}";
            string stepSql = lineEndIndex > 0 ? section[lineEndIndex..] : section;

            double currentProgress = baseProgress + ((i + 1) * progressIncrement);
            reportProgress?.Invoke(Math.Min(88, currentProgress), $"Executing SQL {stepTitle}...");

            await connection.ExecuteAsync(stepSql);
        }
    }

    private static async Task ExecuteFallbackSchemaAsync(SqliteConnection connection)
    {
        const string fallbackSql = @"
            CREATE TABLE IF NOT EXISTS DialectKeywords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Dialect TEXT NOT NULL,
                Keyword TEXT NOT NULL,
                Category TEXT NOT NULL DEFAULT 'Keyword',
                UNIQUE(Dialect, Keyword)
            );
            CREATE TABLE IF NOT EXISTS DialectSnippets (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Dialect TEXT NOT NULL,
                Keyword TEXT NOT NULL,
                Snippet TEXT NOT NULL,
                Description TEXT NOT NULL,
                UNIQUE(Dialect, Keyword)
            );
            CREATE TABLE IF NOT EXISTS Connections (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Server TEXT NOT NULL,
                Port INTEGER NOT NULL,
                DatabaseName TEXT NOT NULL,
                AuthType TEXT NOT NULL,
                Username TEXT,
                Password TEXT DEFAULT '',
                DatabaseType TEXT NOT NULL DEFAULT 'MSSQL',
                LastConnectedAt TEXT NOT NULL,
                FolderName TEXT DEFAULT '',
                ConfigFilePath TEXT DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS ConnectionFolders (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE,
                IsExpanded INTEGER NOT NULL DEFAULT 1,
                DirectoryPath TEXT DEFAULT '',
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS QueryHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                QueryText TEXT NOT NULL,
                ExecutedAt TEXT NOT NULL,
                ExecutionTime TEXT NOT NULL,
                RowCount INTEGER NOT NULL,
                Status TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS SavedQueryFolders (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE,
                IsExpanded INTEGER NOT NULL DEFAULT 1,
                DirectoryPath TEXT DEFAULT '',
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS SavedQueries (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                QueryText TEXT NOT NULL,
                FolderName TEXT DEFAULT '',
                FilePath TEXT DEFAULT '',
                IsPinned INTEGER NOT NULL DEFAULT 0,
                UpdatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS QueryResults (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RowIndex INTEGER NOT NULL,
                RecordId INTEGER NOT NULL,
                Name TEXT NOT NULL,
                Email TEXT NOT NULL,
                Role TEXT NOT NULL,
                Status TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS AppSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS UserShortcuts (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Category TEXT NOT NULL,
                KeyGesture TEXT NOT NULL,
                DefaultGesture TEXT NOT NULL,
                Description TEXT,
                UpdatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS GridMutationAudit (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SessionKey TEXT NOT NULL,
                DatabaseName TEXT NOT NULL,
                DatabaseType TEXT NOT NULL,
                TableName TEXT NOT NULL,
                OperationType TEXT NOT NULL,
                ForwardSql TEXT NOT NULL,
                InverseSql TEXT NOT NULL,
                AffectedRowCount INTEGER NOT NULL,
                SummaryText TEXT NOT NULL,
                ExecutedAt TEXT NOT NULL,
                IsUndone INTEGER NOT NULL DEFAULT 0,
                UndoneAt TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_grid_audit_session ON GridMutationAudit(SessionKey, IsUndone, Id DESC);
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('Theme', 'Light', datetime('now'));
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('KeywordColor', 'Blue', datetime('now'));
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('EditorBackground', 'Default', datetime('now'));
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('EditorForeground', 'Default', datetime('now'));
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('SidebarBackground', 'Default', datetime('now'));
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('TableBackground', 'Default', datetime('now'));
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('EditorFontSize', '13', datetime('now'));
            INSERT OR IGNORE INTO AppSettings (Key, Value, UpdatedAt) VALUES ('EditorShowLineNumbers', 'true', datetime('now'));
        ";

        await connection.ExecuteAsync(fallbackSql);
    }

    public async Task<List<string>> GetKeywordsAsync(string dialect = "MSSQL")
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT DISTINCT Keyword FROM DialectKeywords 
                WHERE Dialect = @dialect OR Dialect = 'General' 
                ORDER BY length(Keyword) DESC, Keyword ASC;";

            var result = await connection.QueryAsync<string>(sql, new { dialect });
            return result.ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetKeywordsAsync error: {ex.Message}");
            return new List<string>();
        }
    }

    public async Task<List<SqlSnippet>> GetSnippetsAsync(string dialect = "MSSQL")
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT Keyword, Snippet, Description FROM DialectSnippets 
                WHERE Dialect = @dialect OR Dialect = 'General';";

            var result = await connection.QueryAsync<SqlSnippet>(sql, new { dialect });
            return result.ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetSnippetsAsync error: {ex.Message}");
            return new List<SqlSnippet>();
        }
    }

    public async Task<List<string>> GetSupportedDialectsAsync()
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "SELECT DISTINCT Dialect FROM DialectKeywords WHERE Dialect != 'General' ORDER BY Dialect ASC;";
            var result = await connection.QueryAsync<string>(sql);
            return result.ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetSupportedDialectsAsync error: {ex.Message}");
            return new List<string>();
        }
    }

    public async Task<List<QueryResultRow>> GetQueryResultsAsync()
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT RowIndex, RecordId AS Id, Name, Email, Role, Status, CreatedAt 
                FROM QueryResults 
                ORDER BY RowIndex ASC;";

            var result = await connection.QueryAsync<QueryResultRow>(sql);
            return result.ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetQueryResultsAsync error: {ex.Message}");
            return new List<QueryResultRow>();
        }
    }

    public async Task<List<TableMetadata>> GetLocalTablesAsync()
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT 'main' AS SchemaName, name AS TableName, type AS TableType 
                FROM sqlite_master 
                WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%' 
                ORDER BY name;";

            var result = await connection.QueryAsync<TableMetadata>(sql);
            return result.ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetLocalTablesAsync error: {ex.Message}");
            return new List<TableMetadata>();
        }
    }

    public async Task<QueryExecutionResult> ExecuteArbitraryQueryAsync(string sql)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;

            await using var reader = await cmd.ExecuteReaderAsync();
            int totalRecordsAffected = reader.RecordsAffected > 0 ? reader.RecordsAffected : 0;

            while (reader.FieldCount == 0 && await reader.NextResultAsync())
            {
                if (reader.RecordsAffected > 0)
                {
                    totalRecordsAffected += reader.RecordsAffected;
                }
            }

            var columns = new List<string>();
            var usedNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < reader.FieldCount; i++)
            {
                string rawName = reader.GetName(i);
                if (string.IsNullOrWhiteSpace(rawName)) rawName = $"Column{i + 1}";

                if (usedNames.TryGetValue(rawName, out int count))
                {
                    count++;
                    usedNames[rawName] = count;
                    columns.Add($"{rawName}_{count}");
                }
                else
                {
                    usedNames[rawName] = 1;
                    columns.Add(rawName);
                }
            }

            var rows = new List<QueryResultRow>();
            int rowIndex = 1;

            if (reader.FieldCount > 0)
            {
                while (await reader.ReadAsync())
                {
                    var row = new QueryResultRow { RowIndex = rowIndex++ };
                    for (int i = 0; i < columns.Count; i++)
                    {
                        string colName = columns[i];
                        object val = reader.GetValue(i);
                        string strVal = val switch
                        {
                            null or DBNull => "NULL",
                            byte[] bytes => $"0x{Convert.ToHexString(bytes)}",
                            _ => val.ToString() ?? string.Empty
                        };
                        row[colName] = strVal;
                    }
                    rows.Add(row);
                }
            }

            sw.Stop();
            int reportedRowCount = columns.Count > 0 ? rows.Count : totalRecordsAffected;
            return new QueryExecutionResult
            {
                Success = true,
                Message = columns.Count > 0
                    ? $"Query executed successfully ({rows.Count} rows)."
                    : $"Command executed successfully ({reportedRowCount} rows affected).",
                ExecutionTime = $"{sw.ElapsedMilliseconds} ms",
                RowCount = reportedRowCount,
                ColumnNames = columns,
                Rows = rows
            };
        }
        catch (Exception ex)
        {
            return new QueryExecutionResult
            {
                Success = false,
                Message = $"SQLite error: {ex.Message}",
                Exception = ex
            };
        }
    }

    public async Task SaveQueryHistoryAsync(string queryText, string executionTime, int rowCount, string status = "Success", string databaseName = "")
    {
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            const string sql = @"
                INSERT INTO QueryHistory (QueryText, ExecutedAt, ExecutionTime, RowCount, Status, DatabaseName)
                VALUES (@queryText, datetime('now'), @executionTime, @rowCount, @status, @databaseName);";

            await connection.ExecuteAsync(sql, new
            {
                queryText,
                executionTime,
                rowCount,
                status,
                databaseName = databaseName ?? string.Empty
            }).ConfigureAwait(false);

            lock (_historyLock)
            {
                _cachedQueryHistory = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveQueryHistoryAsync error: {ex.Message}");
        }
    }

    public async Task<List<QueryHistoryRecord>> GetQueryHistoryAsync(bool forceReload = false)
    {
        if (!forceReload && _cachedQueryHistory != null)
        {
            lock (_historyLock)
            {
                if (_cachedQueryHistory != null)
                {
                    return _cachedQueryHistory.Select(h => new QueryHistoryRecord
                    {
                        Id = h.Id,
                        QueryText = h.QueryText,
                        ExecutedAt = h.ExecutedAt,
                        ExecutionTime = h.ExecutionTime,
                        RowCount = h.RowCount,
                        Status = h.Status,
                        DatabaseName = h.DatabaseName
                    }).ToList();
                }
            }
        }

        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            const string sql = @"
                SELECT Id, QueryText, ExecutedAt, ExecutionTime, RowCount, Status, COALESCE(DatabaseName, '') AS DatabaseName
                FROM QueryHistory 
                WHERE ExecutedAt >= datetime('now', '-30 days')
                ORDER BY Id DESC 
                LIMIT 100;";

            var result = (await connection.QueryAsync<QueryHistoryRecord>(sql).ConfigureAwait(false)).ToList();
            lock (_historyLock)
            {
                _cachedQueryHistory = result.Select(h => new QueryHistoryRecord
                {
                    Id = h.Id,
                    QueryText = h.QueryText,
                    ExecutedAt = h.ExecutedAt,
                    ExecutionTime = h.ExecutionTime,
                    RowCount = h.RowCount,
                    Status = h.Status,
                    DatabaseName = h.DatabaseName
                }).ToList();
            }
            return result;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetQueryHistoryAsync error: {ex.Message}");
            return new List<QueryHistoryRecord>();
        }
    }

    public async Task ClearQueryHistoryAsync()
    {
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await connection.ExecuteAsync("DELETE FROM QueryHistory;").ConfigureAwait(false);
            lock (_historyLock)
            {
                _cachedQueryHistory = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] ClearQueryHistoryAsync error: {ex.Message}");
        }
    }

    public async Task<List<SavedQueryFolderRecord>> GetSavedQueryFoldersAsync()
    {
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            const string sql = "SELECT Id, Name, IsExpanded, COALESCE(DirectoryPath, '') AS DirectoryPath, CreatedAt FROM SavedQueryFolders ORDER BY Name ASC;";
            return (await connection.QueryAsync<SavedQueryFolderRecord>(sql).ConfigureAwait(false)).ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetSavedQueryFoldersAsync error: {ex.Message}");
            return new List<SavedQueryFolderRecord>();
        }
    }

    public async Task SaveQueryFolderAsync(string name, string directoryPath = "")
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            const string sql = @"
                INSERT INTO SavedQueryFolders (Name, IsExpanded, DirectoryPath, CreatedAt)
                VALUES (@name, 1, @directoryPath, datetime('now'))
                ON CONFLICT(Name) DO UPDATE SET
                    DirectoryPath = CASE WHEN @directoryPath != '' THEN @directoryPath ELSE DirectoryPath END;";
            await connection.ExecuteAsync(sql, new
            {
                name = name.Trim(),
                directoryPath = directoryPath?.Trim() ?? string.Empty
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveQueryFolderAsync error: {ex.Message}");
        }
    }

    public async Task RenameSavedQueryFolderAsync(string oldName, string newName)
    {
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName)) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await connection.ExecuteAsync("UPDATE SavedQueryFolders SET Name = @newName WHERE Name = @oldName;", new { oldName, newName = newName.Trim() }).ConfigureAwait(false);
            await connection.ExecuteAsync("UPDATE SavedQueries SET FolderName = @newName WHERE FolderName = @oldName;", new { oldName, newName = newName.Trim() }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] RenameSavedQueryFolderAsync error: {ex.Message}");
        }
    }

    public async Task DeleteSavedQueryFolderAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await connection.ExecuteAsync("UPDATE SavedQueries SET FolderName = '' WHERE FolderName = @name;", new { name }).ConfigureAwait(false);
            await connection.ExecuteAsync("DELETE FROM SavedQueryFolders WHERE Name = @name;", new { name }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] DeleteSavedQueryFolderAsync error: {ex.Message}");
        }
    }

    public async Task<List<SavedQueryRecord>> GetSavedQueriesAsync()
    {
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            const string sql = @"
                SELECT Id, Title, QueryText, COALESCE(FolderName, '') AS FolderName, COALESCE(FilePath, '') AS FilePath, IsPinned, UpdatedAt
                FROM SavedQueries
                ORDER BY Title ASC;";
            return (await connection.QueryAsync<SavedQueryRecord>(sql).ConfigureAwait(false)).ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetSavedQueriesAsync error: {ex.Message}");
            return new List<SavedQueryRecord>();
        }
    }

    public async Task<int> SaveOrUpdateSavedQueryAsync(SavedQueryRecord record)
    {
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            string normalizedFolder = record.FolderName?.Trim() ?? string.Empty;
            string normalizedFilePath = record.FilePath?.Trim() ?? string.Empty;
            record.FolderName = normalizedFolder;
            record.FilePath = normalizedFilePath;

            if (!string.IsNullOrEmpty(normalizedFolder))
            {
                await connection.ExecuteAsync(
                    "INSERT OR IGNORE INTO SavedQueryFolders (Name, IsExpanded, DirectoryPath, CreatedAt) VALUES (@name, 1, '', datetime('now'));",
                    new { name = normalizedFolder }).ConfigureAwait(false);
            }

            if (record.Id > 0)
            {
                const string updateSql = @"
                    UPDATE SavedQueries
                    SET Title = @Title, QueryText = @QueryText, FolderName = @FolderName, FilePath = @FilePath, IsPinned = @IsPinned, UpdatedAt = datetime('now')
                    WHERE Id = @Id;";
                await connection.ExecuteAsync(updateSql, new
                {
                    record.Id,
                    record.Title,
                    record.QueryText,
                    FolderName = normalizedFolder,
                    FilePath = normalizedFilePath,
                    IsPinned = record.IsPinned ? 1 : 0
                }).ConfigureAwait(false);
                return record.Id;
            }
            else
            {
                const string insertSql = @"
                    INSERT INTO SavedQueries (Title, QueryText, FolderName, FilePath, IsPinned, UpdatedAt)
                    VALUES (@Title, @QueryText, @FolderName, @FilePath, @IsPinned, datetime('now'));
                    SELECT last_insert_rowid();";
                int id = await connection.ExecuteScalarAsync<int>(insertSql, new
                {
                    record.Title,
                    record.QueryText,
                    FolderName = normalizedFolder,
                    FilePath = normalizedFilePath,
                    IsPinned = record.IsPinned ? 1 : 0
                }).ConfigureAwait(false);
                record.Id = id;
                return id;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveOrUpdateSavedQueryAsync error: {ex.Message}");
            return 0;
        }
    }

    public async Task UpdateSavedQueryFilePathAsync(int id, string filePath)
    {
        if (id <= 0) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await connection.ExecuteAsync(
                "UPDATE SavedQueries SET FilePath = @filePath, UpdatedAt = datetime('now') WHERE Id = @id;",
                new { id, filePath = filePath?.Trim() ?? string.Empty }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] UpdateSavedQueryFilePathAsync error: {ex.Message}");
        }
    }

    public async Task RenameSavedQueryAsync(int id, string newTitle)
    {
        if (id <= 0 || string.IsNullOrWhiteSpace(newTitle)) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await connection.ExecuteAsync(
                "UPDATE SavedQueries SET Title = @title, UpdatedAt = datetime('now') WHERE Id = @id;",
                new { id, title = newTitle.Trim() }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] RenameSavedQueryAsync error: {ex.Message}");
        }
    }

    public async Task MoveSavedQueryToFolderAsync(int id, string folderName)
    {
        if (id <= 0) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            string trimmed = folderName?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(trimmed))
            {
                await connection.ExecuteAsync(
                    "INSERT OR IGNORE INTO SavedQueryFolders (Name, IsExpanded, CreatedAt) VALUES (@name, 1, datetime('now'));",
                    new { name = trimmed }).ConfigureAwait(false);
            }
            await connection.ExecuteAsync(
                "UPDATE SavedQueries SET FolderName = @folder, UpdatedAt = datetime('now') WHERE Id = @id;",
                new { id, folder = trimmed }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] MoveSavedQueryToFolderAsync error: {ex.Message}");
        }
    }

    public async Task ToggleSavedQueryPinAsync(int id, bool isPinned)
    {
        if (id <= 0) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await connection.ExecuteAsync(
                "UPDATE SavedQueries SET IsPinned = @pinned, UpdatedAt = datetime('now') WHERE Id = @id;",
                new { id, pinned = isPinned ? 1 : 0 }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] ToggleSavedQueryPinAsync error: {ex.Message}");
        }
    }

    public async Task DeleteSavedQueryAsync(int id)
    {
        if (id <= 0) return;
        try
        {
            await InitializeAsync().ConfigureAwait(false);
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await connection.ExecuteAsync("DELETE FROM SavedQueries WHERE Id = @id;", new { id }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] DeleteSavedQueryAsync error: {ex.Message}");
        }
    }

    public async Task<int> SaveConnectionAsync(string server, int port, string databaseName, string authType, string username, DatabaseType databaseType = DatabaseType.MSSQL, string password = "")
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            string dbTypeStr = databaseType.ToDialectString();

            // Check if connection with same server, port, database and type already exists
            const string findSql = @"
                SELECT Id FROM Connections 
                WHERE Server = @server AND Port = @port AND DatabaseName = @databaseName AND DatabaseType = @databaseType 
                LIMIT 1;";

            string safeServer = server ?? "localhost";
            string safeDatabase = databaseName ?? "master";
            string safeAuthType = authType ?? "SQL Server Authentication";

            int existingId = await connection.ExecuteScalarAsync<int>(findSql, new
            {
                server = safeServer,
                port,
                databaseName = safeDatabase,
                databaseType = dbTypeStr
            });

            if (existingId > 0)
            {
                await UpdateConnectionAsync(existingId, safeServer, port, safeDatabase, safeAuthType, username ?? string.Empty, databaseType, password ?? string.Empty);
                lock (_connsLock)
                {
                    _cachedRecentConnections = null;
                }
                return existingId;
            }

            const string sql = @"
                INSERT INTO Connections (Server, Port, DatabaseName, AuthType, Username, Password, DatabaseType, LastConnectedAt)
                VALUES (@server, @port, @databaseName, @authType, @username, @password, @databaseType, datetime('now'));
                SELECT last_insert_rowid();";

            int newId = await connection.ExecuteScalarAsync<int>(sql, new
            {
                server = server ?? "localhost",
                port,
                databaseName = databaseName ?? "master",
                authType = authType ?? "SQL Server Authentication",
                username = username ?? string.Empty,
                password = password ?? string.Empty,
                databaseType = dbTypeStr
            });

            lock (_connsLock)
            {
                _cachedRecentConnections = null;
            }
            return newId;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveConnectionAsync error: {ex.Message}");
            return 0;
        }
    }

    public async Task<bool> UpdateConnectionAsync(int id, string server, int port, string databaseName, string authType, string username, DatabaseType databaseType = DatabaseType.MSSQL, string password = "")
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                UPDATE Connections 
                SET Server = @server, Port = @port, DatabaseName = @databaseName, 
                    AuthType = @authType, Username = @username,
                    Password = CASE WHEN @password != '' THEN @password ELSE Password END,
                    DatabaseType = @databaseType, 
                    LastConnectedAt = datetime('now')
                WHERE Id = @id;";

            int affected = await connection.ExecuteAsync(sql, new
            {
                id,
                server = server ?? "localhost",
                port,
                databaseName = databaseName ?? "master",
                authType = authType ?? "SQL Server Authentication",
                username = username ?? string.Empty,
                password = password ?? string.Empty,
                databaseType = databaseType.ToDialectString()
            });

            lock (_connsLock)
            {
                _cachedRecentConnections = null;
            }
            return affected > 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] UpdateConnectionAsync error: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> DeleteConnectionAsync(int id)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "DELETE FROM Connections WHERE Id = @id;";
            int affected = await connection.ExecuteAsync(sql, new { id });

            lock (_connsLock)
            {
                _cachedRecentConnections = null;
            }
            return affected > 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] DeleteConnectionAsync error: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> DeleteConnectionAsync(string server, string databaseName)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "DELETE FROM Connections WHERE Server = @server AND DatabaseName = @databaseName;";
            int affected = await connection.ExecuteAsync(sql, new { server, databaseName });

            lock (_connsLock)
            {
                _cachedRecentConnections = null;
            }
            return affected > 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] DeleteConnectionAsync error: {ex.Message}");
            return false;
        }
    }

    public async Task<List<ConnectionRecord>> GetRecentConnectionsAsync(bool forceReload = false)
    {
        if (!forceReload && _cachedRecentConnections != null)
        {
            lock (_connsLock)
            {
                if (_cachedRecentConnections != null)
                {
                    return _cachedRecentConnections.Select(c => c.Clone()).ToList();
                }
            }
        }

        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT Id, Server, Port, DatabaseName, AuthType, COALESCE(Username, '') AS Username, 
                       COALESCE(Password, '') AS Password,
                       COALESCE(DatabaseType, 'MSSQL') AS DatabaseType, LastConnectedAt,
                       COALESCE(FolderName, '') AS FolderName,
                       COALESCE(ConfigFilePath, '') AS ConfigFilePath
                FROM Connections 
                WHERE Server NOT LIKE '%quell%' AND DatabaseName NOT LIKE '%quell%' AND Server NOT LIKE '%fdb_studio%' AND DatabaseName NOT LIKE '%fdb_studio%'
                ORDER BY LastConnectedAt DESC, Id DESC 
                LIMIT 20;";

            var result = (await connection.QueryAsync<ConnectionRecord>(sql)).ToList();
            lock (_connsLock)
            {
                _cachedRecentConnections = result.Select(c => c.Clone()).ToList();
            }
            return result;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetRecentConnectionsAsync error: {ex.Message}");
            return new List<ConnectionRecord>();
        }
    }

    public async Task<ConnectionRecord?> GetConnectionByIdAsync(int id)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT Id, Server, Port, DatabaseName, AuthType, COALESCE(Username, '') AS Username, 
                       COALESCE(Password, '') AS Password,
                       COALESCE(DatabaseType, 'MSSQL') AS DatabaseType, LastConnectedAt,
                       COALESCE(FolderName, '') AS FolderName,
                       COALESCE(ConfigFilePath, '') AS ConfigFilePath
                FROM Connections 
                WHERE Id = @id AND Server NOT LIKE '%quell%' AND DatabaseName NOT LIKE '%quell%' AND Server NOT LIKE '%fdb_studio%' AND DatabaseName NOT LIKE '%fdb_studio%';";

            return await connection.QueryFirstOrDefaultAsync<ConnectionRecord>(sql, new { id });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetConnectionByIdAsync error: {ex.Message}");
            return null;
        }
    }

    public async Task<List<ConnectionFolderRecord>> GetConnectionFoldersAsync()
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            const string sql = "SELECT Id, Name, IsExpanded, COALESCE(DirectoryPath, '') AS DirectoryPath, CreatedAt FROM ConnectionFolders ORDER BY Name ASC;";
            return (await connection.QueryAsync<ConnectionFolderRecord>(sql).ConfigureAwait(false)).ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetConnectionFoldersAsync error: {ex.Message}");
            return new List<ConnectionFolderRecord>();
        }
    }

    public async Task CreateConnectionFolderAsync(string name, string directoryPath = "")
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            await connection.ExecuteAsync(@"
                INSERT INTO ConnectionFolders (Name, IsExpanded, DirectoryPath, CreatedAt)
                VALUES (@name, 1, @directoryPath, datetime('now'))
                ON CONFLICT(Name) DO UPDATE SET
                    DirectoryPath = CASE WHEN @directoryPath != '' THEN @directoryPath ELSE DirectoryPath END;",
                new
                {
                    name = name.Trim(),
                    directoryPath = directoryPath?.Trim() ?? string.Empty
                });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] CreateConnectionFolderAsync error: {ex.Message}");
        }
    }

    public async Task UpdateConnectionConfigFilePathAsync(int connectionId, string configFilePath)
    {
        if (connectionId <= 0) return;
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            await connection.ExecuteAsync(
                "UPDATE Connections SET ConfigFilePath = @configFilePath WHERE Id = @id;",
                new { id = connectionId, configFilePath = configFilePath?.Trim() ?? string.Empty });
            lock (_connsLock)
            {
                _cachedRecentConnections = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] UpdateConnectionConfigFilePathAsync error: {ex.Message}");
        }
    }

    public async Task DeleteConnectionFolderAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            await connection.ExecuteAsync("UPDATE Connections SET FolderName = '' WHERE FolderName = @name;", new { name });
            await connection.ExecuteAsync("DELETE FROM ConnectionFolders WHERE Name = @name;", new { name });
            lock (_connsLock)
            {
                _cachedRecentConnections = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] DeleteConnectionFolderAsync error: {ex.Message}");
        }
    }

    public async Task MoveConnectionToFolderAsync(int connectionId, string folderName)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            string trimmed = folderName?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(trimmed))
            {
                await connection.ExecuteAsync(
                    "INSERT OR IGNORE INTO ConnectionFolders (Name, IsExpanded, CreatedAt) VALUES (@name, 1, datetime('now'));",
                    new { name = trimmed });
            }
            await connection.ExecuteAsync("UPDATE Connections SET FolderName = @folderName WHERE Id = @id;", new { id = connectionId, folderName = trimmed });
            lock (_connsLock)
            {
                _cachedRecentConnections = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] MoveConnectionToFolderAsync error: {ex.Message}");
        }
    }

    public async Task<string> GetSettingAsync(string key, string defaultValue = "")
    {
        if (_settingsLoaded && _settingsCache.TryGetValue(key, out var cachedVal))
        {
            return cachedVal;
        }

        try
        {
            await InitializeAsync();
            if (_settingsLoaded && _settingsCache.TryGetValue(key, out var cachedVal2))
            {
                return cachedVal2;
            }

            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "SELECT Value FROM AppSettings WHERE Key = @key LIMIT 1;";
            var result = await connection.ExecuteScalarAsync<string?>(sql, new { key });
            if (result != null)
            {
                _settingsCache[key] = result;
                return result;
            }
            return defaultValue;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetSettingAsync error: {ex.Message}");
            return defaultValue;
        }
    }

    public async Task SaveSettingAsync(string key, string value)
    {
        if (string.IsNullOrEmpty(key)) return;
        string safeValue = value ?? string.Empty;

        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                INSERT INTO AppSettings (Key, Value, UpdatedAt) 
                VALUES (@key, @value, datetime('now'))
                ON CONFLICT(Key) DO UPDATE SET Value = @value, UpdatedAt = datetime('now');";

            await connection.ExecuteAsync(sql, new { key, value = safeValue });
            _settingsCache[key] = safeValue;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveSettingAsync error: {ex.Message}");
        }
    }

    public async Task SaveSettingsBatchAsync(IDictionary<string, string> settings)
    {
        if (settings == null || settings.Count == 0) return;

        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();
            await using var tx = await connection.BeginTransactionAsync();

            const string sql = @"
                INSERT INTO AppSettings (Key, Value, UpdatedAt) 
                VALUES (@key, @value, datetime('now'))
                ON CONFLICT(Key) DO UPDATE SET Value = @value, UpdatedAt = datetime('now');";

            foreach (var kvp in settings)
            {
                if (string.IsNullOrEmpty(kvp.Key)) continue;
                await connection.ExecuteAsync(sql, new { key = kvp.Key, value = kvp.Value ?? string.Empty }, transaction: tx);
            }
            await tx.CommitAsync();

            foreach (var kvp in settings)
            {
                if (!string.IsNullOrEmpty(kvp.Key))
                {
                    _settingsCache[kvp.Key] = kvp.Value ?? string.Empty;
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveSettingsBatchAsync error: {ex.Message}");
        }
    }

    public async Task<string> GetThemeAsync() => await GetSettingAsync("Theme", "Light");
    public async Task SaveThemeAsync(string theme) => await SaveSettingAsync("Theme", theme);

    public async Task<string> GetKeywordColorAsync() => await GetSettingAsync("KeywordColor", "Blue");
    public async Task SaveKeywordColorAsync(string color) => await SaveSettingAsync("KeywordColor", color);

    public async Task<List<ShortcutDbRecord>> GetShortcutsFromDbAsync(bool forceReload = false)
    {
        if (!forceReload && _cachedShortcuts != null)
        {
            lock (_shortcutsLock)
            {
                if (_cachedShortcuts != null)
                {
                    return _cachedShortcuts.Select(s => new ShortcutDbRecord
                    {
                        Id = s.Id,
                        Name = s.Name,
                        Category = s.Category,
                        KeyGesture = s.KeyGesture,
                        DefaultGesture = s.DefaultGesture,
                        Description = s.Description
                    }).ToList();
                }
            }
        }

        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "SELECT Id, Name, Category, KeyGesture, DefaultGesture, Description FROM UserShortcuts ORDER BY Category, Name;";
            var result = (await connection.QueryAsync<ShortcutDbRecord>(sql)).ToList();
            lock (_shortcutsLock)
            {
                _cachedShortcuts = result.Select(s => new ShortcutDbRecord
                {
                    Id = s.Id,
                    Name = s.Name,
                    Category = s.Category,
                    KeyGesture = s.KeyGesture,
                    DefaultGesture = s.DefaultGesture,
                    Description = s.Description
                }).ToList();
            }
            return result;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetShortcutsFromDbAsync error: {ex.Message}");
            return new List<ShortcutDbRecord>();
        }
    }

    public async Task SaveShortcutToDbAsync(string id, string keyGesture)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                UPDATE UserShortcuts 
                SET KeyGesture = @keyGesture, UpdatedAt = datetime('now') 
                WHERE Id = @id;";
            await connection.ExecuteAsync(sql, new { id, keyGesture });

            lock (_shortcutsLock)
            {
                _cachedShortcuts = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveShortcutToDbAsync error: {ex.Message}");
        }
    }

    public async Task SaveShortcutsBatchAsync(IEnumerable<ShortcutDbRecord> records)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                INSERT INTO UserShortcuts (Id, Name, Category, KeyGesture, DefaultGesture, Description, UpdatedAt)
                VALUES (@Id, @Name, @Category, @KeyGesture, @DefaultGesture, @Description, datetime('now'))
                ON CONFLICT(Id) DO UPDATE SET KeyGesture = @KeyGesture, UpdatedAt = datetime('now');";
            await connection.ExecuteAsync(sql, records);

            lock (_shortcutsLock)
            {
                _cachedShortcuts = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveShortcutsBatchAsync error: {ex.Message}");
        }
    }

    public async Task ResetAllShortcutsInDbAsync()
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "UPDATE UserShortcuts SET KeyGesture = DefaultGesture, UpdatedAt = datetime('now');";
            await connection.ExecuteAsync(sql);

            lock (_shortcutsLock)
            {
                _cachedShortcuts = null;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] ResetAllShortcutsInDbAsync error: {ex.Message}");
        }
    }

    public async Task<string> GetGraphicsRenderingModeAsync()
    {
        return await GetSettingAsync("GraphicsRenderingMode", "Auto").ConfigureAwait(false);
    }

    public async Task SaveGraphicsRenderingModeAsync(string mode)
    {
        await SaveSettingAsync("GraphicsRenderingMode", mode ?? "Auto").ConfigureAwait(false);
    }

    public async Task<PanelCustomizationRecord> GetPanelCustomizationAsync()
    {
        var record = new PanelCustomizationRecord();
        try
        {
            record.EditorBackground = await GetSettingAsync("EditorBackground", "Default");
            record.EditorForeground = await GetSettingAsync("EditorForeground", "Default");
            record.SidebarBackground = await GetSettingAsync("SidebarBackground", "Default");
            record.SidebarHeaderBackground = await GetSettingAsync("SidebarHeaderBackground", "Default");
            record.SidebarItemHoverBackground = await GetSettingAsync("SidebarItemHoverBackground", "Default");
            record.SidebarTextColor = await GetSettingAsync("SidebarTextColor", "Default");
            record.SidebarBorderColor = await GetSettingAsync("SidebarBorderColor", "Default");

            record.ButtonAccentColor = await GetSettingAsync("ButtonAccentColor", "Default");
            record.ButtonBackgroundColor = await GetSettingAsync("ButtonBackgroundColor", "Default");
            record.ButtonTextColor = await GetSettingAsync("ButtonTextColor", "Default");
            record.ButtonBorderColor = await GetSettingAsync("ButtonBorderColor", "Default");

            record.BorderColor = await GetSettingAsync("BorderColor", "Default");
            record.SplitterColor = await GetSettingAsync("SplitterColor", "Default");
            record.TableBackground = await GetSettingAsync("TableBackground", "Default");

            record.TerminalBackground = await GetSettingAsync("TerminalBackground", "Default");
            record.TerminalForeground = await GetSettingAsync("TerminalForeground", "Default");

            string fontSizeStr = await GetSettingAsync("EditorFontSize", "13");
            if (double.TryParse(fontSizeStr, System.Globalization.CultureInfo.InvariantCulture, out double fs))
            {
                record.EditorFontSize = fs;
            }

            string lineNumsStr = await GetSettingAsync("EditorShowLineNumbers", "true");
            record.EditorShowLineNumbers = ParseBoolSetting(lineNumsStr, defaultValue: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetPanelCustomizationAsync error: {ex.Message}");
        }
        return record;
    }

    public async Task SavePanelCustomizationAsync(PanelCustomizationRecord record)
    {
        try
        {
            var dict = new Dictionary<string, string>
            {
                ["EditorBackground"] = record.EditorBackground,
                ["EditorForeground"] = record.EditorForeground,
                ["SidebarBackground"] = record.SidebarBackground,
                ["SidebarHeaderBackground"] = record.SidebarHeaderBackground,
                ["SidebarItemHoverBackground"] = record.SidebarItemHoverBackground,
                ["SidebarTextColor"] = record.SidebarTextColor,
                ["SidebarBorderColor"] = record.SidebarBorderColor,
                ["ButtonAccentColor"] = record.ButtonAccentColor,
                ["ButtonBackgroundColor"] = record.ButtonBackgroundColor,
                ["ButtonTextColor"] = record.ButtonTextColor,
                ["ButtonBorderColor"] = record.ButtonBorderColor,
                ["BorderColor"] = record.BorderColor,
                ["SplitterColor"] = record.SplitterColor,
                ["TableBackground"] = record.TableBackground,
                ["TerminalBackground"] = record.TerminalBackground,
                ["TerminalForeground"] = record.TerminalForeground,
                ["EditorFontSize"] = record.EditorFontSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["EditorShowLineNumbers"] = record.EditorShowLineNumbers ? "true" : "false"
            };
            await SaveSettingsBatchAsync(dict);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SavePanelCustomizationAsync error: {ex.Message}");
        }
    }

    public async Task<TableCustomizationRecord> GetTableCustomizationAsync()
    {
        var record = new TableCustomizationRecord();
        try
        {
            string rhStr = await GetSettingAsync("TableRowHeight", "20");
            if (double.TryParse(rhStr, System.Globalization.CultureInfo.InvariantCulture, out double rh))
            {
                record.RowHeight = rh;
            }

            string hhStr = await GetSettingAsync("TableHeaderHeight", "26");
            if (double.TryParse(hhStr, System.Globalization.CultureInfo.InvariantCulture, out double hh))
            {
                record.HeaderHeight = hh;
            }

            string gwStr = await GetSettingAsync("TableGutterWidth", "56");
            if (double.TryParse(gwStr, System.Globalization.CultureInfo.InvariantCulture, out double gw))
            {
                record.GutterWidth = gw;
            }

            string fsStr = await GetSettingAsync("TableCellFontSize", "11");
            if (double.TryParse(fsStr, System.Globalization.CultureInfo.InvariantCulture, out double fs))
            {
                record.FontSize = fs;
            }

            record.TableBackground = await GetSettingAsync("TableBackground", "Default");
            record.AlternatingRowColor = await GetSettingAsync("TableAlternatingRowColor", "Default");
            record.CellTextColor = await GetSettingAsync("TableCellTextColor", "Default");
            record.HeaderBackground = await GetSettingAsync("TableHeaderBackground", "Default");
            record.HeaderTextColor = await GetSettingAsync("TableHeaderTextColor", "Default");
            record.GutterBackground = await GetSettingAsync("TableGutterBackground", "Default");
            record.GutterTextColor = await GetSettingAsync("TableGutterTextColor", "Default");
            record.GridLinesColor = await GetSettingAsync("TableGridLinesColor", "Default");
            record.SelectionColor = await GetSettingAsync("TableSelectionColor", "Default");

            string gridLinesStr = await GetSettingAsync("TableShowGridLines", "true");
            record.ShowGridLines = ParseBoolSetting(gridLinesStr, defaultValue: true);

            string altRowsStr = await GetSettingAsync("TableShowAlternatingRowColors", "true");
            record.ShowAlternatingRowColors = ParseBoolSetting(altRowsStr, defaultValue: true);

            record.UiModel = await GetSettingAsync("TableUiModel", "ExcelClassic");

            string formulaStr = await GetSettingAsync("TableShowFormulaBar", "true");
            record.ShowFormulaBar = ParseBoolSetting(formulaStr, defaultValue: true);

            string colLettersStr = await GetSettingAsync("TableShowExcelColumnLetters", "true");
            record.ShowExcelColumnLetters = ParseBoolSetting(colLettersStr, defaultValue: true);

            string colTypesStr = await GetSettingAsync("TableShowColumnDataTypes", "false");
            record.ShowColumnDataTypes = ParseBoolSetting(colTypesStr, defaultValue: false);

            string statusStatsStr = await GetSettingAsync("TableShowExcelStatusStats", "true");
            record.ShowExcelStatusStats = ParseBoolSetting(statusStatsStr, defaultValue: true);

            record.StripingMode = await GetSettingAsync("TableStripingMode", "Rows");
            record.GridLinesMode = await GetSettingAsync("TableGridLinesMode", "All");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetTableCustomizationAsync error: {ex.Message}");
        }
        return record;
    }

    private static bool ParseBoolSetting(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value)) return defaultValue;
        string trimmed = value.Trim();
        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) || trimmed == "1") return true;
        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase) || trimmed == "0") return false;
        return defaultValue;
    }

    public async Task SaveTableCustomizationAsync(TableCustomizationRecord record)
    {
        try
        {
            var dict = new Dictionary<string, string>
            {
                ["TableUiModel"] = record.UiModel,
                ["TableRowHeight"] = record.RowHeight.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["TableHeaderHeight"] = record.HeaderHeight.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["TableGutterWidth"] = record.GutterWidth.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["TableCellFontSize"] = record.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["TableBackground"] = record.TableBackground,
                ["TableAlternatingRowColor"] = record.AlternatingRowColor,
                ["TableCellTextColor"] = record.CellTextColor,
                ["TableHeaderBackground"] = record.HeaderBackground,
                ["TableHeaderTextColor"] = record.HeaderTextColor,
                ["TableGutterBackground"] = record.GutterBackground,
                ["TableGutterTextColor"] = record.GutterTextColor,
                ["TableGridLinesColor"] = record.GridLinesColor,
                ["TableSelectionColor"] = record.SelectionColor,
                ["TableShowGridLines"] = record.ShowGridLines ? "true" : "false",
                ["TableShowAlternatingRowColors"] = record.ShowAlternatingRowColors ? "true" : "false",
                ["TableShowFormulaBar"] = record.ShowFormulaBar ? "true" : "false",
                ["TableShowExcelColumnLetters"] = record.ShowExcelColumnLetters ? "true" : "false",
                ["TableShowColumnDataTypes"] = record.ShowColumnDataTypes ? "true" : "false",
                ["TableShowExcelStatusStats"] = record.ShowExcelStatusStats ? "true" : "false",
                ["TableStripingMode"] = record.StripingMode,
                ["TableGridLinesMode"] = record.GridLinesMode
            };
            await SaveSettingsBatchAsync(dict);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] SaveTableCustomizationAsync error: {ex.Message}");
        }
    }

    public async Task<int> RecordGridMutationAsync(GridMutationAuditRecord record)
    {
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                INSERT INTO GridMutationAudit
                    (SessionKey, DatabaseName, DatabaseType, TableName, OperationType, ForwardSql, InverseSql, AffectedRowCount, SummaryText, ExecutedAt, IsUndone)
                VALUES
                    (@SessionKey, @DatabaseName, @DatabaseType, @TableName, @OperationType, @ForwardSql, @InverseSql, @AffectedRowCount, @SummaryText, datetime('now'), 0);
                SELECT last_insert_rowid();";

            return await connection.ExecuteScalarAsync<int>(sql, new
            {
                record.SessionKey,
                record.DatabaseName,
                DatabaseType = record.DatabaseType.ToDialectString(),
                record.TableName,
                OperationType = record.OperationType.ToStorageString(),
                record.ForwardSql,
                record.InverseSql,
                record.AffectedRowCount,
                record.SummaryText
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] RecordGridMutationAsync error: {ex.Message}");
            return 0;
        }
    }

    public async Task<GridMutationAuditRecord?> GetLatestUndoableMutationAsync(string sessionKey)
    {
        if (string.IsNullOrWhiteSpace(sessionKey)) return null;
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT Id, SessionKey, DatabaseName, DatabaseType, TableName, OperationType, ForwardSql, InverseSql, AffectedRowCount, SummaryText, ExecutedAt, IsUndone, UndoneAt
                FROM GridMutationAudit
                WHERE SessionKey = @sessionKey AND IsUndone = 0
                ORDER BY Id DESC
                LIMIT 1;";

            return await connection.QueryFirstOrDefaultAsync<GridMutationAuditRecord>(sql, new { sessionKey });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetLatestUndoableMutationAsync error: {ex.Message}");
            return null;
        }
    }

    public async Task<List<GridMutationAuditRecord>> GetRecentUndoableMutationsAsync(string sessionKey, int limit = 15)
    {
        if (string.IsNullOrWhiteSpace(sessionKey)) return new List<GridMutationAuditRecord>();
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT Id, SessionKey, DatabaseName, DatabaseType, TableName, OperationType, ForwardSql, InverseSql, AffectedRowCount, SummaryText, ExecutedAt, IsUndone, UndoneAt
                FROM GridMutationAudit
                WHERE SessionKey = @sessionKey AND IsUndone = 0
                ORDER BY Id DESC
                LIMIT @limit;";

            var rows = await connection.QueryAsync<GridMutationAuditRecord>(sql, new { sessionKey, limit });
            return rows.ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] GetRecentUndoableMutationsAsync error: {ex.Message}");
            return new List<GridMutationAuditRecord>();
        }
    }

    public async Task MarkMutationUndoneAsync(int auditId)
    {
        if (auditId <= 0) return;
        try
        {
            await InitializeAsync();
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                UPDATE GridMutationAudit
                SET IsUndone = 1, UndoneAt = datetime('now')
                WHERE Id = @auditId;";

            await connection.ExecuteAsync(sql, new { auditId });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DatabaseStorageService] MarkMutationUndoneAsync error: {ex.Message}");
        }
    }

    public async Task<bool> GetSuppressDryRunSuggestionAsync()
    {
        string val = await GetSettingAsync("SuppressDryRunSuggestion", "false");
        return string.Equals(val, "true", StringComparison.OrdinalIgnoreCase) || val == "1";
    }

    public async Task SaveSuppressDryRunSuggestionAsync(bool suppress)
    {
        await SaveSettingAsync("SuppressDryRunSuggestion", suppress ? "true" : "false");
    }

    public async Task<string> GetLastFolderParentPathAsync(WorkspaceFolderKind kind)
    {
        string key = kind == WorkspaceFolderKind.SavedQueries
            ? "LastQueryFolderParentPath"
            : "LastConnectionFolderParentPath";
        string saved = await GetSettingAsync(key, string.Empty).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(saved)
            ? WorkspaceFolderFileService.GetDefaultRootDirectory(kind)
            : saved;
    }

    public async Task SaveLastFolderParentPathAsync(WorkspaceFolderKind kind, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string key = kind == WorkspaceFolderKind.SavedQueries
            ? "LastQueryFolderParentPath"
            : "LastConnectionFolderParentPath";
        await SaveSettingAsync(key, path.Trim()).ConfigureAwait(false);
    }
}
