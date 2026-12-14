using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Models;

namespace OneSClusterConsole.Core.Interfaces;

public interface IServerRegistry
{
    Task<IReadOnlyList<RasServerEntry>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<RasServerEntry?> FindAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Добавляет сервер или заменяет существующий (при смене адреса передаётся прежний ключ).</summary>
    Task<RasServerEntry> SaveAsync(RasServerEntry entry, string? originalKey = null, CancellationToken cancellationToken = default);

    Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Добавляет найденные автообнаружением серверы, которых ещё нет в реестре; у существующих без группы проставляет группу.
    /// Ручные записи и описания не меняются, пропавшие серверы не удаляются.
    /// Удалённые из реестра найденные серверы запоминаются и больше не добавляются, пока их не добавят вручную.
    /// </summary>
    Task<(int Added, int Updated)> MergeDiscoveredAsync(IReadOnlyList<RasServerEntry> found, CancellationToken cancellationToken = default);
}

/// <summary>Автообнаружение серверов RAS по списку хостов из Console:Discovery.</summary>
public interface IClusterDiscoveryService
{
    bool IsRunning { get; }

    DiscoveryReport? LastReport { get; }

    /// <summary>Один проход по всем хостам; параллельный второй запуск — InvalidOperationException.</summary>
    Task<DiscoveryReport> RunAsync(CancellationToken ct = default);
}

public sealed record CredentialKey(string ServerKey, CredentialScope Scope, Guid ClusterId = default, Guid InfobaseId = default);

/// <summary>Учётные данные администраторов 1С, сохранённые отдельно для каждого пользователя консоли.</summary>
public interface ICredentialStore
{
    Task SaveAsync(ConsoleUser user, CredentialKey key, RasCredentials credentials, CancellationToken cancellationToken = default);

    Task<RasCredentials?> GetAsync(ConsoleUser user, CredentialKey key, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<(CredentialKey Key, RasCredentials Credentials)>> GetForClusterAsync(
        ConsoleUser user, string serverKey, Guid clusterId, CancellationToken cancellationToken = default);

    Task<bool> RemoveAsync(ConsoleUser user, CredentialKey key, CancellationToken cancellationToken = default);
}

/// <summary>Пул RAS-соединений: отдельное соединение на пару (пользователь, сервер).</summary>
public interface IRasClientPool : IAsyncDisposable
{
    PooledRasClient Get(ConsoleUser user, RasServerEntry server);

    Task InvalidateAsync(ConsoleUser user, string serverKey);

    Task<int> CloseIdleAsync(TimeSpan idleTimeout);
}

public interface IAuditLog
{
    Task WriteAsync(ConsoleUser user, string action, string target, string? details = null, bool success = true, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEntry>> ReadRecentAsync(int limit, CancellationToken cancellationToken = default);
}

public sealed record AuditEntry(DateTime Timestamp, string User, string Action, string Target, string? Details, bool Success);

/// <summary>Операции консоли над кластерами 1С с учётом прав и сохранённых учётных данных пользователя.</summary>
public interface IClusterConsoleService
{
    Task<IReadOnlyList<ServerNode>> GetTreeAsync(ConsoleUser user, CancellationToken ct = default);

    Task<ServerNode> GetServerNodeAsync(ConsoleUser user, string serverKey, CancellationToken ct = default);

    /// <summary>Проверка адреса RAS до добавления в реестр: отдельное соединение без учётных данных, реестр и пул не меняются.</summary>
    Task<ServerNode> ProbeServerAsync(RasServerEntry entry, CancellationToken ct = default);

    Task AuthenticateAsync(ConsoleUser user, CredentialKey key, RasCredentials credentials, bool remember, CancellationToken ct = default);

    Task ForgetCredentialsAsync(ConsoleUser user, CredentialKey key, CancellationToken ct = default);

    Task<ClusterInfo> GetClusterAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task UpdateClusterAsync(ConsoleUser user, string serverKey, ClusterInfo cluster, CancellationToken ct = default);

    Task UnregisterClusterAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, DbmsCheckResult>> CheckClusterInfobasesOnDbmsAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<IReadOnlyList<InfobaseSummary>> GetInfobasesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default, bool summariesOnly = false);

    Task<InfobaseInfo> GetInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid infobaseId, CancellationToken ct = default);

