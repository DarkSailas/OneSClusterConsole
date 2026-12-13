namespace OneSClusterConsole.Core.Models;

/// <summary>Запись алиаса (второго отображаемого имени) кластера 1С.</summary>
public sealed record ClusterAliasEntry(
    Guid ClusterId,
    string Alias,
    string? Description = null,
    DateTime? UpdatedAt = null);

/// <summary>Документ сопоставления GUID кластеров с алиасами (хранится в data/cluster-aliases.json).</summary>
public sealed class ClusterAliasesDocument
{
    public Dictionary<string, ClusterAliasEntry> Aliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
