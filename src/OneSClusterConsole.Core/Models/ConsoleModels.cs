using OneSClusterConsole.Ras.Models;

namespace OneSClusterConsole.Core.Models;

/// <summary>Роль в консоли: наблюдатель, оператор (сеансы, блокировки), администратор (всё).</summary>
public enum ConsoleRole
{
    None = 0,
    Viewer = 1,
    Operator = 2,
    Admin = 3,
}

/// <summary>
/// Пользователь веб-консоли (Windows/AD). Role — максимальная роль (для интерфейса),
/// реальные права на конкретный сервер даёт <see cref="RoleFor"/>, на кластер — <see cref="RoleForCluster"/>.
/// Scopes = null означает "роль Role на всех серверах и кластерах".
/// </summary>
public sealed record ConsoleUser(string Sid, string Name, ConsoleRole Role, bool IsSuperAdmin = false, IReadOnlyList<AccessScope>? Scopes = null)
{
    public bool CanViewLicenses => IsSuperAdmin || Scopes?.Any(scope => scope.Role >= ConsoleRole.Viewer && scope.ViewLicenses) == true;

    public bool CanViewRepositories => IsSuperAdmin || Scopes?.Any(scope => scope.Role >= ConsoleRole.Viewer && scope.ViewRepositories) == true;

    public ConsoleRole RoleFor(RasServerEntry server)
    {
        if (IsSuperAdmin)
        {
            return ConsoleRole.Admin;
        }
        if (Scopes is null)
        {
            return Role;
        }

        var best = ConsoleRole.None;
        foreach (var scope in Scopes)
        {
            if (scope.Role > best && scope.Matches(server))
            {
                best = scope.Role;
            }
        }
        return best;
    }

    /// <summary>
    /// Роль на весь сервер (службы Windows, агент): только правила без Clusters. Администратор одного кластера
    /// службы сервера, общие для всех его кластеров, не трогает.
    /// </summary>
    public ConsoleRole ServerRoleFor(RasServerEntry server)
    {
        if (IsSuperAdmin)
        {
            return ConsoleRole.Admin;
        }
        if (Scopes is null)
        {
            return Role;
        }

        var best = ConsoleRole.None;
        foreach (var scope in Scopes)
        {
            if (scope.Role > best && scope.Clusters.Count == 0 && scope.Matches(server))
            {
                best = scope.Role;
            }
        }
        return best;
    }

    /// <summary>Проверяет, разрешён ли пользователю доступ к конкретному кластеру.</summary>
    public bool CanAccessCluster(RasServerEntry server, Guid clusterId, string clusterName, string? clusterAlias = null) =>
        RoleForCluster(server, clusterId, clusterName, clusterAlias) >= ConsoleRole.Viewer;

    /// <summary>
    /// Роль на кластере: максимум по правилам, подходящим и серверу, и кластеру. Правило без Clusters
    /// действует на все кластеры сервера; правило с Clusters — только на подходящие (оператор одного кластера
    /// на соседнем кластере того же сервера оператором не становится).
    /// </summary>
    public ConsoleRole RoleForCluster(RasServerEntry server, Guid clusterId, string clusterName, string? clusterAlias = null,
        bool includeInfobaseRules = false, Guid? infobaseId = null)
    {
        if (IsSuperAdmin)
        {
            return ConsoleRole.Admin;
        }
        if (Scopes is null)
        {
            return Role;
        }

        var best = ConsoleRole.None;
        foreach (var scope in Scopes)
        {
            if (scope.Role > best && (scope.InfobaseId is null || includeInfobaseRules || scope.InfobaseId == infobaseId)
                && scope.Matches(server) && scope.MatchesCluster(clusterId, clusterName, clusterAlias))
            {
                best = scope.Role;
            }
        }
        return best;
    }

    public override string ToString() => Name;
}

