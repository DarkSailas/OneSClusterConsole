using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Helpers;

using OneSClusterConsole.Core.Interfaces;

namespace OneSClusterConsole.Web.Security;

/// <summary>Результат сопоставления групп пользователя с секцией Access.</summary>
public sealed record AccessGrant(bool IsSuperAdmin, IReadOnlyList<int> RuleIndexes, ConsoleRole MaxRole, Guid? RulesRevision = null);

/// <summary>
/// Определяет права пользователя по группам Windows/AD из секции Access или динамического хранилища data/access-rules.json.
/// Имена групп переводятся в SID один раз, сравнение идёт по SID из токена (без запросов к AD на каждый запрос).
/// </summary>
public sealed class AccessResolver(
    IOptionsMonitor<AccessConfig> options,
    ILogger<AccessResolver> logger,
    IAccessRuleStore? ruleStore = null)
{
    private readonly ConcurrentDictionary<string, SecurityIdentifier> _sidCache = new(StringComparer.OrdinalIgnoreCase);

    private (IReadOnlyList<string> AdminGroups, IReadOnlyList<AccessRule> Rules, Guid? Revision, bool PersonalAccessOnly) GetConfig()
    {
        if (ruleStore is not null)
        {
            var doc = ruleStore.GetCurrentRules();
            return (doc.AdminGroups, doc.Rules, doc.Revision, doc.PersonalAccessOnly);
        }
        var cfg = options.CurrentValue;
        return (cfg.AdminGroups, cfg.Rules, null, cfg.PersonalAccessOnly);
    }

    public AccessGrant Resolve(WindowsIdentity identity, AccessRulesDocument? document = null)
    {
        var sids = new HashSet<SecurityIdentifier>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (identity.User is { } userSid)
        {
            sids.Add(userSid);
        }
        foreach (var group in identity.Groups ?? [])
        {
            if (group is SecurityIdentifier sid)
            {
                sids.Add(sid);
                try
                {
                    if (sid.Translate(typeof(NTAccount)) is NTAccount acc)
                    {
                        names.Add(acc.Value);
                        if (acc.Value.Contains('\\'))
                        {
                            names.Add(acc.Value.Split('\\', 2)[1]);
                        }
                    }
                }
                catch
                {
                    // Ignore untranslatable SIDs
                }
            }
        }
        return Resolve(sids, names, document, identity.User?.Value);
    }

    internal AccessGrant Resolve(IReadOnlySet<SecurityIdentifier> userSids, IReadOnlySet<string>? groupNames = null, AccessRulesDocument? document = null, string? userSid = null)
    {
        var (adminGroups, rules, revision, personalAccessOnly) = document is null
            ? GetConfig()
            : (document.AdminGroups, document.Rules, document.Revision, document.PersonalAccessOnly);
        if (Matches(adminGroups, userSids, groupNames))
        {
            return new AccessGrant(true, [], ConsoleRole.Admin, revision);
        }

        var indexes = new List<int>();
        var config = options.CurrentValue;
        string group = DirectoryAccessGroup.AccountName(config);
        string domain = config.Domain.Split('.')[0];
        string qualifiedGroup = domain.Length == 0 ? group : $@"{domain}\{group}";
        bool personal = userSid is not null && group.Length > 0 && Matches([qualifiedGroup], userSids, groupNames);
        var max = personal ? ConsoleRole.Viewer : ConsoleRole.None;
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            bool matched = personal
                ? string.Equals(rule.UserSid, userSid, StringComparison.OrdinalIgnoreCase)
                : !personalAccessOnly && rule.UserSid is null && Matches(rule.Groups, userSids, groupNames);
            var role = rule.EffectiveRole;
            if (role > ConsoleRole.None && matched)
            {
                indexes.Add(i);
                if (role > max)
                {
                    max = role;
                }
            }
        }
        return new AccessGrant(false, indexes, max, revision);
    }

    /// <summary>Области доступа пользователя по номерам сработавших правил.</summary>
    public IReadOnlyList<AccessScope> ScopesFor(IEnumerable<int> ruleIndexes, AccessRulesDocument? document = null)
    {
        var rules = document?.Rules ?? GetConfig().Rules;
        return ruleIndexes
            .Where(i => i >= 0 && i < rules.Count)
            .Select(i => new AccessScope(rules[i].EffectiveRole, rules[i].ServerGroups, rules[i].Servers, rules[i].Clusters, rules[i].ViewLicenses, rules[i].ViewRepositories, rules[i].InfobaseId))
            .ToList();
    }

    private bool Matches(IEnumerable<string> configured, IReadOnlySet<SecurityIdentifier> userSids, IReadOnlySet<string>? groupNames = null)
    {
        foreach (var name in configured)
        {
            string trim = name.Trim();
            if (trim.Length == 0) continue;

            if (groupNames is not null)
            {
                if (trim.Contains('*') || trim.Contains('?'))
                {
                    if (groupNames.Any(g =>
                        System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(trim, g, ignoreCase: true)))
                    {
                        return true;
                    }
                }
                else if (groupNames.Contains(trim))
                {
                    return true;
                }
            }

            if (ResolveSid(trim) is { } sid && userSids.Contains(sid))
            {
                return true;
            }
        }
        return false;
    }

    private SecurityIdentifier? ResolveSid(string name)
    {
        string value = name.Trim();
        if (value.Length == 0)
        {
            return null;
        }
        if (_sidCache.TryGetValue(value, out var cached))
        {
            return cached;
        }

        try
        {
            // Имя без домена ("onesclusterconsole_admin") Windows ищет на сервере, затем в его домене.
            var sid = value.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)
                ? new SecurityIdentifier(value)
                : (SecurityIdentifier)new NTAccount(value).Translate(typeof(SecurityIdentifier));
            _sidCache[value] = sid;
            return sid;
        }
        catch (SystemException ex)
        {
            // Не кэшируем: при недоступном домене группа найдётся при следующем входе.
            logger.LogWarning("Группа доступа {Group} не найдена и сейчас не учитывается: {Error}", value, ex.Message);
            return null;
        }
    }
}

