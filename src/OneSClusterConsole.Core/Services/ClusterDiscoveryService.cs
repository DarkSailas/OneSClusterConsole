using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Core.Services;

/// <summary>
/// Находит серверы RAS на хостах из Console:Discovery: службы ras.exe через WMI (от учётной записи службы консоли),
/// при недоступном WMI — порты из ProbeRasPorts, на которых отвечает RAS. Найденное добавляется в реестр серверов.
/// </summary>
public sealed class ClusterDiscoveryService(
    IWindowsServiceManager windowsServices,
    IServerRegistry registry,
    IOptions<ConsoleConfig> options,
    ILogger<ClusterDiscoveryService> logger) : IClusterDiscoveryService
{
    private readonly DiscoveryConfig _config = options.Value.Discovery;
    private readonly SemaphoreSlim _running = new(1, 1);
    private volatile DiscoveryReport? _lastReport;

    /// <summary>Проверка «на порту отвечает RAS»; в тестах подменяется.</summary>
    internal Func<string, int, CancellationToken, Task<bool>>? PortProbe { get; set; }

    public bool IsRunning => _running.CurrentCount == 0;

    public DiscoveryReport? LastReport => _lastReport;

    public async Task<DiscoveryReport> RunAsync(CancellationToken ct = default)
    {
        if (!await _running.WaitAsync(0, ct).ConfigureAwait(false))
        {
            throw new DiscoveryAlreadyRunningException();
        }
        try
        {
            var started = DateTime.UtcNow;
            var hosts = _config.Servers
                .Where(h => !string.IsNullOrWhiteSpace(h.Host))
                .DistinctBy(h => h.Host.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToList();

            var results = new ConcurrentBag<DiscoveryHostResult>();
            await Parallel.ForEachAsync(hosts, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _config.MaxParallelHosts), CancellationToken = ct },
                async (host, token) => results.Add(await DiscoverHostAsync(host.Host.Trim(), host.Environment.Trim(), token).ConfigureAwait(false)))
                .ConfigureAwait(false);

            var ordered = results.OrderBy(r => r.Environment, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Host, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var found = ordered.SelectMany(r => r.RasPorts.Select(port => new RasServerEntry { Host = r.Host, Port = port, Group = r.Environment })).ToList();
            int added = 0, updated = 0;
            string? error = null;
            try
            {
                (added, updated) = await registry.MergeDiscoveredAsync(found, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Хосты уже опрошены: отчёт сохраняем, а сбой записи реестра показываем в нём.
                logger.LogError(ex, "Обнаружение серверов: не удалось записать реестр серверов");
                error = $"Не удалось записать реестр серверов: {ex.Message}";
            }

            var report = new DiscoveryReport(started, DateTime.UtcNow, added, updated, ordered, error);
            _lastReport = report;
            logger.LogInformation("Обнаружение серверов: хостов {Hosts}, RAS найдено {Found}, добавлено {Added}, обновлено {Updated}, с ошибками {Errors}",
                ordered.Count, found.Count, added, updated, ordered.Count(r => r.Status == DiscoveryHostStatus.Error));
            return report;
        }
        finally
        {
            _running.Release();
        }
    }

    internal async Task<DiscoveryHostResult> DiscoverHostAsync(string host, string environment, CancellationToken ct)
    {
        IReadOnlyList<OneSWindowsService> services;
        try
        {
            // WaitAsync: синхронный WMI-вызов не прерывается токеном, но ждать его при остановке не нужно.
            services = await windowsServices.GetServicesAsync(host, ct).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("WMI на {Host} недоступен ({Message}), проверяю порты RAS по TCP", host, ex.Message);
            return await ProbeHostAsync(host, environment, ex.Message, ct).ConfigureAwait(false);
        }

        var allRas = services.Where(s => s.Kind == OneSServiceKind.Ras && s.Port is > 0).ToList();
        // Отключённая служба RAS — намеренно выведена из работы, в реестр её не добавляем.
        var disabled = allRas.Where(IsDisabled).ToList();
        var ras = allRas.Except(disabled).ToList();
        var agents = services.Where(s => s.Kind == OneSServiceKind.Agent && s.Port is > 0).Select(s => s.Port!.Value).Distinct().Order().ToList();
        var rasPorts = ras.Select(s => s.Port!.Value).Distinct().Order().ToList();

        var notes = new List<string>();
        var status = DiscoveryHostStatus.Ok;
        foreach (var off in disabled)
        {
            notes.Add($"служба RAS {off.Name} (порт {off.Port}) отключена");
            status = DiscoveryHostStatus.Warning;
        }
        foreach (var stopped in ras.Where(s => !string.Equals(s.State, "Running", StringComparison.OrdinalIgnoreCase)))
        {
            notes.Add($"служба RAS {stopped.Name} (порт {stopped.Port}) в состоянии {stopped.State}");
            status = DiscoveryHostStatus.Warning;
        }
        // Агент без RAS: кластер есть, но консоль к нему не подключится, пока не запущен ras.exe.
        var agentsWithoutRas = agents.Where(port => !allRas.Any(r => AgentPortOf(r) == port)).ToList();
        if (agentsWithoutRas.Count > 0)
        {
            notes.Add($"агент без службы RAS: порт {string.Join(", ", agentsWithoutRas)}");
            status = DiscoveryHostStatus.Warning;
        }
        if (rasPorts.Count == 0)
        {
            if (allRas.Count == 0)
            {
                notes.Insert(0, agents.Count == 0 ? "службы 1С не найдены" : "службы RAS не найдены");
            }
            status = agents.Count == 0 || disabled.Count > 0 ? DiscoveryHostStatus.Warning : status;
        }

        string message = rasPorts.Count > 0
            ? $"RAS: {string.Join(", ", rasPorts)}" + (notes.Count > 0 ? "; " + string.Join("; ", notes) : "")
            : string.Join("; ", notes);
        return new DiscoveryHostResult(host, environment, "WMI", rasPorts, agents, status, message);
    }

    private async Task<DiscoveryHostResult> ProbeHostAsync(string host, string environment, string wmiError, CancellationToken ct)
    {
        var ports = _config.ProbeRasPorts.Where(p => p is > 0 and <= 65535).Distinct().ToList();
        var checks = ports.Select(async port => (port, open: await (PortProbe ?? IsRasRespondingAsync)(host, port, ct).ConfigureAwait(false)));
        var open = (await Task.WhenAll(checks).ConfigureAwait(false)).Where(c => c.open).Select(c => c.port).Order().ToList();

        return open.Count > 0
            ? new DiscoveryHostResult(host, environment, "TCP", open, [], DiscoveryHostStatus.Warning,
                $"WMI недоступен ({wmiError}); RAS отвечает на портах: {string.Join(", ", open)}")
            : new DiscoveryHostResult(host, environment, "", [], [], DiscoveryHostStatus.Error,
                $"WMI недоступен ({wmiError}); RAS не отвечает на портах {string.Join(", ", ports)}");
    }

    /// <summary>Порт агента, к которому подключается RAS (из «host:port» командной строки).</summary>
    private static int? AgentPortOf(OneSWindowsService ras)
    {
        int colon = ras.AgentAddress.LastIndexOf(':');
        return colon >= 0 && int.TryParse(ras.AgentAddress.AsSpan(colon + 1), out int port) ? port : null;
    }

    private static bool IsDisabled(OneSWindowsService service) =>
        string.Equals(service.StartMode, "Disabled", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// На порту именно RAS: открытого TCP-порта мало, поэтому запрашивается версия агента
    /// (не требует аутентификации). Любой сбой, кроме отмены прохода, означает «нет».
    /// </summary>
    private async Task<bool> IsRasRespondingAsync(string host, int port, CancellationToken ct)
    {
        var connectTimeout = TimeSpan.FromMilliseconds(Math.Max(100, _config.ProbeTimeoutMilliseconds));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(connectTimeout + TimeSpan.FromSeconds(5));
        try
        {
            await using var client = new RasClient(host, port, new RasConnectionOptions { ConnectTimeout = connectTimeout, RequestTimeout = TimeSpan.FromSeconds(5) });
            await client.GetAgentVersionAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug("RAS на {Host}:{Port} не отвечает: {Message}", host, port, ex.Message);
            return false;
        }
    }
}
