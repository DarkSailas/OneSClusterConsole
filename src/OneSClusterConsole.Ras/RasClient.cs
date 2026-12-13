using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Ras;

/// <summary>Учётные данные администратора (пустые — неявная аутентификация, если администраторы не заданы).</summary>
public sealed record RasCredentials(string User, string Password)
{
    public static readonly RasCredentials Empty = new("", "");

    public override string ToString() => string.IsNullOrEmpty(User) ? "<пусто>" : User;
}

/// <summary>
/// Типизированный клиент сервиса администрирования кластера поверх одного соединения RAS.
/// Аутентификация в кластере и в информационных базах хранится на соединении, поэтому клиент
/// запоминает учётные данные и повторяет их сразу после переподключения (под блокировкой соединения).
/// </summary>
public sealed class RasClient : IAsyncDisposable
{
    private readonly RasConnection _connection;
    private readonly ConcurrentDictionary<Guid, RasCredentials> _clusterAuth = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<RasCredentials, byte>> _infobaseAuth = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _clusterGates = new();
    private volatile RasCredentials? _agentCredentials;

    public RasClient(string host, int port, RasConnectionOptions? options = null, ILogger? logger = null)
        : this(new RasConnection(host, port, options, logger))
    {
    }

    internal RasClient(RasConnection connection)
    {
        _connection = connection;
        _connection.OnConnected = ReplayAuthenticationAsync;
    }

    public string Address => _connection.Address;

    /// <summary>Аутентификация в кластере уже выполнена этим клиентом (явно или неявно).</summary>
    public bool IsClusterAuthenticated(Guid clusterId) => _clusterAuth.ContainsKey(clusterId);

    public int EndpointVersion => _connection.EndpointVersion;

    // ---------- Агент ----------

    public async Task<string> GetAgentVersionAsync(CancellationToken ct = default)
    {
        var response = await InvokeAsync(RasMessageType.GetAgentVersionRequest, null, RasMessageType.GetAgentVersionResponse, ct);
        return new RasReader(response.Body).ReadString();
    }

    public async Task AuthenticateAgentAsync(RasCredentials credentials, CancellationToken ct = default)
    {
        await InvokeAsync(RasMessageType.AuthenticateAgentRequest, w => WriteAgentAuth(w, credentials), null, ct);
        _agentCredentials = credentials;
    }

    public async Task<IReadOnlyList<AdminInfo>> GetAgentAdminsAsync(CancellationToken ct = default)
    {
        await EnsureAgentAuthAsync(ct);
        var response = await InvokeAsync(RasMessageType.GetAgentAdminsRequest, null, RasMessageType.GetAgentAdminsResponse, ct);
        return ReadList(response, RasSerializer.ReadAdmin);
    }

    // ---------- Кластеры ----------

    public async Task<IReadOnlyList<ClusterInfo>> GetClustersAsync(CancellationToken ct = default)
    {
        var response = await InvokeAsync(RasMessageType.GetClustersRequest, null, RasMessageType.GetClustersResponse, ct);
        return ReadList(response, RasSerializer.ReadCluster);
    }

    public async Task<ClusterInfo> GetClusterAsync(Guid clusterId, CancellationToken ct = default)
    {
        await EnsureClusterAuthAsync(clusterId, ct);
        var response = await InvokeAsync(RasMessageType.GetClusterInfoRequest, w => w.WriteUuid(clusterId), RasMessageType.GetClusterInfoResponse, ct);
        return ReadSingle(response, RasSerializer.ReadCluster);
    }

    /// <summary>Регистрирует кластер (Id = Guid.Empty) или изменяет существующий. Требует аутентификации агента.</summary>
    public async Task<Guid> RegisterClusterAsync(ClusterInfo cluster, CancellationToken ct = default)
    {
        await EnsureAgentAuthAsync(ct);
        int version = await CurrentVersionAsync(ct);
        var response = await InvokeAsync(RasMessageType.RegClusterRequest,
            w => RasSerializer.WriteCluster(w, cluster, version), RasMessageType.RegClusterResponse, ct);
        return new RasReader(response.Body).ReadUuid();
    }

    public async Task UnregisterClusterAsync(Guid clusterId, CancellationToken ct = default)
    {
        await EnsureAgentAuthAsync(ct);
        await EnsureClusterAuthAsync(clusterId, ct);
        await InvokeAsync(RasMessageType.UnregClusterRequest, w => w.WriteUuid(clusterId), null, ct);
        _clusterAuth.TryRemove(clusterId, out _);
        _infobaseAuth.TryRemove(clusterId, out _);
    }

