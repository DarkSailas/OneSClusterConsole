using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Web.Controllers;

/// <summary>Состояние серверов ключей защиты (только чтение, роль наблюдателя по умолчанию).</summary>
[ApiController]
[Route("api/licenses")]
public class LicensesController(ILicenseMonitor monitor) : ControllerBase
{
    [HttpGet]
    public ActionResult<LicenseReport> Get() => HttpContext.GetConsoleUser().CanViewLicenses ? Ok(monitor.Current) : Forbid();

    /// <summary>Внеочередной опрос; если опрос уже идёт — ответ после его завершения.</summary>
    [HttpPost("refresh")]
    public async Task<ActionResult<LicenseReport>> Refresh(CancellationToken ct)
    {
        if (!HttpContext.GetConsoleUser().CanViewLicenses) return Forbid();

        if (!monitor.Current.Enabled)
        {
            return BadRequest(new { message = "Мониторинг выключен или список пуст: заполните Console:Licenses:Servers в appsettings.json." });
        }
        return Ok(await monitor.RefreshAsync(ct));
    }
}
