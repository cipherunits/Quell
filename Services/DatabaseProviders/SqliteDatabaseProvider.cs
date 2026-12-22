using System;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Quell.Services.DatabaseProviders;

public class SqliteDatabaseProvider : IDatabaseProvider
{
    public DatabaseType DatabaseType => DatabaseType.SQLite;
    public string Id => "SQLite";
    public string DisplayName => "SQLite";
    public string ShortDescription => "Embedded local database file or memory";
    public int DefaultPort => 0;
    public string DefaultDatabase => "main";
    public string DefaultUsername => "";
    public bool IsFileBased => true;
    public bool SupportsWindowsAuth => false;
    public bool SupportsTrustServerCert => false;

    public static string ResolveSource(DatabaseConnectionConfig? config)
    {
        if (config == null) return ":memory:";

        string filePath = config.FilePath?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(filePath) && !string.Equals(filePath, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return filePath;
        }

        string server = config.Server?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(server) && !string.Equals(server, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return server;
        }

        return ":memory:";
    }

    public string BuildConnectionString(DatabaseConnectionConfig config)
    {
        var builder = new SqliteConnectionStringBuilder();
        string source = ResolveSource(config);
        builder.DataSource = source;
        if (config != null && !string.IsNullOrWhiteSpace(config.Password))
        {
            builder.Password = config.Password;
        }
        return builder.ConnectionString;
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(DatabaseConnectionConfig config, CancellationToken cancellationToken = default)
    {
        return await Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                string source = ResolveSource(config);
                if (source != ":memory:" && !File.Exists(source))
                {
                    // Verify directory exists or can be created
                    string? dir = Path.GetDirectoryName(source);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        return new ConnectionTestResult
                        {
                            Success = false,
                            Message = $"Directory does not exist: {dir}",
                            LatencyMs = 0
                        };
                    }
                }

                string connStr = BuildConnectionString(config);
                await using var conn = new SqliteConnection(connStr);
                await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT sqlite_version();";
                var ver = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                sw.Stop();

                return new ConnectionTestResult
                {
                    Success = true,
                    Message = $"Connected to SQLite database in {sw.ElapsedMilliseconds} ms!",
                    ServerVersion = $"SQLite v{ver}",
                    LatencyMs = sw.ElapsedMilliseconds
                };
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new ConnectionTestResult
                {
                    Success = false,
                    Message = $"SQLite error: {DatabaseExceptionFormatter.Format(ex, config)}",
                    LatencyMs = sw.ElapsedMilliseconds,
                    Exception = ex
                };
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IDbConnection> CreateOpenConnectionAsync(DatabaseConnectionConfig config, CancellationToken cancellationToken = default)
    {
        return await Task.Run(async () =>
        {
            string connStr = BuildConnectionString(config);
            var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            return (IDbConnection)conn;
        }, cancellationToken).ConfigureAwait(false);
    }
}
