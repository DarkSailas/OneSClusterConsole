using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Web.Controllers;

public sealed record SetClusterAliasRequest(string Alias, string? Description = null);

[ApiController]
[Route("api/cluster-aliases")]
public sealed class ClusterAliasesController(
    IClusterAliasService aliasService,
    IAuditLog auditLog) : ControllerBase
{
    private const int MaxAliasLength = 100;
    private const int MaxDescriptionLength = 500;

    private ConsoleUser CurrentUser => HttpContext.GetConsoleUser();

    // Алиасы участвуют в правилах доступа, поэтому читает и меняет их только администратор консоли;
    // остальные видят алиас своих кластеров в дереве.
    [HttpGet]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<ActionResult<IReadOnlyDictionary<Guid, ClusterAliasEntry>>> GetAll(CancellationToken ct)
    {
        var aliases = await aliasService.GetAllAsync(ct);
        return Ok(aliases);
    }

    [HttpGet("{clusterId:guid}")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<ActionResult<ClusterAliasEntry>> Get(Guid clusterId, CancellationToken ct)
    {
        var entry = await aliasService.GetAsync(clusterId, ct);
        if (entry is null)
        {
            return NotFound();
        }
        return Ok(entry);
    }

    [HttpPut("{clusterId:guid}")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<IActionResult> Set(Guid clusterId, [FromBody] SetClusterAliasRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Alias))
        {
            return BadRequest(new { message = "Имя (алиас) кластера не может быть пустым." });
        }
        if (request.Alias.Trim().Length > MaxAliasLength)
        {
            return BadRequest(new { message = $"Имя (алиас) кластера длиннее {MaxAliasLength} символов." });
        }
        if (request.Description is { Length: > MaxDescriptionLength })
        {
            return BadRequest(new { message = $"Описание кластера длиннее {MaxDescriptionLength} символов." });
        }

        await aliasService.SetAsync(clusterId, request.Alias.Trim(), request.Description?.Trim(), ct);
        await auditLog.WriteAsync(CurrentUser, "cluster-alias-set", clusterId.ToString("D"),
            $"Установлен алиас кластера: \"{request.Alias.Trim()}\"", cancellationToken: ct);

        return NoContent();
    }

    [HttpDelete("{clusterId:guid}")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<IActionResult> Remove(Guid clusterId, CancellationToken ct)
    {
        await aliasService.RemoveAsync(clusterId, ct);
        await auditLog.WriteAsync(CurrentUser, "cluster-alias-remove", clusterId.ToString("D"),
            "Удален алиас кластера", cancellationToken: ct);

        return NoContent();
    }
}
