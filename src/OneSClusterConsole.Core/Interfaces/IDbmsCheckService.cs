namespace OneSClusterConsole.Core.Interfaces;

public sealed record DbmsCheckResult
{
    public bool Exists { get; init; }
    public string State { get; init; } = "";
    public string? Error { get; init; }
    public string ServerHost { get; init; } = "";
    public string DatabaseName { get; init; } = "";
}

public sealed record SqlSnapshot(string Message, string? Status = null, string? Command = null,
    string? WaitType = null, int? BlockingSessionId = null, int? CpuMs = null, int? ElapsedMs = null,
    long? LogicalReads = null, long? Writes = null, string? Statement = null);

public interface IDbmsCheckService
{
    Task<SqlSnapshot> ReadSnapshotAsync(string dbms, string server, string database, int spid, CancellationToken ct);
    Task<DbmsCheckResult> CheckDatabaseExistsAsync(string? dbmsType, string? dbServer, string? dbName, CancellationToken ct = default);
}
