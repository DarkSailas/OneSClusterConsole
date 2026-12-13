using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>Потокобезопасная служба хранения и обновления алиасов кластеров с записью в data/cluster-aliases.json.</summary>
public sealed class ClusterAliasService : IClusterAliasService
{
    private readonly DataPaths _paths;
    private readonly ILogger<ClusterAliasService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, ClusterAliasEntry> _cache = new();
    private bool _initialized;

    public ClusterAliasService(DataPaths paths, ILogger<ClusterAliasService> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_initialized)
        {
            return;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            if (File.Exists(_paths.ClusterAliasesFile))
            {
                var doc = await JsonFile.ReadAsync<ClusterAliasesDocument>(_paths.ClusterAliasesFile, ct).ConfigureAwait(false);
                if (doc?.Aliases is not null)
                {
                    _cache.Clear();
                    foreach (var (key, entry) in doc.Aliases)
                    {
                        if (Guid.TryParse(key, out var id) && !string.IsNullOrWhiteSpace(entry.Alias))
                        {
                            _cache[id] = entry with { ClusterId = id };
                        }
                    }
                }
            }

            _initialized = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Ошибка при загрузке алиасов кластеров из {Path}", _paths.ClusterAliasesFile);
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<Guid, ClusterAliasEntry>> GetAllAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        return _cache;
    }

    public async Task<ClusterAliasEntry?> GetAsync(Guid clusterId, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        _cache.TryGetValue(clusterId, out var entry);
        return entry;
    }

    public async Task SetAsync(Guid clusterId, string alias, string? description = null, CancellationToken ct = default)
    {
        if (clusterId == Guid.Empty)
        {
            throw new ArgumentException("Некорректный идентификатор кластера", nameof(clusterId));
        }

        string cleanAlias = alias?.Trim() ?? "";
        if (cleanAlias.Length == 0)
        {
            await RemoveAsync(clusterId, ct).ConfigureAwait(false);
            return;
        }

        await EnsureLoadedAsync(ct).ConfigureAwait(false);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entry = new ClusterAliasEntry(clusterId, cleanAlias, description?.Trim(), DateTime.UtcNow);
            _cache[clusterId] = entry;

            await SaveToFileAsync(ct).ConfigureAwait(false);
            _logger.LogInformation("Установлен алиас кластера {ClusterId}: \"{Alias}\"", clusterId, cleanAlias);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(Guid clusterId, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cache.TryRemove(clusterId, out _))
            {
                await SaveToFileAsync(ct).ConfigureAwait(false);
                _logger.LogInformation("Удален алиас кластера {ClusterId}", clusterId);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveToFileAsync(CancellationToken ct)
    {
        var doc = new ClusterAliasesDocument();
        foreach (var (id, entry) in _cache)
        {
            doc.Aliases[id.ToString("D")] = entry;
        }

        await JsonFile.WriteAsync(_paths.ClusterAliasesFile, doc, ct).ConfigureAwait(false);
    }
}
