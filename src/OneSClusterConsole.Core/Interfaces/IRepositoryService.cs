using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Interfaces;

/// <summary>Сервис доступа к списку адресов хранилищ 1С (1C_RepoHttp).</summary>
public interface IRepositoryService
{
    RepositoryReport Current { get; }
    Task<RepositoryReport> RefreshAsync(CancellationToken ct = default);
}