/// <summary>Роль на набор серверов и кластеров из одного правила доступа.</summary>
public sealed record AccessScope(
    ConsoleRole Role,
    IReadOnlyList<string> ServerGroups,
    IReadOnlyList<string> Servers,
    IReadOnlyList<string> Clusters,
    bool ViewLicenses = false,
    bool ViewRepositories = false,
    Guid? InfobaseId = null)
{
    public AccessScope(ConsoleRole role, IReadOnlyList<string> serverGroups, IReadOnlyList<string> servers)
        : this(role, serverGroups, servers, [])
    {
    }

    public bool Matches(RasServerEntry server)
    {
        if (ServerGroups.Count == 0 && Servers.Count == 0)
        {
            return true;
        }
        return ServerGroups.Any(g => string.Equals(g.Trim(), server.Group, StringComparison.OrdinalIgnoreCase))
            || Servers.Any(s => string.Equals(s.Trim(), server.Key, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(s.Trim(), server.Host, StringComparison.OrdinalIgnoreCase));
    }

    public bool MatchesCluster(Guid clusterId, string clusterName, string? clusterAlias = null)
    {
        if (Clusters.Count == 0)
        {
            return true;
        }
        string guidStr = clusterId.ToString("D");
        return Clusters.Any(pattern =>
        {
            string p = pattern.Trim();
            if (p.Length == 0) return false;
            if (Guid.TryParse(p, out var requestedId)) return requestedId == clusterId;

            // Точное совпадение с именем, GUID или алиасом
            if (string.Equals(p, clusterName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p, guidStr, StringComparison.OrdinalIgnoreCase)
                || (clusterAlias is not null && string.Equals(p, clusterAlias, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Маска со звёздочкой / вопросительным знаком (* или ?)
            if (p.Contains('*') || p.Contains('?'))
            {
                if (System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, clusterName, ignoreCase: true))
                    return true;
                if (clusterAlias is not null && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, clusterAlias, ignoreCase: true))
                    return true;
            }
            else
            {
                // Нестрогое вхождение подстроки
                if (clusterName.Contains(p, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (clusterAlias is not null && clusterAlias.Contains(p, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        });
    }
}

/// <summary>Зарегистрированный сервер администрирования (RAS).</summary>
public sealed record RasServerEntry
{
    public string Host { get; init; } = "";

    public int Port { get; init; } = 1545;

    public string Description { get; init; } = "";

    /// <summary>Группа в дереве (например, PROD/DEV).</summary>
    public string Group { get; init; } = "";

    /// <summary>Добавлен автообнаружением (Console:Discovery), а не вручную.</summary>
    public bool Discovered { get; init; }

    public string Key => MakeKey(Host, Port);

    public static string MakeKey(string host, int port) => $"{host.Trim().ToLowerInvariant()}:{port}";
}

/// <summary>Сервер в дереве консоли вместе с результатом опроса.</summary>
public sealed record ServerNode(
    RasServerEntry Server,
    string? AgentVersion,
    int? ServiceVersion,
    IReadOnlyList<ClusterNode> Clusters,
    string? Error,
    ConsoleRole Role = ConsoleRole.None);

/// <summary>Кластер в дереве. Role — роль текущего пользователя на этом кластере (кнопки интерфейса).</summary>
public sealed record ClusterNode(Guid Id, string Name, string Host, int Port, bool HasSavedCredentials, string? Alias = null, ConsoleRole Role = ConsoleRole.None,
    bool InfobasesOnly = false,
    IReadOnlyList<Guid>? OperatorInfobaseIds = null, string? DefaultCredentialUser = null);

/// <summary>Флаги блокировки ИБ, которые меняет оператор.</summary>
public sealed record InfobaseAccessUpdate
{
    public bool? SessionsDeny { get; init; }
    public bool? ScheduledJobsDeny { get; init; }
    public DateTime? DeniedFrom { get; init; }
    public DateTime? DeniedTo { get; init; }
    public string? DeniedMessage { get; init; }
    public string? PermissionCode { get; init; }
    public string? DeniedParameter { get; init; }
}

/// <summary>Сводка лицензий кластера: сколько и каких лицензий занято.</summary>
public sealed record LicenseUsageRow(string Kind, string Presentation, bool IssuedByServer, int Count);

/// <summary>Требование назначения функциональности вместе с рабочим сервером, которому оно принадлежит.</summary>
public sealed record AssignmentRuleRow(Guid WorkingServerId, string WorkingServerName, int Position, AssignmentRuleInfo Rule);

/// <summary>Кластеру или ИБ нужны (другие) учётные данные администратора.</summary>
public sealed class CredentialsRequiredException(CredentialScope scope, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public CredentialScope Scope { get; } = scope;
}

public enum CredentialScope
{
    Agent,
    Cluster,
    Infobase,
}

public enum DiscoveryHostStatus
{
    Ok,
    Warning,
    Error,
}

/// <summary>Результат обнаружения на одном хосте. Method: WMI, TCP или пусто, если хост недоступен.</summary>
public sealed record DiscoveryHostResult(
    string Host,
    string Environment,
    string Method,
    IReadOnlyList<int> RasPorts,
    IReadOnlyList<int> AgentPorts,
    DiscoveryHostStatus Status,
    string Message);

public sealed record DiscoveryReport(
    DateTime StartedAt,
    DateTime FinishedAt,
    int Added,
    int Updated,
    IReadOnlyList<DiscoveryHostResult> Hosts,
    string? Error = null);

/// <summary>Обнаружение уже выполняется (фоново или по запросу другого пользователя).</summary>
public sealed class DiscoveryAlreadyRunningException() : Exception("Обнаружение серверов уже выполняется.");