/// <summary>
/// Добавляет права консоли в ClaimsPrincipal: максимальную роль (старшая включает младшие) для политик,
/// признак суперадминистратора и номера сработавших правил для проверки прав на конкретный сервер.
/// </summary>
public sealed class ConsoleRoleClaimsTransformation(AccessResolver resolver) : IClaimsTransformation
{
    public const string RoleClaim = "onescc_role";
    public const string SuperAdminClaim = "onescc_super";
    public const string RulesClaim = "onescc_rules";
    public const string RulesRevisionClaim = "onescc_rules_revision";

    /// <summary>Префикс, чтобы роли консоли не смешивались с одноимёнными группами Windows.</summary>
    public const string RolePrefix = "onescc:";

    public const string SuperAdminRole = RolePrefix + "SuperAdmin";

    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity is not WindowsIdentity windows || !windows.IsAuthenticated || principal.HasClaim(c => c.Type == RoleClaim))
        {
            return Task.FromResult(principal);
        }

        principal.AddIdentity(CreateIdentity(resolver.Resolve(windows)));
        return Task.FromResult(principal);
    }

    public static ClaimsIdentity CreateIdentity(AccessGrant grant)
    {
        var identity = new ClaimsIdentity();
        identity.AddClaim(new Claim(RoleClaim, grant.MaxRole.ToString()));
        identity.AddClaim(new Claim(RulesClaim, string.Join(',', grant.RuleIndexes)));
        if (grant.RulesRevision is { } revision)
            identity.AddClaim(new Claim(RulesRevisionClaim, revision.ToString("D")));
        for (var r = ConsoleRole.Viewer; r <= grant.MaxRole; r++)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, RolePrefix + r));
        }
        if (grant.IsSuperAdmin)
        {
            identity.AddClaim(new Claim(SuperAdminClaim, "1"));
            identity.AddClaim(new Claim(ClaimTypes.Role, SuperAdminRole));
        }
        return identity;
    }
}

public static class ConsolePolicies
{
    public const string Viewer = "ConsoleViewer";
    public const string Operator = "ConsoleOperator";
    public const string Admin = "ConsoleAdmin";

    /// <summary>Группа AdminGroups: реестр серверов, журнал, все кластеры.</summary>
    public const string SuperAdmin = "ConsoleSuperAdmin";
}

public static class HttpContextUserExtensions
{
    public static ConsoleUser GetConsoleUser(this HttpContext context)
    {
        var principal = context.User;
        string sid = principal.FindFirstValue(ClaimTypes.PrimarySid)
            ?? (principal.Identity as WindowsIdentity)?.User?.Value
            ?? principal.Identity?.Name
            ?? "anonymous";
        string name = principal.Identity?.Name ?? sid;
        var role = Enum.TryParse<ConsoleRole>(principal.FindFirstValue(ConsoleRoleClaimsTransformation.RoleClaim), out var parsed)
            ? parsed
            : ConsoleRole.None;
        bool superAdmin = principal.HasClaim(ConsoleRoleClaimsTransformation.SuperAdminClaim, "1");

        var ruleIndexes = (principal.FindFirstValue(ConsoleRoleClaimsTransformation.RulesClaim) ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : -1);
        var document = context.Items[typeof(AccessRulesDocument)] as AccessRulesDocument;
        var scopes = context.RequestServices.GetRequiredService<AccessResolver>().ScopesFor(ruleIndexes, document);

        return new ConsoleUser(sid, name, role, superAdmin, superAdmin ? null : scopes);
    }
}
