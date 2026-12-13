using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Interfaces;

/// <summary>Управление человекочитаемыми алиасами (вторыми именами) кластеров 1С.</summary>
public interface IClusterAliasService
{
    Task<IReadOnlyDictionary<Guid, ClusterAliasEntry>> GetAllAsync(CancellationToken ct = default);
    Task<ClusterAliasEntry?> GetAsync(Guid clusterId, CancellationToken ct = default);
    Task SetAsync(Guid clusterId, string alias, string? description = null, CancellationToken ct = default);
    Task RemoveAsync(Guid clusterId, CancellationToken ct = default);
}
