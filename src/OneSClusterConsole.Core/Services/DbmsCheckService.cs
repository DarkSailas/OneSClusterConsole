using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

public sealed class DbmsCheckService : IDbmsCheckService
{
    private readonly DbmsConfig _config;
    private readonly ISqlHostResolver _hostResolver;
    private readonly ILogger<DbmsCheckService> _logger;
    private readonly ConcurrentDictionary<string, (DateTime CachedAt, DbmsCheckResult Result)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public DbmsCheckService(
        IOptions<ConsoleConfig> options,
        ISqlHostResolver hostResolver,
        ILogger<DbmsCheckService> logger)
    {
        _config = options.Value.Dbms;
        _hostResolver = hostResolver;
        _logger = logger;
    }

    public async Task<SqlSnapshot> ReadSnapshotAsync(string dbms, string server, string database, int spid, CancellationToken ct)
    {
        if (!string.Equals(dbms, "MSSQLServer", StringComparison.OrdinalIgnoreCase))
            return new("Просмотр запросов поддерживается только для Microsoft SQL Server.");
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(database) ||
            !_config.SqlSnapshotServers.Contains(server, StringComparer.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(_config.DefaultSqlUsername) || string.IsNullOrEmpty(_config.DefaultSqlPassword))
            return new("Для этого сервера не настроен просмотр SQL. Проверьте SqlSnapshotServers и учётную запись мониторинга.");

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, UserID = _config.DefaultSqlUsername,
            Password = _config.DefaultSqlPassword, ConnectTimeout = Math.Clamp(_config.ConnectionTimeoutSeconds, 1, 8),
            TrustServerCertificate = _config.TrustServerCertificate, ApplicationName = "OneSClusterConsole"
        };
        try
        {
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 5;
            cmd.CommandText = """
                SELECT TOP (1) r.status, r.command, r.wait_type, r.blocking_session_id,
                    r.cpu_time, r.total_elapsed_time, r.logical_reads, r.writes,
                    LEFT(SUBSTRING(t.text, r.statement_start_offset / 2 + 1,
                        (CASE WHEN r.statement_end_offset = -1 THEN DATALENGTH(t.text)
                              ELSE r.statement_end_offset END - r.statement_start_offset) / 2 + 1), 4000)
                FROM sys.dm_exec_requests r
                OUTER APPLY sys.dm_exec_sql_text(r.sql_handle) t
                WHERE r.session_id = @spid AND r.database_id = DB_ID() AND r.session_id <> @@SPID
                ORDER BY r.start_time DESC, r.request_id DESC
                """;
            cmd.Parameters.Add("@spid", System.Data.SqlDbType.Int).Value = spid;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                return new("Активный запрос в этой базе не виден. Проверьте права мониторинга или повторите во время вызова.");
            return new("Снимок SQL Server", reader.GetString(0), reader.GetString(1), reader[2] as string,
                reader.IsDBNull(3) ? null : Convert.ToInt32(reader[3]), reader.GetInt32(4),
                reader.GetInt32(5), reader.GetInt64(6), reader.GetInt64(7), reader[8] as string);
        }
        catch (SqlException ex)
        {
            _logger.LogWarning("Не удалось получить снимок SQL Server, код {Code}", ex.Number);
            return new($"SQL Server недоступен или недостаточно прав (код {ex.Number}).");
        }
    }

    public async Task<DbmsCheckResult> CheckDatabaseExistsAsync(string? dbmsType, string? dbServer, string? dbName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dbServer) || string.IsNullOrWhiteSpace(dbName) || dbServer.Equals("Неизвестно", StringComparison.OrdinalIgnoreCase))
        {
            return new DbmsCheckResult
            {
                Exists = false,
                State = "UNKNOWN",
                Error = "Не указан сервер или имя базы данных",
                ServerHost = dbServer ?? "",
                DatabaseName = dbName ?? ""
            };
        }

        string resolvedHost = await _hostResolver.ResolveAsync(dbServer, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(resolvedHost))
        {
            resolvedHost = ServerNameHelper.NormalizeServerName(dbServer);
        }

        string cacheKey = $"{resolvedHost}:{dbName.Trim().ToLowerInvariant()}";
        if (_cache.TryGetValue(cacheKey, out var cached) && (DateTime.UtcNow - cached.CachedAt).TotalMinutes < 5)
        {
            return cached.Result;
        }

        bool isPostgres = (dbmsType != null && dbmsType.Contains("PostgreSQL", StringComparison.OrdinalIgnoreCase))
                          || dbServer.Contains(":5432")
                          || dbServer.Contains("pg", StringComparison.OrdinalIgnoreCase);

        DbmsCheckResult result;
        if (isPostgres)
        {
            result = await CheckPostgresAsync(resolvedHost, dbServer, dbName.Trim(), ct).ConfigureAwait(false);
        }
        else
        {
            result = await CheckSqlServerAsync(resolvedHost, dbServer, dbName.Trim(), ct).ConfigureAwait(false);
        }

        _cache[cacheKey] = (DateTime.UtcNow, result);
        return result;
    }

    private async Task<DbmsCheckResult> CheckSqlServerAsync(string targetHost, string originalServer, string dbName, CancellationToken ct)
    {
        int timeout = Math.Max(2, _config.ConnectionTimeoutSeconds);

        var attempts = new List<Action<SqlConnectionStringBuilder>>();

        if (!string.IsNullOrWhiteSpace(_config.DefaultSqlUsername))
        {
            attempts.Add(b =>
            {
                b.IntegratedSecurity = false;
                b.UserID = _config.DefaultSqlUsername;
                b.Password = _config.DefaultSqlPassword;
            });
        }

        attempts.Add(b =>
        {
            b.IntegratedSecurity = true;
        });

        Exception? lastEx = null;

        foreach (var configure in attempts)
        {
            try
            {
                var builder = new SqlConnectionStringBuilder
                {
                    DataSource = targetHost,
                    InitialCatalog = "master",
                    ConnectTimeout = timeout,
                    TrustServerCertificate = _config.TrustServerCertificate,
                    MultiSubnetFailover = true,
                    ApplicationName = "OneSClusterConsole.DbmsCheck"
                };

                configure(builder);

                using var conn = new SqlConnection(builder.ConnectionString);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linkedCts.CancelAfter(TimeSpan.FromSeconds(timeout + 2));

                await conn.OpenAsync(linkedCts.Token).ConfigureAwait(false);

                const string sql = "SELECT state_desc FROM sys.databases WHERE name = @dbName;";
                using var cmd = new SqlCommand(sql, conn);
                cmd.Parameters.Add(new SqlParameter("@dbName", System.Data.SqlDbType.NVarChar, 128) { Value = dbName });

                using var reader = await cmd.ExecuteReaderAsync(linkedCts.Token).ConfigureAwait(false);
                if (await reader.ReadAsync(linkedCts.Token).ConfigureAwait(false))
                {
                    string stateDesc = reader.IsDBNull(0) ? "ONLINE" : reader.GetString(0);
                    return new DbmsCheckResult
                    {
                        Exists = true,
                        State = stateDesc,
                        ServerHost = targetHost,
                        DatabaseName = dbName
                    };
                }

                return new DbmsCheckResult
                {
                    Exists = false,
                    State = "NOT_FOUND",
                    Error = "База данных отсутствует на сервере СУБД",
                    ServerHost = targetHost,
                    DatabaseName = dbName
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException || ct.IsCancellationRequested)
            {
                lastEx = ex;
                _logger.LogDebug(ex, "SQL check attempt failed on {Host} for database {DbName}", targetHost, dbName);
            }
        }

        return new DbmsCheckResult
        {
            Exists = false,
            State = "UNREACHABLE",
            Error = lastEx?.Message ?? "Не удалось подключиться к серверу СУБД",
            ServerHost = targetHost,
            DatabaseName = dbName
        };
    }

    private async Task<DbmsCheckResult> CheckPostgresAsync(string targetHost, string originalServer, string dbName, CancellationToken ct)
    {
        string host = targetHost.Contains(':') ? targetHost.Split(':')[0] : targetHost;
        int port = targetHost.Contains(':') && int.TryParse(targetHost.Split(':')[1], out int p) ? p : 5432;

        try
        {
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = host,
                Port = port,
                Database = "postgres",
                Username = _config.DefaultPgUsername,
                Password = _config.DefaultPgPassword,
                Timeout = Math.Max(2, _config.ConnectionTimeoutSeconds),
                CommandTimeout = Math.Max(2, _config.ConnectionTimeoutSeconds),
                ApplicationName = "OneSClusterConsole.DbmsCheck"
            };

            using var conn = new NpgsqlConnection(builder.ConnectionString);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linkedCts.CancelAfter(TimeSpan.FromSeconds(_config.ConnectionTimeoutSeconds + 2));

            await conn.OpenAsync(linkedCts.Token).ConfigureAwait(false);

            const string sql = "SELECT 1 FROM pg_database WHERE datname = @dbName;";
            using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.Add(new NpgsqlParameter("dbName", NpgsqlTypes.NpgsqlDbType.Text) { Value = dbName });

            var scalar = await cmd.ExecuteScalarAsync(linkedCts.Token).ConfigureAwait(false);
            if (scalar != null && scalar != DBNull.Value)
            {
                return new DbmsCheckResult
                {
                    Exists = true,
                    State = "ONLINE",
                    ServerHost = targetHost,
                    DatabaseName = dbName
                };
            }

            return new DbmsCheckResult
            {
                Exists = false,
                State = "NOT_FOUND",
                Error = "База данных отсутствует на сервере СУБД PostgreSQL",
                ServerHost = targetHost,
                DatabaseName = dbName
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || ct.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "PostgreSQL check attempt failed on {Host} for database {DbName}", targetHost, dbName);
            return new DbmsCheckResult
            {
                Exists = false,
                State = "UNREACHABLE",
                Error = ex.Message,
                ServerHost = targetHost,
                DatabaseName = dbName
            };
        }
    }
}
