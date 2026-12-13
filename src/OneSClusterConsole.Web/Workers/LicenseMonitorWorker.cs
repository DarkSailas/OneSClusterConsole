using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Web.Workers;

/// <summary>Опрос серверов ключей: сразу после запуска и далее каждые Console:Licenses:IntervalMinutes.</summary>
public sealed class LicenseMonitorWorker(ILicenseMonitor monitor, IOptions<ConsoleConfig> options, ILogger<LicenseMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = options.Value.Licenses;
        if (!config.Enabled || config.Servers.Count == 0)
        {
            logger.LogInformation("Мониторинг серверов ключей выключен или список Console:Licenses:Servers пуст");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, config.IntervalMinutes)));
        try
        {
            do
            {
                try
                {
                    await monitor.RefreshAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Ошибка опроса серверов ключей");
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