    /// <summary>Аутентификация администратора кластера; запоминается и повторяется после переподключения.</summary>
    public async Task AuthenticateClusterAsync(Guid clusterId, RasCredentials credentials, CancellationToken ct = default)
    {
        var gate = ClusterGate(clusterId);
        await gate.WaitAsync(ct);
        try
        {
            await InvokeAsync(RasMessageType.AuthenticateClusterRequest, w => WriteClusterAuth(w, clusterId, credentials), null, ct);
            _clusterAuth[clusterId] = credentials;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Добавляет учётные данные администратора ИБ к контексту соединения (как --infobase-user у rac).</summary>
    public async Task AuthenticateInfobaseAsync(Guid clusterId, RasCredentials credentials, CancellationToken ct = default)
    {
        await EnsureClusterAuthAsync(clusterId, ct);
        await InvokeAsync(RasMessageType.AddInfobaseAuthenticationRequest, w => WriteClusterAuth(w, clusterId, credentials), null, ct);
        // Ключ — пара логин/пароль: у разных баз может быть одноимённый администратор с разными паролями.
        _infobaseAuth.GetOrAdd(clusterId, _ => new())[credentials] = 0;
    }

    public async Task<IReadOnlyList<AdminInfo>> GetClusterAdminsAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetClusterAdminsRequest, w => w.WriteUuid(clusterId), RasMessageType.GetClusterAdminsResponse, ct);
        return ReadList(response, RasSerializer.ReadAdmin);
    }

    public async Task RegisterClusterAdminAsync(Guid clusterId, AdminInfo admin, CancellationToken ct = default)
    {
        int version = await CurrentVersionAsync(ct);
        await ClusterCallAsync(clusterId, RasMessageType.RegClusterAdminRequest, w =>
        {
            w.WriteUuid(clusterId);
            RasSerializer.WriteAdmin(w, admin, version);
        }, null, ct);
    }

