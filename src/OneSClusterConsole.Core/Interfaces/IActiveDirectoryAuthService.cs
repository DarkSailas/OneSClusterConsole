using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Interfaces;

public interface IActiveDirectoryAuthService
{
    Task<AuthUserDto?> ResolveAsync(string username, CancellationToken ct = default);
    Task<AuthUserDto?> AuthenticateAsync(string username, string password, CancellationToken ct = default);
}

public sealed record AuthUserDto(
    string Username,
    string DisplayName,
    ConsoleRole Role,
    bool IsSuperAdmin,
    IReadOnlyList<string> Groups,
    IReadOnlyList<int> RuleIndexes,
    IReadOnlyList<AccessScope>? Scopes = null,
    Guid? RulesRevision = null,
    string? Sid = null
);
