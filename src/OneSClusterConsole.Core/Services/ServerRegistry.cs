using Microsoft.Extensions.Logging;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>Реестр серверов администрирования в data/servers.json.</summary>
public sealed class ServerRegistry(DataPaths paths, ILogger<ServerRegistry> logger) : IServerRegistry
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<RasServerEntry>? _cache;
    private HashSet<string>? _excluded;

    public async Task<IReadOnlyList<RasServerEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return [.. await LoadLockedAsync(cancellationToken).ConfigureAwait(false)];
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<RasServerEntry?> FindAsync(string key, CancellationToken cancellationToken = default)
    {
        var all = await GetAllAsync(cancellationToken).ConfigureAwait(false);
        return all.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<RasServerEntry> SaveAsync(RasServerEntry entry, string? originalKey = null, CancellationToken cancellationToken = default)
    {
        var normalized = Normalize(entry);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var list = await LoadLockedAsync(cancellationToken).ConfigureAwait(false);
            string replaceKey = originalKey ?? normalized.Key;

            if (!string.Equals(replaceKey, normalized.Key, StringComparison.OrdinalIgnoreCase)
                && list.Any(s => string.Equals(s.Key, normalized.Key, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Сервер {normalized.Key} уже зарегистрирован.");
            }

            int index = list.FindIndex(s => string.Equals(s.Key, replaceKey, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                list[index] = normalized;
            }
            else
            {
                list.Add(normalized);
            }

            await SaveLockedAsync(list, cancellationToken).ConfigureAwait(false);
            // Добавленный вручную сервер снова участвует в автообнаружении.
            var excluded = await LoadExcludedLockedAsync(cancellationToken).ConfigureAwait(false);
            if (excluded.Remove(normalized.Key))
            {
                await SaveExcludedLockedAsync(excluded, cancellationToken).ConfigureAwait(false);
            }
            return normalized;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var list = await LoadLockedAsync(cancellationToken).ConfigureAwait(false);
            var removed = list.Where(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (removed.Count == 0)
            {
                return false;
            }
            list.RemoveAll(removed.Contains);
            // Сначала исключение, потом реестр: если запись реестра не удалась, лишнее исключение безвредно.
            if (removed.Any(s => s.Discovered))
            {
                var excluded = await LoadExcludedLockedAsync(cancellationToken).ConfigureAwait(false);
                if (excluded.Add(removed[0].Key))
                {
                    await SaveExcludedLockedAsync(excluded, cancellationToken).ConfigureAwait(false);
                }
            }
            await SaveLockedAsync(list, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<(int Added, int Updated)> MergeDiscoveredAsync(IReadOnlyList<RasServerEntry> found, CancellationToken cancellationToken = default)
    {
        var normalized = new List<RasServerEntry>();
        foreach (var entry in found)
        {
            try
            {
                normalized.Add(Normalize(entry with { Discovered = true }));
            }
            catch (ArgumentException ex)
            {
                logger.LogWarning("Обнаруженный сервер {Host}:{Port} пропущен: {Message}", entry.Host, entry.Port, ex.Message);
            }
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var list = await LoadLockedAsync(cancellationToken).ConfigureAwait(false);
            var excluded = await LoadExcludedLockedAsync(cancellationToken).ConfigureAwait(false);
            int added = 0, updated = 0;
            foreach (var entry in normalized.Where(e => !excluded.Contains(e.Key)))
            {
                int index = list.FindIndex(s => string.Equals(s.Key, entry.Key, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                {
                    list.Add(entry);
                    added++;
                }
                else if (string.IsNullOrEmpty(list[index].Group) && !string.IsNullOrEmpty(entry.Group))
                {
                    list[index] = list[index] with { Group = entry.Group };
                    updated++;
                }
            }

            if (added + updated > 0)
            {
                await SaveLockedAsync(list, cancellationToken).ConfigureAwait(false);
            }
            return (added, updated);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static RasServerEntry Normalize(RasServerEntry entry)
    {
        string host = entry.Host.Trim();
        if (string.IsNullOrWhiteSpace(host) || host.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("Не указан или некорректен адрес сервера RAS.");
        }
        if (entry.Port is < 1 or > 65535)
        {
            throw new ArgumentException($"Некорректный порт RAS: {entry.Port}.");
        }
        return entry with
        {
            Host = host,
            Description = entry.Description.Trim(),
            Group = entry.Group.Trim(),
        };
    }

    private async Task<List<RasServerEntry>> LoadLockedAsync(CancellationToken cancellationToken)
    {
        // Возвращаем копию: изменения попадают в кэш только после успешной записи файла.
        _cache ??= await JsonFile.ReadAsync<List<RasServerEntry>>(paths.ServersFile, cancellationToken).ConfigureAwait(false) ?? [];
        return [.. _cache];
    }

    private async Task<HashSet<string>> LoadExcludedLockedAsync(CancellationToken cancellationToken)
    {
        _excluded ??= new HashSet<string>(
            await JsonFile.ReadAsync<List<string>>(paths.DiscoveryExcludedFile, cancellationToken).ConfigureAwait(false) ?? [],
            StringComparer.OrdinalIgnoreCase);
        return new HashSet<string>(_excluded, StringComparer.OrdinalIgnoreCase);
    }

    private async Task SaveExcludedLockedAsync(HashSet<string> excluded, CancellationToken cancellationToken)
    {
        await JsonFile.WriteAsync(paths.DiscoveryExcludedFile, excluded.Order(StringComparer.OrdinalIgnoreCase).ToList(), cancellationToken).ConfigureAwait(false);
        _excluded = excluded;
    }

    private async Task SaveLockedAsync(List<RasServerEntry> list, CancellationToken cancellationToken)
    {
        await JsonFile.WriteAsync(paths.ServersFile, list, cancellationToken).ConfigureAwait(false);
        _cache = list;
    }
}
