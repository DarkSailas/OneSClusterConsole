using System.DirectoryServices;
using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Web.Controllers;

public sealed record DeveloperClusterChange(string UserSid, string ServerKey, Guid ClusterId, bool Enabled, string? Name);
public sealed record SaveDeveloperClustersRequest(Guid Revision, IReadOnlyList<DeveloperClusterChange> Changes);

public sealed record DirectoryAccessUser(string Sid, string Account, string DisplayName);

public sealed record ClusterMetadata(Guid Id, string Name, string? Alias, string ServerKey);

public sealed record AccessMetadataResponse(
    IReadOnlyList<string> ServerGroups,
    IReadOnlyList<RasServerEntry> Servers,
    IReadOnlyList<ClusterMetadata> Clusters);

[ApiController]
[Route("api/access-rules")]
[Authorize(Policy = ConsolePolicies.SuperAdmin)]
public sealed class AccessRulesController(
    IAccessRuleStore ruleStore,
    IServerRegistry registry,
    IClusterAliasService aliasService,
    IAuditLog auditLog,
    IOptionsMonitor<AccessConfig> accessOptions,
    ILogger<AccessRulesController> logger) : ControllerBase
{
    private ConsoleUser CurrentUser => HttpContext.GetConsoleUser();

    [HttpGet]
    public async Task<ActionResult<AccessRulesDocument>> Get(CancellationToken ct)
    {
        var doc = await ruleStore.GetRulesAsync(ct);
        return Ok(doc);
    }

    [HttpPut]
    public async Task<IActionResult> Save([FromBody] AccessRulesDocument doc, CancellationToken ct)
    {
        if (doc is null)
        {
            return BadRequest(new { message = "Некорректный документ правил доступа." });
        }

        foreach (var rule in doc.Rules)
        {
            if (rule.UserSid is null)
            {
                if (rule.InfobaseId.HasValue)
                    return BadRequest(new { message = "Доступ к отдельной базе назначается пользователю." });
                continue;
            }
            if (!IsAccountSid(rule.UserSid) || rule.Role is not (ConsoleRole.Viewer or ConsoleRole.Operator) || rule.Groups.Count > 0
                || rule.ServerGroups.Count > 0 || rule.Servers.Count != 1 || !IsRasAddress(rule.Servers[0])
                || rule.Clusters.Count != 1 || !Guid.TryParse(rule.Clusters[0], out var id) || id == Guid.Empty
                || rule.InfobaseId == Guid.Empty || rule.ViewLicenses || rule.ViewRepositories)
            {
                return BadRequest(new { message = "Персональное правило должно связывать SID пользователя с одним кластером или базой на указанном сервере." });
            }
        }

        const string PrimaryAdminGroup = "onesclusterconsole_admin";
        if (!doc.AdminGroups.Any(g => string.Equals(g.Trim(), PrimaryAdminGroup, StringComparison.OrdinalIgnoreCase)
            || g.EndsWith($"\\{PrimaryAdminGroup}", StringComparison.OrdinalIgnoreCase)))
        {
            doc.AdminGroups.Insert(0, PrimaryAdminGroup);
        }

        var user = CurrentUser;
        await ruleStore.SaveRulesAsync(doc, ct);
        await auditLog.WriteAsync(user, "access-rules-update", "RBAC",
            $"Обновлены правила доступа: {doc.AdminGroups.Count} групп админов, {doc.Rules.Count} правил", cancellationToken: ct);

        return NoContent();
    }

    [HttpPut("developers")]
    public async Task<IActionResult> SaveDeveloperClusters(SaveDeveloperClustersRequest request, CancellationToken ct)
    {
        if (request.Changes is null || request.Changes.Any(change => change is null || string.IsNullOrEmpty(change.UserSid)
            || !IsAccountSid(change.UserSid) || string.IsNullOrEmpty(change.ServerKey) || !IsRasAddress(change.ServerKey)
            || change.ClusterId == Guid.Empty))
        {
            return BadRequest(new { message = "Проверьте пользователя и кластер в изменённых назначениях." });
        }

        var current = await ruleStore.GetRulesAsync(ct);
        if (request.Revision != current.Revision)
            return Conflict(new { message = "Назначения уже изменились. Откройте окно «Доступ» заново." });

        var cookie = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (cookie.Succeeded && cookie.Principal?.FindFirstValue(ConsoleRoleClaimsTransformation.RulesRevisionClaim)
            != current.Revision.ToString("D"))
        {
            return Conflict(new { message = "Назначения уже изменились. Откройте окно «Доступ» заново." });
        }

        var next = new AccessRulesDocument
        {
            AdminGroups = current.AdminGroups,
            PersonalAccessOnly = current.PersonalAccessOnly,
            Rules = [.. current.Rules]
        };
        foreach (var change in request.Changes)
        {
            string sid = new SecurityIdentifier(change.UserSid).Value;
            string serverKey = change.ServerKey.Trim();
            string clusterId = change.ClusterId.ToString("D");
            bool Matches(AccessRule rule) => rule.InfobaseId is null
                && string.Equals(rule.UserSid, sid, StringComparison.OrdinalIgnoreCase)
                && rule.Servers is [var server] && string.Equals(server, serverKey, StringComparison.OrdinalIgnoreCase)
                && rule.Clusters is [var cluster] && Guid.TryParse(cluster, out var id) && id == change.ClusterId;

            if (!change.Enabled)
                next.Rules.RemoveAll(rule => Matches(rule));
            else if (!next.Rules.Any(Matches))
                next.Rules.Add(new AccessRule
                {
                    UserSid = sid, Name = change.Name ?? "", Role = ConsoleRole.Operator,
                    Servers = [serverKey], Clusters = [clusterId]
                });
        }

        var user = CurrentUser;
        var revision = await ruleStore.SaveRulesIfCurrentAsync(next, current.Revision, ct);
        if (revision is null)
            return Conflict(new { message = "Назначения уже изменились. Откройте окно «Доступ» заново." });

        // This endpoint cannot change administrator groups. Keep only the author of
        // this change signed in, with the existing ticket expiration.
        if (cookie.Succeeded && cookie.Principal is { } principal && principal.IsInRole(ConsoleRoleClaimsTransformation.SuperAdminRole))
        {
            var refreshed = new ClaimsPrincipal(principal.Identities.Select(identity => new ClaimsIdentity(identity)));
            var identity = refreshed.Identities.FirstOrDefault(candidate =>
                candidate.HasClaim(claim => claim.Type == ConsoleRoleClaimsTransformation.RulesRevisionClaim));
            if (identity is not null)
            {
                foreach (var oldRevision in identity.FindAll(ConsoleRoleClaimsTransformation.RulesRevisionClaim).ToList())
                    identity.RemoveClaim(oldRevision);
                identity.AddClaim(new Claim(ConsoleRoleClaimsTransformation.RulesRevisionClaim, revision.Value.ToString("D")));
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, refreshed, cookie.Properties);
            }
        }

        await auditLog.WriteAsync(user, "access-rules-update", "RBAC",
            $"Изменено назначений на кластеры: {request.Changes.Count}", cancellationToken: ct);
        return Ok(new { revision });
    }

    [HttpGet("users")]
    public async Task<ActionResult<IReadOnlyList<DirectoryAccessUser>>> GetUsers(CancellationToken ct)
    {
        try
        {
            var config = accessOptions.CurrentValue;
            var users = await Task.Run(() => ReadDirectoryUsers(config, ct), ct);
            return Ok(users);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Не удалось прочитать участников группы персонального доступа");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Не удалось прочитать участников onesclusterconsole_user в Active Directory."
            });
        }
    }

    private static bool IsRasAddress(string value)
    {
        int separator = value.LastIndexOf(':');
        return separator > 0 && int.TryParse(value.AsSpan(separator + 1), out int port) && port is > 0 and <= 65535;
    }

    private static bool IsAccountSid(string value)
    {
        try { return new SecurityIdentifier(value).IsAccountSid(); }
        catch (ArgumentException) { return false; }
    }

    private static IReadOnlyList<DirectoryAccessUser> ReadDirectoryUsers(AccessConfig config, CancellationToken ct)
    {
        string directoryHost = string.IsNullOrWhiteSpace(config.LdapServer) ? config.Domain : config.LdapServer;
        bool useConfiguredAccount = !string.IsNullOrWhiteSpace(config.ServiceUsername) && !string.IsNullOrEmpty(config.ServicePassword);
        var authentication = AuthenticationTypes.Secure | AuthenticationTypes.Signing | AuthenticationTypes.Sealing;
        using var root = new DirectoryEntry($"LDAP://{directoryHost}",
            useConfiguredAccount ? config.QualifiedUsername : null,
            useConfiguredAccount ? config.ServicePassword : null,
            authentication);
        var groupDn = DirectoryAccessGroup.FindDistinguishedName(root, config)
            ?? throw new InvalidOperationException("Группа персонального доступа не найдена.");

        using var usersSearch = new DirectorySearcher(root)
        {
            Filter = $"(&(objectCategory=person)(objectClass=user){DirectoryAccessGroup.MembershipFilter(groupDn)})",
            PageSize = 500,
            ClientTimeout = TimeSpan.FromSeconds(10)
        };
        usersSearch.PropertiesToLoad.AddRange(["objectSid", "sAMAccountName", "displayName"]);
        using var results = usersSearch.FindAll();
        var users = new List<DirectoryAccessUser>();
        foreach (SearchResult result in results)
        {
            ct.ThrowIfCancellationRequested();
            if (result.Properties["objectSid"].OfType<byte[]>().FirstOrDefault() is not { } sid
                || result.Properties["sAMAccountName"].OfType<string>().FirstOrDefault() is not { } account)
                continue;

            users.Add(new DirectoryAccessUser(new SecurityIdentifier(sid, 0).Value, account,
                result.Properties["displayName"].OfType<string>().FirstOrDefault() ?? account));
        }
        return users.OrderBy(user => user.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    [HttpGet("metadata")]
    public async Task<ActionResult<AccessMetadataResponse>> GetMetadata(CancellationToken ct)
    {
        var servers = await registry.GetAllAsync(ct);
        var serverGroups = servers
            .Select(s => s.Group)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g)
            .ToList();

        var aliases = await aliasService.GetAllAsync(ct);
        var clustersMeta = aliases
            .Select(pair => new ClusterMetadata(pair.Key, pair.Value.Alias, pair.Value.Alias, ""))
            .ToList();

        return Ok(new AccessMetadataResponse(serverGroups, servers, clustersMeta));
    }
}