    Task<InfobaseInfo> UpdateInfobaseAccessAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid infobaseId, InfobaseAccessUpdate update, CancellationToken ct = default);

    Task<InfobaseInfo> UpdateInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, InfobaseInfo infobase, CancellationToken ct = default, bool force = false);

    Task<Guid> CreateInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, InfobaseInfo infobase, InfobaseCreateMode mode, CancellationToken ct = default);

    Task DropInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid infobaseId, InfobaseDropMode mode, CancellationToken ct = default);

    Task<IReadOnlyList<SessionInfo>> GetSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? infobaseId, CancellationToken ct = default);

    Task<int> TerminateSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<Guid> sessionIds, string message, CancellationToken ct = default, Guid? infobaseId = null);

    /// <summary>Предпросмотр: какой процесс клиента на компьютере пользователя соответствует каждому сеансу. Роль Admin на кластере.</summary>
    Task<IReadOnlyList<ClientKillPlanItem>> GetClientKillPlanAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<Guid> sessionIds, CancellationToken ct = default);

    /// <summary>Завершает подтверждённые процессы клиентов, закрывает их сеансы и по запросу чистит кэш 1С пользователя.</summary>
    Task<IReadOnlyList<ClientKillResult>> KillClientSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<ClientKillTarget> targets,
        bool clearCache, string message, CancellationToken ct = default);

    Task<IReadOnlyList<ConnectionInfo>> GetConnectionsAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? infobaseId, CancellationToken ct = default);

    Task DisconnectAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid processId, Guid connectionId, CancellationToken ct = default, Guid? infobaseId = null);

    Task<IReadOnlyList<LockInfo>> GetLocksAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? infobaseId, CancellationToken ct = default);

    Task<IReadOnlyList<WorkingProcessInfo>> GetProcessesAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? workingServerId, CancellationToken ct = default);

    Task<IReadOnlyList<WorkingServerInfo>> GetWorkingServersAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<Guid> SaveWorkingServerAsync(ConsoleUser user, string serverKey, Guid clusterId, WorkingServerInfo server, CancellationToken ct = default);

    Task DeleteWorkingServerAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid workingServerId, CancellationToken ct = default);

    Task<IReadOnlyList<ClusterManagerInfo>> GetManagersAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<IReadOnlyList<ClusterServiceInfo>> GetServicesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<IReadOnlyList<AdminInfo>> GetClusterAdminsAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<IReadOnlyList<LicenseUsageRow>> GetLicenseUsageAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<int> InterruptSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<Guid> sessionIds, string message, CancellationToken ct = default, Guid? infobaseId = null);

    Task<IReadOnlyList<AssignmentRuleRow>> GetAssignmentRulesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    Task<Guid> SaveAssignmentRuleAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid workingServerId, AssignmentRuleInfo rule, int position, CancellationToken ct = default);

    Task DeleteAssignmentRuleAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid workingServerId, Guid ruleId, CancellationToken ct = default);

    Task ApplyAssignmentRulesAsync(ConsoleUser user, string serverKey, Guid clusterId, AssignmentApplyMode mode, CancellationToken ct = default);

    Task<IReadOnlyList<SecurityProfileInfo>> GetSecurityProfilesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default);

    /// <param name="createOnly">true — только создание: если профиль с таким именем уже есть, изменение не выполняется.</param>
    Task SaveSecurityProfileAsync(ConsoleUser user, string serverKey, Guid clusterId, SecurityProfileInfo profile, bool createOnly, CancellationToken ct = default);

    Task DropSecurityProfileAsync(ConsoleUser user, string serverKey, Guid clusterId, string name, CancellationToken ct = default);
}

/// <summary>Службы платформы 1С (ragent, ras, crserver) на сервере через WMI.</summary>
public interface IWindowsServiceManager
{
    Task<IReadOnlyList<OneSWindowsService>> GetServicesAsync(string host, CancellationToken ct = default);

    /// <summary>Службы с указанными именами (например, серверы ключей); отсутствующие на хосте не возвращаются.</summary>
    Task<IReadOnlyList<WindowsServiceState>> GetServicesByNameAsync(string host, IReadOnlyCollection<string> names, CancellationToken ct = default);
}

/// <summary>Клиенты 1С (1cv8c.exe, 1cv8.exe) на компьютерах пользователей через WMI.</summary>
public interface IClientProcessManager
{
    Task<IReadOnlyList<RemoteClientProcess>> GetClientProcessesAsync(string host, CancellationToken ct = default);

    /// <summary>
    /// Завершает процесс, если это всё ещё тот же клиент из предпросмотра: имя, командная строка, владелец и время
    /// запуска совпадают (защита от повторного PID). Отмена действует только до вызова Terminate.
    /// </summary>
    Task TerminateAsync(RemoteClientProcess expected, CancellationToken ct = default);

    /// <summary>Удаляет папки кэша баз 1С в профиле пользователя, если у него не открыт ни один клиент 1С.</summary>
    Task<ClientCacheClearResult> ClearUserCacheAsync(string host, string ownerSid, CancellationToken ct = default);
}

/// <summary>Мониторинг серверов ключей защиты из Console:Licenses:Servers.</summary>
public interface ILicenseMonitor
{
    /// <summary>Последний результат опроса и признак идущего опроса.</summary>
    LicenseReport Current { get; }

    /// <summary>Опрашивает все хосты; если опрос уже идёт — ждёт его результат.</summary>
    Task<LicenseReport> RefreshAsync(CancellationToken ct = default);
}
