namespace OneSClusterConsole.Core.Interfaces;

public sealed record DbmsCheckResult
{
    public bool Exists { get; init; }
    public string State { get; init; } = "";
    public string? Error { get; init; }
    public string ServerHost { get; init; } = "";
    public string DatabaseName { get; init; } = "";
}

public interface IDbmsCheckService
{
    Task<DbmsCheckResult> CheckDatabaseExistsAsync(string? dbmsType, string? dbServer, string? dbName, CancellationToken ct = default);
}
