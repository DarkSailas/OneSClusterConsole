using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;

namespace OneSClusterConsole.Web.Controllers;

/// <summary>Текущий пользователь и его роль.</summary>
[ApiController]
[Route("api/me")]
public class MeController : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<object>> Get()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            try
            {
                var negotiateResult = await HttpContext.AuthenticateAsync(NegotiateDefaults.AuthenticationScheme);
                if (negotiateResult.Succeeded && negotiateResult.Principal is { Identity: WindowsIdentity windows } && windows.IsAuthenticated)
                {
                    var resolver = HttpContext.RequestServices.GetRequiredService<AccessResolver>();
                    var grant = resolver.Resolve(windows);
                    if (grant.MaxRole > ConsoleRole.None)
                    {
                        var claims = new List<Claim>
                        {
                            new(ClaimTypes.Name, windows.Name),
                            new("DisplayName", windows.Name.Contains('\\') ? windows.Name.Split('\\')[1] : windows.Name),
                            new(ConsoleRoleClaimsTransformation.RoleClaim, grant.MaxRole.ToString()),
                            new(ConsoleRoleClaimsTransformation.RulesClaim, string.Join(',', grant.RuleIndexes)),
                        };
                        for (var r = ConsoleRole.Viewer; r <= grant.MaxRole; r++)
                        {
                            claims.Add(new Claim(ClaimTypes.Role, ConsoleRoleClaimsTransformation.RolePrefix + r));
                        }
                        if (grant.IsSuperAdmin)
                        {
                            claims.Add(new Claim(ConsoleRoleClaimsTransformation.SuperAdminClaim, "1"));
                            claims.Add(new Claim(ClaimTypes.Role, ConsoleRoleClaimsTransformation.SuperAdminRole));
                        }
                        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                        var principal = new ClaimsPrincipal(identity);
                        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, new AuthenticationProperties
                        {
                            IsPersistent = true,
                            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(12)
                        });

                        string shortName = windows.Name.Contains('\\') ? windows.Name.Split('\\')[1] : windows.Name;
                        return Ok(new
                        {
                            name = windows.Name,
                            displayName = shortName,
                            role = grant.MaxRole.ToString(),
                            isSuperAdmin = grant.IsSuperAdmin,
                            isAuthenticated = true
                        });
                    }
                }
            }
            catch
            {
                // Negotiate unavailable or client anonymous
            }

            return Ok(new { name = "", displayName = "", role = "None", isSuperAdmin = false, isAuthenticated = false });
        }

        var user = HttpContext.GetConsoleUser();
        string displayName = User.FindFirst("DisplayName")?.Value ?? user.Name;
        return Ok(new { name = user.Name, displayName, role = user.Role.ToString(), isSuperAdmin = user.IsSuperAdmin, isAuthenticated = true });
    }
}

/// <summary>Версия и дата сборки для подвала интерфейса (без авторизации: секретов не содержит).</summary>
[ApiController]
[Route("api/about")]
[AllowAnonymous]
public class AboutController : ControllerBase
{
    private static readonly object About = BuildAbout();

    [HttpGet]
    public ActionResult<object> Get() => Ok(About);

    private static object BuildAbout()
    {
        var assembly = typeof(AboutController).Assembly;
        string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        int plus = version.IndexOf('+');
        if (plus > 0)
        {
            version = version[..plus]; // хвост "+<commit>" от SourceLink в бейдже не нужен
        }
        string? buildDate = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildDate")?.Value;
        return new { version, buildDate };
    }
}

/// <summary>Реестр серверов администрирования (RAS).</summary>
[ApiController]
[Route("api/registry")]
public class RegistryController(IServerRegistry registry, IClusterConsoleService console, IAuditLog audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RasServerEntry>>> GetAll(CancellationToken ct)
    {
        var user = HttpContext.GetConsoleUser();
        var all = await registry.GetAllAsync(ct);
        return Ok(all.Where(s => user.ServerRoleFor(s) >= ConsoleRole.Viewer).ToList());
    }

    [HttpPost]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<ActionResult<RasServerEntry>> Add([FromBody] RasServerEntry entry, CancellationToken ct)
    {
        if (await registry.FindAsync(entry.Key, ct) is not null)
        {
            return Conflict(new { message = $"Сервер {entry.Key} уже зарегистрирован." });
        }
        var saved = await registry.SaveAsync(entry, cancellationToken: ct);
        await audit.WriteAsync(HttpContext.GetConsoleUser(), "registry-add", saved.Key, saved.Description, cancellationToken: ct);
        return Ok(saved);
    }

    /// <summary>Проверка подключения к RAS из формы добавления, до сохранения.</summary>
    [HttpPost("test")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<ActionResult<ServerNode>> Test([FromBody] RasServerEntry entry, CancellationToken ct) =>
        Ok(await console.ProbeServerAsync(entry, ct));

    [HttpPut("{key}")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<ActionResult<RasServerEntry>> Update(string key, [FromBody] RasServerEntry entry, CancellationToken ct)
    {
        if (await registry.FindAsync(key, ct) is null)
        {
            return NotFound();
        }
        var saved = await registry.SaveAsync(entry, key, ct);
        await audit.WriteAsync(HttpContext.GetConsoleUser(), "registry-update", key, $"{saved.Key} {saved.Description}", cancellationToken: ct);
        return Ok(saved);
    }

    [HttpDelete("{key}")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<IActionResult> Remove(string key, CancellationToken ct)
    {
        if (!await registry.RemoveAsync(key, ct))
        {
            return NotFound();
        }
        await audit.WriteAsync(HttpContext.GetConsoleUser(), "registry-remove", key, cancellationToken: ct);
        return NoContent();
    }

}

/// <summary>Журнал действий пользователей.</summary>
[ApiController]
[Route("api/audit")]
[Authorize(Policy = ConsolePolicies.Viewer)]
public class AuditController(IAuditLog audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditEntry>>> Get([FromQuery] int limit = 500, CancellationToken ct = default) =>
        Ok((await audit.ReadRecentAsync(limit, ct)).Select(entry =>
            HttpContext.GetConsoleUser().IsSuperAdmin || (entry.Success && entry.Action is "cluster-update" or "auth-login" or "agent-restart")
                ? entry : entry with { Details = null }));

    [HttpPost("views/{view}")]
    public async Task<IActionResult> ViewOpened(string view)
    {
        if (view is not ("clusters" or "infobases" or "keys" or "repositories" or "registry" or "problems" or "audit"
            or "server" or "cluster" or "infobase")) return BadRequest();
        await audit.WriteAsync(HttpContext.GetConsoleUser(), "view", view);
        return NoContent();
    }
}
