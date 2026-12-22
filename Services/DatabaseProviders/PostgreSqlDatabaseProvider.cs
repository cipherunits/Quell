using System;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace Quell.Services.DatabaseProviders;

public class PostgreSqlDatabaseProvider : IDatabaseProvider
{
    public DatabaseType DatabaseType => DatabaseType.PostgreSQL;
    public string Id => "PostgreSQL";
    public string DisplayName => "PostgreSQL";
    public string ShortDescription => "Open source object-relational database";
    public int DefaultPort => 5432;
    public string DefaultDatabase => "postgres";
    public string DefaultUsername => "postgres";
    public bool IsFileBased => false;
    public bool SupportsWindowsAuth => false;
    public bool SupportsTrustServerCert => false;

    public string BuildConnectionString(DatabaseConnectionConfig config)
    {
        if (config == null) return string.Empty;
        string host = string.IsNullOrWhiteSpace(config.Server) ? "localhost" : config.Server.Trim();
        int port = config.Port > 0 ? config.Port : 5432;
        int colonIdx = host.IndexOf(':');
        if (colonIdx > 0 && colonIdx == host.LastIndexOf(':'))
        {
            var parts = host.Split(':');
            if (int.TryParse(parts[1].Trim(), out int p) && p > 0)
            {
                host = parts[0].Trim();
                port = p;
            }
        }

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = port,
            Database = string.IsNullOrWhiteSpace(config.Database) ? "postgres" : config.Database.Trim(),
            Username = string.IsNullOrWhiteSpace(config.Username) ? "postgres" : config.Username.Trim(),
            Password = config.Password ?? string.Empty,
            Timeout = Math.Clamp(config.TimeoutSeconds, 3, 30)
        };
        return builder.ConnectionString;
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(DatabaseConnectionConfig config, CancellationToken cancellationToken = default)
    {
        return await Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                string connStr = BuildConnectionString(config);
                await using var conn = new NpgsqlConnection(connStr);

                int timeoutSec = Math.Min(8, Math.Clamp(config.TimeoutSeconds, 3, 30));
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

                await conn.OpenAsync(linkedCts.Token).ConfigureAwait(false);

                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT version();";
                var ver = await cmd.ExecuteScalarAsync(linkedCts.Token).ConfigureAwait(false);
                sw.Stop();

                string versionStr = ver?.ToString() ?? "PostgreSQL";
                string firstPart = versionStr.Split(',')[0].Trim();

                return new ConnectionTestResult
                {
                    Success = true,
                    Message = $"Connected to PostgreSQL in {sw.ElapsedMilliseconds} ms!",
                    ServerVersion = firstPart,
                    LatencyMs = sw.ElapsedMilliseconds
                };
            }
            catch (NpgsqlException ex)
            {
                sw.Stop();
                return new ConnectionTestResult
                {
                    Success = false,
                    Message = $"PostgreSQL Error: {DatabaseExceptionFormatter.Format(ex, config)}",
                    LatencyMs = sw.ElapsedMilliseconds,
                    Exception = ex
                };
            }
            catch (OperationCanceledException)
            {
                sw.Stop();
                return new ConnectionTestResult
                {
                    Success = false,
                    Message = DatabaseExceptionFormatter.Format(
                        new TimeoutException($"Connection timed out after {sw.ElapsedMilliseconds} ms. Ensure PostgreSQL is reachable on port {config.Port}."),
                        config),
                    LatencyMs = sw.ElapsedMilliseconds
                };
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new ConnectionTestResult
                {
                    Success = false,
                    Message = $"Connection failed ({sw.ElapsedMilliseconds} ms): {DatabaseExceptionFormatter.Format(ex, config)}",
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
            var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            return (IDbConnection)conn;
        }, cancellationToken).ConfigureAwait(false);
    }
}
