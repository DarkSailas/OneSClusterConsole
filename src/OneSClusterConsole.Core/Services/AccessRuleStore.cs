using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>Потокобезопасная служба хранения динамических правил доступа AD в data/access-rules.json.</summary>
public sealed class AccessRuleStore : IAccessRuleStore
{
    private readonly DataPaths _paths;
    private readonly ILogger<AccessRuleStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile AccessRulesDocument _current;
    private volatile bool _initialized;

    public AccessRuleStore(
        DataPaths paths,
        IOptions<AccessConfig> fallbackConfig,
        ILogger<AccessRuleStore> logger)
    {
        _paths = paths;
        _logger = logger;

        // Инициализируем дефолтными правилами из appsettings.json
        var fallback = fallbackConfig.Value ?? new AccessConfig();
        _current = new AccessRulesDocument
        {
            PersonalAccessOnly = fallback.PersonalAccessOnly,
            AdminGroups = [.. fallback.AdminGroups],
            Rules = [.. fallback.Rules.Select(r => new AccessRule
            {
                Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id,
                Name = r.Name ?? "",
                UserSid = r.UserSid,
                InfobaseId = r.InfobaseId,
                Groups = [.. r.Groups],
                Role = r.Role,
                ServerGroups = [.. r.ServerGroups],
                Servers = [.. r.Servers],
                Clusters = [.. r.Clusters],
                ViewLicenses = r.ViewLicenses,
                ViewRepositories = r.ViewRepositories,
            })]
        };
    }

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_initialized)
        {
            return;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            if (File.Exists(_paths.AccessRulesFile))
            {
                var doc = await JsonFile.ReadAsync<AccessRulesDocument>(_paths.AccessRulesFile, ct).ConfigureAwait(false);
                if (doc is not null)
                {
                    // Гарантируем наличие Id у каждого правила
                    foreach (var rule in doc.Rules)
                    {
                        if (string.IsNullOrWhiteSpace(rule.Id))
                        {
                            rule.Id = Guid.NewGuid().ToString("N");
                        }
                    }
                    _current = doc;
                }
            }
            else
            {
                // Сохраняем первично сидированный документ из appsettings
                await JsonFile.WriteAsync(_paths.AccessRulesFile, _current, ct).ConfigureAwait(false);
            }

            _initialized = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Ошибка при загрузке правил доступа из {Path}", _paths.AccessRulesFile);
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public AccessRulesDocument GetCurrentRules()
    {
        EnsureLoadedAsync(CancellationToken.None).GetAwaiter().GetResult();
        return _current;
    }

    public async Task<AccessRulesDocument> GetRulesAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        return _current;
    }

    public async Task SaveRulesAsync(AccessRulesDocument doc, CancellationToken ct = default) =>
        await SaveAsync(doc, null, ct).ConfigureAwait(false);

    public Task<Guid?> SaveRulesIfCurrentAsync(AccessRulesDocument doc, Guid expectedRevision, CancellationToken ct = default) =>
        SaveAsync(doc, expectedRevision, ct);

    private async Task<Guid?> SaveAsync(AccessRulesDocument doc, Guid? expectedRevision, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(doc);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (expectedRevision is { } expected && expected != _current.Revision)
                return null;

            var cleaned = new AccessRulesDocument
            {
                PersonalAccessOnly = doc.PersonalAccessOnly,
                AdminGroups = doc.AdminGroups
                    .Where(g => !string.IsNullOrWhiteSpace(g))
                    .Select(g => g.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Rules = doc.Rules.Select(r => new AccessRule
                {
                    Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id.Trim(),
                    Name = r.Name?.Trim() ?? "",
                    UserSid = r.UserSid?.Trim(),
                    InfobaseId = r.InfobaseId,
                    Groups = r.Groups.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Role = r.Role,
                    ServerGroups = r.ServerGroups.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Servers = r.Servers.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Clusters = r.Clusters.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    ViewLicenses = r.ViewLicenses,
                    ViewRepositories = r.ViewRepositories,
                }).ToList()
            };

            await JsonFile.WriteAsync(_paths.AccessRulesFile, cleaned, ct).ConfigureAwait(false);
            _current = cleaned;
            _initialized = true;

            _logger.LogInformation("Обновлены правила доступа: {AdminGroupsCount} групп админов, {RulesCount} правил RBAC",
                cleaned.AdminGroups.Count, cleaned.Rules.Count);
            return cleaned.Revision;
        }
        finally
        {
            _gate.Release();
        }
    }
}
