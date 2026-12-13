using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Web.Controllers;

/// <summary>Автообнаружение серверов RAS по списку хостов из appsettings.json.</summary>
[ApiController]
[Route("api/discovery")]
[Authorize(Policy = ConsolePolicies.SuperAdmin)]
public class DiscoveryController(IClusterDiscoveryService discovery, IOptions<ConsoleConfig> options, IAuditLog audit) : ControllerBase
{
    [HttpGet]
    public ActionResult<object> Get()
    {
        var config = options.Value.Discovery;
        return Ok(new
        {
            config.Enabled,
            config.IntervalMinutes,
            Hosts = config.Servers.Count,
            discovery.IsRunning,
            Report = discovery.LastReport,
        });
    }

    [HttpPost("run")]
    public async Task<ActionResult<DiscoveryReport>> Run(CancellationToken ct)
    {
        if (options.Value.Discovery.Servers.Count == 0)
        {
            return BadRequest(new { message = "Список хостов пуст: заполните Console:Discovery:Servers в appsettings.json." });
        }
        // «Уже выполняется» — DiscoveryAlreadyRunningException, фильтр отвечает 409.
        var report = await discovery.RunAsync(ct);
        await audit.WriteAsync(HttpContext.GetConsoleUser(), "discovery-run", "Console:Discovery",
            $"хостов {report.Hosts.Count}, добавлено {report.Added}, обновлено {report.Updated}", cancellationToken: ct);
        return Ok(report);
    }
}
