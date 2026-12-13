using System.Text;
using System.Text.RegularExpressions;

namespace OneSClusterConsole.Core.Helpers;

public static partial class InputValidation
{
    // Optional DOMAIN\ prefix, then a sAMAccountName without path, quote or LDAP special characters
    [GeneratedRegex(@"^([A-Za-z0-9][A-Za-z0-9\-\.]{0,62}\\)?[\p{L}\p{N}_\-\.\$]{1,104}\z", RegexOptions.CultureInvariant)]
    private static partial Regex UserNameRegex();

    public static bool IsValidUserName(string? userName)
    {
        if (string.IsNullOrWhiteSpace(userName) || !UserNameRegex().IsMatch(userName))
        {
            return false;
        }

        string account = userName[(userName.IndexOf('\\') + 1)..];
        return account.Trim('.').Length > 0;
    }

    // Accepts only the configured domain, written as FQDN or as its NetBIOS-style first label
    public static bool IsTrustedDomain(string? domain, string? configuredDomain)
    {
        if (string.IsNullOrWhiteSpace(configuredDomain))
        {
            return string.IsNullOrWhiteSpace(domain);
        }

        if (string.IsNullOrWhiteSpace(domain))
        {
            return false;
        }

        string candidate = domain.Trim();
        return candidate.Equals(configuredDomain, StringComparison.OrdinalIgnoreCase) ||
               candidate.Equals(configuredDomain.Split('.')[0], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Экранирует значение для LDAP-фильтра по RFC 4515.</summary>
    public static string EscapeLdapFilterValue(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\5c"); break;
                case '*': sb.Append(@"\2a"); break;
                case '(': sb.Append(@"\28"); break;
                case ')': sb.Append(@"\29"); break;
                case '\0': sb.Append(@"\00"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}
