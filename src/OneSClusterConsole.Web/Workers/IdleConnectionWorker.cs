using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Web.Workers;

/// <summary>Закрывает RAS-соединения пользователей, которые давно не обращались к серверу.</summary>
public sealed class IdleConnectionWorker(IRasClientPool pool, IOptions<ConsoleConfig> options, ILogger<IdleConnectionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idle = TimeSpan.FromMinutes(Math.Max(1, options.Value.Ras.IdleConnectionMinutes));
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    int closed = await pool.CloseIdleAsync(idle);
                    if (closed > 0)
                    {
                        logger.LogDebug("Закрыто простаивающих RAS-соединений: {Count}", closed);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Ошибка при закрытии простаивающих RAS-соединений");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Остановка службы.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await pool.DisposeAsync();
    }
}
