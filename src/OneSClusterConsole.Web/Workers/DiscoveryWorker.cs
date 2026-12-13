using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Web.Workers;

/// <summary>Автообнаружение серверов RAS: сразу после запуска и далее каждые Console:Discovery:IntervalMinutes.</summary>
public sealed class DiscoveryWorker(IClusterDiscoveryService discovery, IOptions<ConsoleConfig> options, ILogger<DiscoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = options.Value.Discovery;
        if (!config.Enabled || config.Servers.Count == 0)
        {
            logger.LogInformation("Автообнаружение серверов выключено или список Console:Discovery:Servers пуст");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(5, config.IntervalMinutes)));
        try
        {
            do
            {
                try
                {
                    await discovery.RunAsync(stoppingToken);
                }
                catch (DiscoveryAlreadyRunningException)
                {
                    logger.LogDebug("Автообнаружение пропущено: уже идёт запуск из интерфейса");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Ошибка автообнаружения серверов");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Остановка службы.
        }
    }
}
