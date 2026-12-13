using System.DirectoryServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

public sealed partial class ActiveDirectoryAuthService : IActiveDirectoryAuthService
{
    private readonly IOptionsMonitor<AccessConfig> _config;
    private readonly ILogger<ActiveDirectoryAuthService> _logger;
    private readonly IAccessRuleStore? _ruleStore;

    public ActiveDirectoryAuthService(
        IOptionsMonitor<AccessConfig> config,
        ILogger<ActiveDirectoryAuthService> logger,
        IAccessRuleStore? ruleStore = null)
    {
        _config = config;
        _logger = logger;
        _ruleStore = ruleStore;
    }

    public Task<AuthUserDto?> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(password) ? Task.FromResult<AuthUserDto?>(null) : LoadAccountAsync(username, password, ct);

    public Task<AuthUserDto?> ResolveAsync(string username, CancellationToken ct = default) =>
        LoadAccountAsync(username, null, ct);

    private async Task<AuthUserDto?> LoadAccountAsync(string username, string? password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var config = _config.CurrentValue;
        string cleanUser = username.Trim();
        string cleanDomain = config.Domain;

        if (cleanUser.Contains('\\'))
        {
            var parts = cleanUser.Split('\\', 2);
            cleanDomain = parts[0];
            cleanUser = parts[1];
        }
        else if (cleanUser.Contains('@'))
        {
            var parts = cleanUser.Split('@', 2);
            cleanUser = parts[0];
            cleanDomain = parts[1];
        }

        if (!InputValidation.IsValidUserName(cleanUser) || !InputValidation.IsTrustedDomain(cleanDomain, config.Domain))
        {
            _logger.LogWarning("Login rejected: account name or domain is not acceptable ({User})", cleanUser);
            return null;
        }

        return await Task.Run(() =>
        {
            try
            {
                string ldapPath = !string.IsNullOrEmpty(config.LdapServer)
                    ? $"LDAP://{config.LdapServer}"
                    : (!string.IsNullOrEmpty(config.Domain) ? $"LDAP://{config.Domain}" : "");

                string authUser = $"{cleanDomain}\\{cleanUser}";

                using var entry = new DirectoryEntry(
                    ldapPath,
                    password is null ? null : authUser,
                    password,
                    AuthenticationTypes.Secure);

                // Force bind verification
                _ = entry.NativeObject;

                using var searcher = new DirectorySearcher(entry)
                {
                    ClientTimeout = TimeSpan.FromSeconds(15),
                    Filter = $"(&(objectClass=user)(sAMAccountName={InputValidation.EscapeLdapFilterValue(cleanUser)})(!(userAccountControl:1.2.840.113556.1.4.803:=2)))"
                };
                searcher.PropertiesToLoad.Add("displayName");
                searcher.PropertiesToLoad.Add("objectSid");
                searcher.PropertiesToLoad.Add("memberOf");
                searcher.PropertiesToLoad.Add("distinguishedName");

                var result = searcher.FindOne();
                if (result is null) return null;
                string displayName = cleanUser;
                var userGroups = new List<string>();

                if (result != null)
                {
                    if (result.Properties.Contains("displayName") && result.Properties["displayName"].Count > 0)
                    {
                        displayName = result.Properties["displayName"][0]?.ToString() ?? cleanUser;
                    }

                    if (result.Properties.Contains("memberOf"))
                    {
                        foreach (var groupDn in result.Properties["memberOf"])
                        {
                            string dnStr = groupDn?.ToString() ?? "";
                            string groupName = ExtractCn(dnStr);
                            if (!string.IsNullOrEmpty(groupName))
                            {
                                userGroups.Add(groupName);
                            }
                        }
                    }

                    string userDn = result.Properties.Contains("distinguishedName") && result.Properties["distinguishedName"].Count > 0
                        ? result.Properties["distinguishedName"][0]?.ToString() ?? ""
                        : "";
                    if (!string.IsNullOrEmpty(userDn))
                    {
                        try
                        {
                            AddNestedGroups(entry, userDn, userGroups);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Nested group lookup failed for user {User}; direct groups used", cleanUser);
                        }
                    }
                }

                // Match against AccessConfig or dynamic AccessRulesDocument
                var effectiveDoc = _ruleStore?.GetCurrentRules();
                string? sid = result?.Properties["objectSid"].OfType<byte[]>().FirstOrDefault() is { } bytes
                    ? new SecurityIdentifier(bytes, 0).Value : null;
                bool personal = false;
                if (result is not null && DirectoryAccessGroup.FindDistinguishedName(entry, config) is { } personalGroupDn)
                {
                    using var account = result.GetDirectoryEntry();
                    using var membership = new DirectorySearcher(account)
                    {
                        Filter = DirectoryAccessGroup.MembershipFilter(personalGroupDn),
                        SearchScope = SearchScope.Base,
                        ClientTimeout = TimeSpan.FromSeconds(10)
                    };
                    membership.PropertiesToLoad.Add("objectSid");
                    personal = membership.FindOne() is not null;
                }
                return EvaluateAccess(config, effectiveDoc, authUser, displayName, userGroups, sid, personal);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AD Authentication failed for user {User}", cleanUser);

                return null;
            }
        }, ct).ConfigureAwait(false);
    }

