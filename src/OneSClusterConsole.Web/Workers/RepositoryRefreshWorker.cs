using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Web.Workers;

public sealed class RepositoryRefreshWorker(
    IRepositoryService repositories,
    IOptions<ConsoleConfig> options,
    ILogger<RepositoryRefreshWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = options.Value.Repositories;
        if (!config.Enabled) return;

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Clamp(config.RefreshIntervalMinutes, 1, 1440)));
        do
        {
            try
            {
                await repositories.RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Ошибка обновления выгрузки хранилищ");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
