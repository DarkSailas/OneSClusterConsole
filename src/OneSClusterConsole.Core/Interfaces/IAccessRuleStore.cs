using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Interfaces;

/// <summary>Хранилище динамических правил доступа AD и групп суперадминистраторов (RBAC).</summary>
public interface IAccessRuleStore
{
    Task<AccessRulesDocument> GetRulesAsync(CancellationToken ct = default);
    AccessRulesDocument GetCurrentRules();
    Task SaveRulesAsync(AccessRulesDocument doc, CancellationToken ct = default);
    Task<Guid?> SaveRulesIfCurrentAsync(AccessRulesDocument doc, Guid expectedRevision, CancellationToken ct = default);
}