    private static AuthUserDto EvaluateAccess(
        AccessConfig config,
        AccessRulesDocument? dynamicDoc,
        string authUser,
        string displayName,
        List<string> userGroups,
        string? sid,
        bool personal)
    {
        var adminGroups = dynamicDoc is not null ? dynamicDoc.AdminGroups : config.AdminGroups;
        var rules = dynamicDoc is not null ? dynamicDoc.Rules : config.Rules;

        bool isSuperAdmin = adminGroups.Any(group => MatchesGroup(group, userGroups, config.Domain));

        if (isSuperAdmin)
        {
            return new AuthUserDto(
                authUser,
                displayName,
                ConsoleRole.Admin,
                true,
                userGroups,
                [],
                null,
                dynamicDoc?.Revision,
                sid);
        }

        // 2. Check Rules
        var matchedRuleIndexes = new List<int>();
        var maxRole = personal ? ConsoleRole.Viewer : ConsoleRole.None;
        bool allowLegacyRules = !(dynamicDoc?.PersonalAccessOnly ?? config.PersonalAccessOnly);
        var scopes = new List<AccessScope>();

        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            var role = rule.EffectiveRole;
            if (role <= ConsoleRole.None) continue;

            bool ruleMatched = personal
                ? sid is not null && string.Equals(rule.UserSid, sid, StringComparison.OrdinalIgnoreCase)
                : allowLegacyRules && rule.UserSid is null && rule.Groups.Any(group => MatchesGroup(group, userGroups, config.Domain));

            if (ruleMatched)
            {
                matchedRuleIndexes.Add(i);
                if (role > maxRole)
                {
                    maxRole = role;
                }
                scopes.Add(new AccessScope(role, rule.ServerGroups, rule.Servers, rule.Clusters, rule.ViewLicenses, rule.ViewRepositories, rule.InfobaseId));
            }
        }

        return new AuthUserDto(
            authUser,
            displayName,
            maxRole,
            false,
            userGroups,
            matchedRuleIndexes,
            scopes,
            dynamicDoc?.Revision,
            sid);
    }

    private static bool MatchesGroup(string configured, List<string> userGroups, string domain)
    {
        string name = configured.Trim();
        int separator = name.IndexOf('\\');
        if (separator >= 0)
        {
            if (!InputValidation.IsTrustedDomain(name[..separator], domain))
                return false;
            name = name[(separator + 1)..].Trim();
        }

        if (name.Length == 0)
            return false;

        return name.Contains('*') || name.Contains('?')
            ? userGroups.Any(group => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(name, group, ignoreCase: true))
            : userGroups.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static void AddNestedGroups(DirectoryEntry root, string userDn, List<string> groups)
    {
        using var searcher = new DirectorySearcher(root)
        {
            Filter = $"(&(objectCategory=group)(member:1.2.840.113556.1.4.1941:={InputValidation.EscapeLdapFilterValue(userDn)}))",
            PageSize = 500
        };
        searcher.PropertiesToLoad.Add("cn");

        using var found = searcher.FindAll();
        foreach (SearchResult group in found)
        {
            if (!group.Properties.Contains("cn") || group.Properties["cn"].Count == 0)
            {
                continue;
            }

            string name = group.Properties["cn"][0]?.ToString() ?? "";
            if (!string.IsNullOrEmpty(name) && !groups.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                groups.Add(name);
            }
        }
    }

    private static string ExtractCn(string dn)
    {
        var match = Regex.Match(dn, @"CN=([^,]+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : dn;
    }
}