    public Task UnregisterClusterAdminAsync(Guid clusterId, string adminName, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.UnregClusterAdminRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteString(adminName);
        }, null, ct);

    // ---------- Менеджеры, серверы, процессы, сервисы ----------

    public async Task<IReadOnlyList<ClusterManagerInfo>> GetManagersAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetClusterManagersRequest, w => w.WriteUuid(clusterId), RasMessageType.GetClusterManagersResponse, ct);
        return ReadList(response, RasSerializer.ReadManager);
    }

    public async Task<IReadOnlyList<WorkingServerInfo>> GetWorkingServersAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetWorkingServersRequest, w => w.WriteUuid(clusterId), RasMessageType.GetWorkingServersResponse, ct);
        return ReadList(response, RasSerializer.ReadWorkingServer);
    }

    public async Task<WorkingServerInfo> GetWorkingServerAsync(Guid clusterId, Guid serverId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetWorkingServerInfoRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(serverId);
        }, RasMessageType.GetWorkingServerInfoResponse, ct);
        return ReadSingle(response, RasSerializer.ReadWorkingServer);
    }

    /// <summary>Регистрирует рабочий сервер (Id = Guid.Empty) или изменяет существующий.</summary>
    public async Task<Guid> RegisterWorkingServerAsync(Guid clusterId, WorkingServerInfo server, CancellationToken ct = default)
    {
        int version = await CurrentVersionAsync(ct);
        var response = await ClusterCallAsync(clusterId, RasMessageType.RegWorkingServerRequest, w =>
        {
            w.WriteUuid(clusterId);
            RasSerializer.WriteWorkingServer(w, server, version);
        }, RasMessageType.RegWorkingServerResponse, ct);
        return new RasReader(response.Body).ReadUuid();
    }

    public Task UnregisterWorkingServerAsync(Guid clusterId, Guid serverId, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.UnregWorkingServerRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(serverId);
        }, null, ct);

    public async Task<IReadOnlyList<WorkingProcessInfo>> GetWorkingProcessesAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetWorkingProcessesRequest, w => w.WriteUuid(clusterId), RasMessageType.GetWorkingProcessesResponse, ct);
        return ReadList(response, RasSerializer.ReadWorkingProcess);
    }

    public async Task<IReadOnlyList<WorkingProcessInfo>> GetServerWorkingProcessesAsync(Guid clusterId, Guid serverId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetServerWorkingProcessesRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(serverId);
        }, RasMessageType.GetServerWorkingProcessesResponse, ct);
        return ReadList(response, RasSerializer.ReadWorkingProcess);
    }

    public async Task<IReadOnlyList<ClusterServiceInfo>> GetServicesAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetClusterServicesRequest, w => w.WriteUuid(clusterId), RasMessageType.GetClusterServicesResponse, ct);
        return ReadList(response, RasSerializer.ReadService);
    }

    // ---------- Информационные базы ----------

    public async Task<IReadOnlyList<InfobaseSummary>> GetInfobasesAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetInfobasesShortRequest, w => w.WriteUuid(clusterId), RasMessageType.GetInfobasesShortResponse, ct);
        return ReadList(response, RasSerializer.ReadInfobaseSummary);
    }

    /// <summary>Полная карточка ИБ. Для баз с администраторами нужен <see cref="AuthenticateInfobaseAsync"/>.</summary>
    public async Task<InfobaseInfo> GetInfobaseAsync(Guid clusterId, Guid infobaseId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetInfobaseInfoRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(infobaseId);
        }, RasMessageType.GetInfobaseInfoResponse, ct);
        return ReadSingle(response, RasSerializer.ReadInfobase);
    }

    public async Task<Guid> CreateInfobaseAsync(Guid clusterId, InfobaseInfo infobase, InfobaseCreateMode mode, CancellationToken ct = default)
    {
        int version = await CurrentVersionAsync(ct);
        var response = await ClusterCallAsync(clusterId, RasMessageType.CreateInfobaseRequest, w =>
        {
            w.WriteUuid(clusterId);
            RasSerializer.WriteInfobase(w, infobase, version);
            w.WriteInt((int)mode);
        }, RasMessageType.CreateInfobaseResponse, ct);
        return new RasReader(response.Body).ReadUuid();
    }

    public async Task UpdateInfobaseAsync(Guid clusterId, InfobaseInfo infobase, CancellationToken ct = default)
    {
        int version = await CurrentVersionAsync(ct);
        await ClusterCallAsync(clusterId, RasMessageType.UpdateInfobaseRequest, w =>
        {
            w.WriteUuid(clusterId);
            RasSerializer.WriteInfobase(w, infobase, version);
        }, null, ct);
    }

    public async Task UpdateInfobaseSummaryAsync(Guid clusterId, InfobaseSummary summary, CancellationToken ct = default)
    {
        int version = await CurrentVersionAsync(ct);
        await ClusterCallAsync(clusterId, RasMessageType.UpdateInfobaseShortRequest, w =>
        {
            w.WriteUuid(clusterId);
            RasSerializer.WriteInfobaseSummary(w, summary, version);
        }, null, ct);
    }

    public Task DropInfobaseAsync(Guid clusterId, Guid infobaseId, InfobaseDropMode mode, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.DropInfobaseRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(infobaseId);
            w.WriteInt((int)mode);
        }, null, ct);

    // ---------- Соединения ----------

    public async Task<IReadOnlyList<ConnectionInfo>> GetConnectionsAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetConnectionsShortRequest, w => w.WriteUuid(clusterId), RasMessageType.GetConnectionsShortResponse, ct);
        return ReadList(response, RasSerializer.ReadConnection);
    }

    public async Task<IReadOnlyList<ConnectionInfo>> GetInfobaseConnectionsAsync(Guid clusterId, Guid infobaseId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetInfobaseConnectionsShortRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(infobaseId);
        }, RasMessageType.GetInfobaseConnectionsShortResponse, ct);
        return ReadList(response, RasSerializer.ReadConnection);
    }

    public Task DisconnectAsync(Guid clusterId, Guid processId, Guid connectionId, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.DisconnectRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(processId);
            w.WriteUuid(connectionId);
        }, null, ct);

    // ---------- Сеансы ----------

    public async Task<IReadOnlyList<SessionInfo>> GetSessionsAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetSessionsRequest, w => w.WriteUuid(clusterId), RasMessageType.GetSessionsResponse, ct);
        return ReadList(response, RasSerializer.ReadSession);
    }

    public async Task<IReadOnlyList<SessionInfo>> GetInfobaseSessionsAsync(Guid clusterId, Guid infobaseId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetInfobaseSessionsRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(infobaseId);
        }, RasMessageType.GetInfobaseSessionsResponse, ct);
        return ReadList(response, RasSerializer.ReadSession);
    }

    public async Task<SessionInfo> GetSessionAsync(Guid clusterId, Guid sessionId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetSessionInfoRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(sessionId);
        }, RasMessageType.GetSessionInfoResponse, ct);
        return ReadSingle(response, RasSerializer.ReadSession);
    }

    public Task TerminateSessionAsync(Guid clusterId, Guid sessionId, string message, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.TerminateSessionRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(sessionId);
            w.WriteString(message);
        }, null, ct);

    // ---------- Блокировки ----------

    public async Task<IReadOnlyList<LockInfo>> GetLocksAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetLocksRequest, w => w.WriteUuid(clusterId), RasMessageType.GetLocksResponse, ct);
        return ReadList(response, RasSerializer.ReadLock);
    }

    public async Task<IReadOnlyList<LockInfo>> GetInfobaseLocksAsync(Guid clusterId, Guid infobaseId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetInfobaseLocksRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(infobaseId);
        }, RasMessageType.GetInfobaseLocksResponse, ct);
        return ReadList(response, RasSerializer.ReadLock);
    }

    public async Task<IReadOnlyList<LockInfo>> GetSessionLocksAsync(Guid clusterId, Guid infobaseId, Guid sessionId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetSessionLocksRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(infobaseId);
            w.WriteUuid(sessionId);
        }, RasMessageType.GetSessionLocksResponse, ct);
        return ReadList(response, RasSerializer.ReadLock);
    }

    /// <summary>Прерывает текущий серверный вызов сеанса; сеанс остаётся, пользователь видит сообщение.</summary>
    public Task InterruptCurrentServerCallAsync(Guid clusterId, Guid sessionId, string message, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.InterruptCurrentServerCallRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(sessionId);
            w.WriteString(message);
        }, null, ct);

    // ---------- Требования назначения функциональности ----------

    public async Task<IReadOnlyList<AssignmentRuleInfo>> GetAssignmentRulesAsync(Guid clusterId, Guid serverId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetAssignmentRulesRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(serverId);
        }, RasMessageType.GetAssignmentRulesResponse, ct);
        return ReadList(response, RasSerializer.ReadAssignmentRule);
    }

    public async Task<AssignmentRuleInfo> GetAssignmentRuleAsync(Guid clusterId, Guid serverId, Guid ruleId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetAssignmentRuleInfoRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(serverId);
            w.WriteUuid(ruleId);
        }, RasMessageType.GetAssignmentRuleInfoResponse, ct);
        return ReadSingle(response, RasSerializer.ReadAssignmentRule);
    }

    /// <summary>
    /// Создаёт требование (Id = Guid.Empty) или изменяет существующее.
    /// <paramref name="position"/> — место в списке требований сервера (с 0); -1 — не менять положение.
    /// </summary>
    public async Task<Guid> RegisterAssignmentRuleAsync(Guid clusterId, Guid serverId, AssignmentRuleInfo rule, int position, CancellationToken ct = default)
    {
        int version = await CurrentVersionAsync(ct);
        var response = await ClusterCallAsync(clusterId, RasMessageType.RegAssignmentRuleRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(serverId);
            RasSerializer.WriteAssignmentRule(w, rule, version);
            w.WriteInt(position);
        }, RasMessageType.RegAssignmentRuleResponse, ct);
        return new RasReader(response.Body).ReadUuid();
    }

    public Task UnregisterAssignmentRuleAsync(Guid clusterId, Guid serverId, Guid ruleId, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.UnregAssignmentRuleRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteUuid(serverId);
            w.WriteUuid(ruleId);
        }, null, ct);

    public Task ApplyAssignmentRulesAsync(Guid clusterId, AssignmentApplyMode mode, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.ApplyAssignmentRulesRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteInt((int)mode);
        }, null, ct);

    // ---------- Профили безопасности ----------

    public async Task<IReadOnlyList<SecurityProfileInfo>> GetSecurityProfilesAsync(Guid clusterId, CancellationToken ct = default)
    {
        var response = await ClusterCallAsync(clusterId, RasMessageType.GetSecurityProfilesRequest, w => w.WriteUuid(clusterId), RasMessageType.GetSecurityProfilesResponse, ct);
        return ReadList(response, RasSerializer.ReadSecurityProfile);
    }

    /// <summary>Создаёт профиль или, если профиль с таким именем есть, изменяет его.</summary>
    public async Task CreateSecurityProfileAsync(Guid clusterId, SecurityProfileInfo profile, CancellationToken ct = default)
    {
        int version = await CurrentVersionAsync(ct);
        await ClusterCallAsync(clusterId, RasMessageType.CreateSecurityProfileRequest, w =>
        {
            w.WriteUuid(clusterId);
            RasSerializer.WriteSecurityProfile(w, profile, version);
        }, null, ct);
    }

    public Task DropSecurityProfileAsync(Guid clusterId, string name, CancellationToken ct = default) =>
        ClusterCallAsync(clusterId, RasMessageType.DropSecurityProfileRequest, w =>
        {
            w.WriteUuid(clusterId);
            w.WriteString(name);
        }, null, ct);

    // ---------- Внутреннее ----------

    private Task<RasResponse> InvokeAsync(RasMessageType request, Action<RasWriter>? body, RasMessageType? response, CancellationToken ct) =>
        _connection.InvokeAsync(request, body, response, ct);

    private async Task<RasResponse> ClusterCallAsync(Guid clusterId, RasMessageType request, Action<RasWriter> body, RasMessageType? response, CancellationToken ct)
    {
        await EnsureClusterAuthAsync(clusterId, ct);
        return await InvokeAsync(request, body, response, ct);
    }

    private async Task<int> CurrentVersionAsync(CancellationToken ct)
    {
        await _connection.EnsureConnectedAsync(ct);
        return _connection.EndpointVersion;
    }

    /// <summary>
    /// Если к кластеру ещё не обращались — неявная (пустая) аутентификация, как у rac.
    /// Под тем же шлюзом, что и явная, чтобы пустая не отправилась после настоящей и не затёрла её.
    /// После переподключения аутентификацию восстанавливает <see cref="ReplayAuthenticationAsync"/>.
    /// </summary>
    private async Task EnsureClusterAuthAsync(Guid clusterId, CancellationToken ct)
    {
        if (_clusterAuth.ContainsKey(clusterId))
        {
            return;
        }

        var gate = ClusterGate(clusterId);
        await gate.WaitAsync(ct);
        try
        {
            if (_clusterAuth.ContainsKey(clusterId))
            {
                return;
            }
            await InvokeAsync(RasMessageType.AuthenticateClusterRequest, w => WriteClusterAuth(w, clusterId, RasCredentials.Empty), null, ct);
            _clusterAuth.TryAdd(clusterId, RasCredentials.Empty);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task EnsureAgentAuthAsync(CancellationToken ct)
    {
        if (_agentCredentials is null)
        {
            await AuthenticateAgentAsync(RasCredentials.Empty, ct);
        }
    }

    /// <summary>Повтор всех известных аутентификаций в новом соединении (вызывается соединением под его блокировкой).</summary>
    private async Task ReplayAuthenticationAsync(Func<RasMessageType, Action<RasWriter>, Task> send, CancellationToken ct)
    {
        if (_agentCredentials is { } agent)
        {
            await TryReplayAsync(send(RasMessageType.AuthenticateAgentRequest, w => WriteAgentAuth(w, agent)));
        }
        foreach (var (clusterId, credentials) in _clusterAuth)
        {
            ct.ThrowIfCancellationRequested();
            await TryReplayAsync(send(RasMessageType.AuthenticateClusterRequest, w => WriteClusterAuth(w, clusterId, credentials)));
            if (_infobaseAuth.TryGetValue(clusterId, out var infobaseCredentials))
            {
                foreach (var item in infobaseCredentials.Keys)
                {
                    await TryReplayAsync(send(RasMessageType.AddInfobaseAuthenticationRequest, w => WriteClusterAuth(w, clusterId, item)));
                }
            }
        }

        // Отказ сервера (например, пароль сменили) не мешает остальным: ошибку увидит следующий запрос к этому кластеру.
        static async Task TryReplayAsync(Task request)
        {
            try
            {
                await request;
            }
            catch (RasServerException)
            {
            }
        }
    }

    private SemaphoreSlim ClusterGate(Guid clusterId) => _clusterGates.GetOrAdd(clusterId, _ => new SemaphoreSlim(1, 1));

    private static void WriteAgentAuth(RasWriter w, RasCredentials credentials)
    {
        w.WriteString(credentials.User);
        w.WriteString(credentials.Password);
    }

    private static void WriteClusterAuth(RasWriter w, Guid clusterId, RasCredentials credentials)
    {
        w.WriteUuid(clusterId);
        w.WriteString(credentials.User);
        w.WriteString(credentials.Password);
    }

    private static List<T> ReadList<T>(RasResponse response, RasReadFunc<T> read)
    {
        var reader = new RasReader(response.Body);
        return RasSerializer.ReadList(ref reader, response.Version, read);
    }

    private static T ReadSingle<T>(RasResponse response, RasReadFunc<T> read)
    {
        var reader = new RasReader(response.Body);
        return read(ref reader, response.Version);
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
