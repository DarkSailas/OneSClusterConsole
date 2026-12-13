using System.DirectoryServices;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Helpers;

public static class DirectoryAccessGroup
{
    public static string AccountName(AccessConfig config)
    {
        string name = config.UserGroup.Trim();
        int separator = name.IndexOf('\\');
        if (separator >= 0)
        {
            if (!InputValidation.IsTrustedDomain(name[..separator], config.Domain))
                return "";
            name = name[(separator + 1)..].Trim();
        }

        return name.Contains('*') || name.Contains('?') ? "" : name;
    }

    public static string? FindDistinguishedName(DirectoryEntry root, AccessConfig config)
    {
        string groupName = AccountName(config);
        if (groupName.Length == 0)
            return null;

        using var search = new DirectorySearcher(root)
        {
            Filter = $"(&(objectCategory=group)(groupType:1.2.840.113556.1.4.803:=2147483648)(sAMAccountName={InputValidation.EscapeLdapFilterValue(groupName)}))",
            ClientTimeout = TimeSpan.FromSeconds(10)
        };
        search.PropertiesToLoad.Add("distinguishedName");
        return search.FindOne()?.Properties["distinguishedName"].OfType<string>().FirstOrDefault();
    }

    public static string MembershipFilter(string groupDn) =>
        $"(memberOf:1.2.840.113556.1.4.1941:={InputValidation.EscapeLdapFilterValue(groupDn)})";
}
