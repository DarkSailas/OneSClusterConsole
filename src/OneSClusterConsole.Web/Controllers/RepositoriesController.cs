using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Web.Controllers;

/// <summary>Адреса всех опубликованных хранилищ конфигураций 1С (TCP и HTTPS) из 1C_RepoHttp.</summary>
[ApiController]
[Route("api/repositories")]
public class RepositoriesController(IRepositoryService repositoryService) : ControllerBase
{
    [HttpGet]
    public ActionResult<RepositoryReport> Get() => HttpContext.GetConsoleUser().CanViewRepositories ? Ok(repositoryService.Current) : Forbid();

    /// <summary>Внеочередное перечитывание CSV-файлов с адресами хранилищ.</summary>
    [HttpPost("refresh")]
    public async Task<ActionResult<RepositoryReport>> Refresh(CancellationToken ct)
    {
        if (!HttpContext.GetConsoleUser().CanViewRepositories) return Forbid();

        var result = await repositoryService.RefreshAsync(ct);
        return Ok(result);
    }
}
