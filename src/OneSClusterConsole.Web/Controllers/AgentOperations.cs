using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;

namespace OneSClusterConsole.Web.Controllers;

public sealed record RestartRequest(string Username, string Password, string Name, bool ClearCache);

public partial class ClustersController
{
    private async Task<ConsoleUser?> ConfirmAsync(string username, string password, CancellationToken ct)
    {
        var current = CurrentUser;
        if (!string.Equals(username?.Trim(), current.Name, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(password))
            return null;
        var auth = HttpContext.RequestServices.GetRequiredService<IActiveDirectoryAuthService>();
        var fresh = await auth.AuthenticateAsync(current.Name, password, ct);
        if (fresh is null || fresh.Role < ConsoleRole.Viewer ||
            !string.Equals(fresh.Username, current.Name, StringComparison.OrdinalIgnoreCase)) return null;
        return new ConsoleUser(current.Sid, current.Name, fresh.Role, fresh.IsSuperAdmin, fresh.Scopes);
    }

    [HttpGet("servers/{serverKey}/agents")]
    public async Task<IActionResult> Agents(string serverKey, [FromServices] IServerRegistry registry,
        [FromServices] IWindowsServiceManager manager, CancellationToken ct)
    {
        var server = await registry.FindAsync(serverKey, ct);
        if (server is null || CurrentUser.ServerRoleFor(server) < ConsoleRole.Viewer) return Forbid();
        var services = await manager.GetServicesAsync(server.Host, ct);
        return Ok(services.Where(s => s.Kind == OneSServiceKind.Agent && s.State == "Running")
            .Select(s => new { s.Name, s.Port }));
    }

    [HttpPost("servers/{serverKey}/agents")]
    public async Task<IActionResult> Restart(string serverKey, [FromBody] RestartRequest request,
        [FromServices] IServerRegistry registry, [FromServices] IWindowsServiceManager manager,
        [FromServices] IAuditLog audit, CancellationToken ct)
    {
        var server = await registry.FindAsync(serverKey, ct);
        if (server is null || CurrentUser.ServerRoleFor(server) < ConsoleRole.Viewer) return Forbid();
        var user = await ConfirmAsync(request.Username, request.Password, ct);
        if (user is null) return BadRequest(new { message = "Проверьте учётную запись и пароль текущего пользователя." });
        if (user.ServerRoleFor(server) < ConsoleRole.Viewer) return Forbid();
        var service = (await manager.GetServicesAsync(server.Host, ct))
            .SingleOrDefault(s => s.Kind == OneSServiceKind.Agent && s.Name == request.Name && s.State == "Running");
        if (service is null) return BadRequest(new { message = "Работающий агент не найден." });
        var success = false;
        try
        {
            await WindowsServiceManager.RestartAgentAsync(service, request.ClearCache);
            success = true;
            return NoContent();
        }
        finally
        {
            await audit.WriteAsync(user, request.ClearCache ? "agent-restart-clear-cache" : "agent-restart", server.Key, service.Name, success);
        }
    }
}
