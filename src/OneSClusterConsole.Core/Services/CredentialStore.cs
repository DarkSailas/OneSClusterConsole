using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras;

namespace OneSClusterConsole.Core.Services;

/// <summary>
/// Хранит учётные данные администраторов 1С отдельно для каждого пользователя консоли:
/// data/credentials/&lt;SID&gt;.json, значения зашифрованы Data Protection с назначением, привязанным к SID.
/// Чужой файл не расшифровать даже при доступе к нему через API консоли.
/// </summary>
public sealed class CredentialStore : ICredentialStore
{
    private const string Purpose = "OneSClusterConsole.Credentials.v1";

    private readonly DataPaths _paths;
    private readonly IDataProtectionProvider _protectionProvider;
    private readonly ILogger<CredentialStore> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    private sealed record StoredCredential(string Protected);

    private sealed record CredentialPayload(string User, string Password);

    public CredentialStore(DataPaths paths, IDataProtectionProvider protectionProvider, ILogger<CredentialStore> logger)
    {
        _paths = paths;
        _protectionProvider = protectionProvider;
        _logger = logger;
    }

    public async Task SaveAsync(ConsoleUser user, CredentialKey key, RasCredentials credentials, CancellationToken cancellationToken = default)
    {
        var protector = CreateProtector(user);
        string payload = JsonSerializer.Serialize(new CredentialPayload(credentials.User, credentials.Password));
        await UpdateAsync(user, map => map[FormatKey(key)] = new StoredCredential(protector.Protect(payload)), cancellationToken).ConfigureAwait(false);
    }

    public async Task<RasCredentials?> GetAsync(ConsoleUser user, CredentialKey key, CancellationToken cancellationToken = default)
    {
        var map = await LoadAsync(user, cancellationToken).ConfigureAwait(false);
        return map.TryGetValue(FormatKey(key), out var stored) ? Unprotect(user, stored) : null;
    }

    public async Task<IReadOnlyList<(CredentialKey Key, RasCredentials Credentials)>> GetForClusterAsync(
        ConsoleUser user, string serverKey, Guid clusterId, CancellationToken cancellationToken = default)
    {
        var map = await LoadAsync(user, cancellationToken).ConfigureAwait(false);
        var result = new List<(CredentialKey, RasCredentials)>();
        foreach (var (rawKey, stored) in map)
        {
            if (TryParseKey(rawKey, out var key)
                && string.Equals(key.ServerKey, serverKey, StringComparison.OrdinalIgnoreCase)
                && key.ClusterId == clusterId
                && Unprotect(user, stored) is { } credentials)
            {
                result.Add((key, credentials));
            }
        }
        return result;
    }

    public async Task<bool> RemoveAsync(ConsoleUser user, CredentialKey key, CancellationToken cancellationToken = default)
    {
        bool removed = false;
        await UpdateAsync(user, map => removed = map.Remove(FormatKey(key)), cancellationToken).ConfigureAwait(false);
        return removed;
    }

    private RasCredentials? Unprotect(ConsoleUser user, StoredCredential stored)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<CredentialPayload>(CreateProtector(user).Unprotect(stored.Protected));
            return payload is null ? null : new RasCredentials(payload.User, payload.Password);
        }
        catch (CryptographicException ex)
        {
            // Ключи Data Protection утеряны или файл перенесён с другой машины — запись бесполезна, но не фатальна.
            _logger.LogWarning(ex, "Не удалось расшифровать сохранённые учётные данные пользователя {User}", user.Name);
            return null;
        }
    }

    private IDataProtector CreateProtector(ConsoleUser user) => _protectionProvider.CreateProtector(Purpose, user.Sid);

    internal static string FormatKey(CredentialKey key) =>
        $"{key.ServerKey.ToLowerInvariant()}|{key.Scope}|{key.ClusterId:D}|{key.InfobaseId:D}";

    internal static bool TryParseKey(string raw, out CredentialKey key)
    {
        key = default!;
        var parts = raw.Split('|');
        if (parts.Length != 4
            || !Enum.TryParse<CredentialScope>(parts[1], out var scope)
            || !Guid.TryParse(parts[2], out var clusterId)
            || !Guid.TryParse(parts[3], out var infobaseId))
        {
            return false;
        }
        key = new CredentialKey(parts[0], scope, clusterId, infobaseId);
        return true;
    }

    private string UserFile(ConsoleUser user)
    {
        // SID — безопасное имя файла; для надёжности хэшируем всё, что не похоже на SID.
        string name = user.Sid.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? user.Sid
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.Sid)));
        return Path.Combine(_paths.CredentialsDirectory, name + ".json");
    }

    private async Task<Dictionary<string, StoredCredential>> LoadAsync(ConsoleUser user, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(user.Sid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadFileAsync(user, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task UpdateAsync(ConsoleUser user, Action<Dictionary<string, StoredCredential>> change, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(user.Sid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var map = await ReadFileAsync(user, cancellationToken).ConfigureAwait(false);
            change(map);
            await JsonFile.WriteAsync(UserFile(user), map, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<Dictionary<string, StoredCredential>> ReadFileAsync(ConsoleUser user, CancellationToken cancellationToken)
    {
        var map = await JsonFile.ReadAsync<Dictionary<string, StoredCredential>>(UserFile(user), cancellationToken).ConfigureAwait(false);
        return map is null
            ? new Dictionary<string, StoredCredential>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, StoredCredential>(map, StringComparer.OrdinalIgnoreCase);
    }
}
