using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Core.Services;

/// <summary>RAS-клиент пула и признаки уже применённых к нему сохранённых учётных данных.</summary>
public sealed class PooledRasClient(RasClient client)
{
    private long _lastUsedTicks = Environment.TickCount64;

    public RasClient Client { get; } = client;

    /// <summary>Кластеры, для которых сохранённые учётные данные уже переданы в это соединение.</summary>
    internal ConcurrentDictionary<Guid, byte> CredentialsApplied { get; } = new();

    /// <summary>Шлюз применения сохранённых учётных данных: параллельные запросы ждут, пока они применятся.</summary>
    internal SemaphoreSlim ApplyGate(Guid clusterId) => _applyGates.GetOrAdd(clusterId, _ => new SemaphoreSlim(1, 1));

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _applyGates = new();

    internal bool AgentCredentialsApplied { get; set; }

    internal long LastUsedTicks => Interlocked.Read(ref _lastUsedTicks);

    internal void Touch() => Interlocked.Exchange(ref _lastUsedTicks, Environment.TickCount64);
}

/// <summary>
/// Отдельное соединение с RAS на пару (пользователь, сервер): аутентификация в кластере и ИБ живёт
/// в контексте соединения, общее соединение раздало бы права одного пользователя другим.
/// </summary>
public sealed class RasClientPool(IOptions<ConsoleConfig> options, ILoggerFactory loggerFactory) : IRasClientPool
{
    private readonly ConcurrentDictionary<(string Sid, string ServerKey), Lazy<PooledRasClient>> _clients = new();
    private readonly RasConfig _config = options.Value.Ras;
    private readonly ILogger _rasLogger = loggerFactory.CreateLogger<RasConnection>();

    public PooledRasClient Get(ConsoleUser user, RasServerEntry server)
    {
        var entry = _clients.GetOrAdd((user.Sid, server.Key), _ => new Lazy<PooledRasClient>(() => new PooledRasClient(
            new RasClient(server.Host, server.Port, new RasConnectionOptions
            {
                ConnectTimeout = TimeSpan.FromSeconds(Math.Max(1, _config.ConnectTimeoutSeconds)),
                RequestTimeout = TimeSpan.FromSeconds(Math.Max(1, _config.RequestTimeoutSeconds)),
            }, _rasLogger))));

        var pooled = entry.Value;
        pooled.Touch();
        return pooled;
    }

    public async Task InvalidateAsync(ConsoleUser user, string serverKey)
    {
        if (_clients.TryRemove((user.Sid, serverKey), out var entry) && entry.IsValueCreated)
        {
            await entry.Value.Client.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async Task<int> CloseIdleAsync(TimeSpan idleTimeout)
    {
        long threshold = Environment.TickCount64 - (long)idleTimeout.TotalMilliseconds;
        int closed = 0;
        foreach (var (key, entry) in _clients)
        {
            if (entry.IsValueCreated && entry.Value.LastUsedTicks < threshold
                && _clients.TryRemove(new KeyValuePair<(string, string), Lazy<PooledRasClient>>(key, entry)))
            {
                await entry.Value.Client.DisposeAsync().ConfigureAwait(false);
                closed++;
            }
        }
        return closed;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var key in _clients.Keys)
        {
            if (_clients.TryRemove(key, out var entry) && entry.IsValueCreated)
            {
                await entry.Value.Client.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
