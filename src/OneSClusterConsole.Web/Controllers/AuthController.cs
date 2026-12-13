using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Web.Controllers;

public sealed record LoginRequest(string Username, string Password);
public sealed record VerifyPasswordRequest(string Password);

[ApiController]
[Route("api/auth")]
public class AuthController(
    IActiveDirectoryAuthService authService,
    IAuditLog auditLog,
    ILogger<AuthController> logger) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Укажите имя пользователя и пароль" });
        }

        var authUser = await authService.AuthenticateAsync(request.Username, request.Password, ct);
        if (authUser is null)
        {
            logger.LogWarning("Неудачная попытка входа: неверные учетные данные AD для {User}", request.Username);
            return Unauthorized(new { message = "Неверное имя пользователя или пароль домена" });
        }

        if (authUser.Role == ConsoleRole.None)
        {
            logger.LogWarning("Отказ во входе {User}: учетная запись не состоит в разрешенных группах доступа", request.Username);
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Доступ запрещен: учетная запись не входит в разрешенные группы доступа 1C: Cluster Console (нужна группа onesclusterconsole_admin или группа из правил доступа)"
            });
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, authUser.Username),
            new("DisplayName", authUser.DisplayName),
            new(ConsoleRoleClaimsTransformation.RoleClaim, authUser.Role.ToString()),
            new(ConsoleRoleClaimsTransformation.RulesClaim, string.Join(',', authUser.RuleIndexes)),
            new(ConsoleRoleClaimsTransformation.RulesRevisionClaim, authUser.RulesRevision?.ToString("D") ?? ""),
        };

        for (var r = ConsoleRole.Viewer; r <= authUser.Role; r++)
        {
            claims.Add(new Claim(ClaimTypes.Role, ConsoleRoleClaimsTransformation.RolePrefix + r));
        }

        if (authUser.IsSuperAdmin)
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

        var consoleUser = new ConsoleUser(
            authUser.Username,
            authUser.Username,
            authUser.Role,
            authUser.IsSuperAdmin,
            authUser.Scopes);

        await auditLog.WriteAsync(consoleUser, "auth-login", authUser.Username, $"Вход пользователя ({authUser.Role})", cancellationToken: ct);

        return Ok(new
        {
            name = authUser.Username,
            displayName = authUser.DisplayName,
            role = authUser.Role.ToString(),
            isSuperAdmin = authUser.IsSuperAdmin,
            canViewLicenses = consoleUser.CanViewLicenses,
            canViewRepositories = consoleUser.CanViewRepositories,
            isAuthenticated = true
        });
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        string username = User.Identity?.Name ?? "Anonymous";
        if (User.Identity?.IsAuthenticated == true)
        {
            try
            {
                var consoleUser = HttpContext.GetConsoleUser();
                await auditLog.WriteAsync(consoleUser, "auth-logout", username, "Завершение сеанса", cancellationToken: ct);
            }
            catch
            {
                // Ignore audit write failure on logout
            }
        }
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok(new { message = "Сессия завершена" });
    }

    [HttpGet("me")]
    [AllowAnonymous]
    public async Task<ActionResult<object>> Me()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            try
            {
                var negotiateResult = await HttpContext.AuthenticateAsync(NegotiateDefaults.AuthenticationScheme);
                if (negotiateResult.Succeeded && negotiateResult.Principal is { Identity: WindowsIdentity windows } && windows.IsAuthenticated)
                {
                    var resolver = HttpContext.RequestServices.GetRequiredService<AccessResolver>();
                    var rules = HttpContext.RequestServices.GetRequiredService<IAccessRuleStore>().GetCurrentRules();
                    var grant = resolver.Resolve(windows, rules);
                    if (grant.MaxRole > ConsoleRole.None)
                    {
                        var claims = new List<Claim>
                        {
                            new(ClaimTypes.Name, windows.Name),
                            new("DisplayName", windows.Name.Contains('\\') ? windows.Name.Split('\\')[1] : windows.Name),
                            new(ConsoleRoleClaimsTransformation.RoleClaim, grant.MaxRole.ToString()),
                            new(ConsoleRoleClaimsTransformation.RulesClaim, string.Join(',', grant.RuleIndexes)),
                            new(ConsoleRoleClaimsTransformation.RulesRevisionClaim, grant.RulesRevision?.ToString("D") ?? ""),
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

                        var scopes = resolver.ScopesFor(grant.RuleIndexes, rules);
                        var ssoUser = new ConsoleUser(windows.User?.Value ?? windows.Name, windows.Name, grant.MaxRole, grant.IsSuperAdmin, scopes);
                        string shortName = windows.Name.Contains('\\') ? windows.Name.Split('\\')[1] : windows.Name;
                        return Ok(new
                        {
                            name = windows.Name,
                            displayName = shortName,
                            role = grant.MaxRole.ToString(),
                            isSuperAdmin = grant.IsSuperAdmin,
                            canViewLicenses = ssoUser.CanViewLicenses,
                            canViewRepositories = ssoUser.CanViewRepositories,
                            isAuthenticated = true
                        });
                    }
                }
            }
            catch
            {
                // Negotiate unavailable
            }

            return Ok(new
            {
                name = "",
                displayName = "",
                role = "None",
                isSuperAdmin = false,
                isAuthenticated = false
            });
        }

        var user = HttpContext.GetConsoleUser();
        string displayName = User.FindFirst("DisplayName")?.Value ?? user.Name;

        return Ok(new
        {
            name = user.Name,
            displayName,
            role = user.Role.ToString(),
            isSuperAdmin = user.IsSuperAdmin,
            canViewLicenses = user.CanViewLicenses,
            canViewRepositories = user.CanViewRepositories,
            isAuthenticated = true
        });
    }

    [HttpPost("verify-password")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<IActionResult> VerifyPassword([FromBody] VerifyPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { ok = false, message = "Укажите пароль вашей учетной записи для подтверждения" });
        }

        var consoleUser = HttpContext.GetConsoleUser();
        if (!consoleUser.IsSuperAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { ok = false, message = "Операция разрешена только администраторам сервиса (SuperAdmin)" });
        }

        string username = User.Identity?.Name ?? consoleUser.Name;
        if (string.IsNullOrWhiteSpace(username) || username.Equals("anonymous", StringComparison.OrdinalIgnoreCase))
        {
            return Unauthorized(new { ok = false, message = "Пользователь не авторизован" });
        }

        var authUser = await authService.AuthenticateAsync(username, request.Password, ct);
        if (authUser is null)
        {
            logger.LogWarning("Неудачная попытка подтверждения пароля администратора {User}", username);
            return Unauthorized(new { ok = false, message = "Неверный пароль учетной записи. Действие отменено." });
        }

        if (!authUser.IsSuperAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { ok = false, message = "Учетная запись не состоит в группе администраторов" });
        }

        await auditLog.WriteAsync(consoleUser, "password-verification", username, "Успешное подтверждение пароля администратора", cancellationToken: ct);
        return Ok(new { ok = true });
    }
}
