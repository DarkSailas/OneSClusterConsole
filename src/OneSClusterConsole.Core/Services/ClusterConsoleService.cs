using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Core.Services;

public sealed class ClusterConsoleService(
    IServerRegistry registry,
    IRasClientPool pool,
    ICredentialStore credentials,
    IAuditLog audit,
    IOptions<ConsoleConfig> options,
    ILogger<ClusterConsoleService> logger,
    IClusterAliasService? clusterAliases = null,
    ISqlHostResolver? sqlHostResolver = null,
    IDbmsCheckService? dbmsChecker = null,
    IClientProcessManager? clientProcesses = null) : IClusterConsoleService
{
    private readonly int _maxParallelServers = Math.Max(1, options.Value.Ras.MaxParallelServers);

    // Учётные данные по умолчанию (например, demo_admin): пробуются автоматически и наружу не отдаются.
    private readonly RasCredentials? _defaults = options.Value.DefaultCredentials is { IsConfigured: true } d
        ? new RasCredentials(d.User.Trim(), d.Password)
        : null;

    // Имена кластеров для правил доступа по имени; заполняется при загрузке дерева.
    private readonly ConcurrentDictionary<(string ServerKey, Guid ClusterId), string> _clusterNames = new();

    // ---------- Дерево ----------

    public async Task<IReadOnlyList<ServerNode>> GetTreeAsync(ConsoleUser user, CancellationToken ct = default)
    {
        // Каждый видит только серверы, на которые у него есть хотя бы роль наблюдателя.
        var servers = (await registry.GetAllAsync(ct).ConfigureAwait(false))
            .Where(s => user.RoleFor(s) >= ConsoleRole.Viewer)
            .ToList();
        using var throttle = new SemaphoreSlim(_maxParallelServers);
        var tasks = servers.Select(async server =>
        {
            await throttle.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await LoadServerNodeAsync(user, server, ct).ConfigureAwait(false);
            }
            finally
            {
                throttle.Release();
            }
        });
        var nodes = await Task.WhenAll(tasks).ConfigureAwait(false);
        return nodes.Where(node => node.Role >= ConsoleRole.Viewer || node.Clusters.Count > 0).ToList();
    }

    public async Task<ServerNode> GetServerNodeAsync(ConsoleUser user, string serverKey, CancellationToken ct = default)
    {
        var server = await AuthorizeAsync(user, serverKey, ConsoleRole.Viewer, ct).ConfigureAwait(false);
        var node = await LoadServerNodeAsync(user, server, ct).ConfigureAwait(false);
        if (node.Role < ConsoleRole.Viewer && node.Clusters.Count == 0)
            throw new UnauthorizedAccessException("Нет доступа к кластерам на этом сервере.");
        return node;
    }

    private async Task<ServerNode> LoadServerNodeAsync(ConsoleUser user, RasServerEntry server, CancellationToken ct)
    {
        var client = pool.Get(user, server).Client;
        try
        {
            var clusters = await client.GetClustersAsync(ct).ConfigureAwait(false);
            string? version = null;
            try
            {
                version = await client.GetAgentVersionAsync(ct).ConfigureAwait(false);
            }
            catch (RasServerException ex)
            {
                logger.LogDebug(ex, "RAS {Server}: версия агента недоступна", server.Key);
            }

            var aliases = clusterAliases is not null
                ? await clusterAliases.GetAllAsync(ct).ConfigureAwait(false)
                : null;

            var nodes = new List<ClusterNode>(clusters.Count);
            foreach (var cluster in clusters)
            {
                string? alias = aliases is not null && aliases.TryGetValue(cluster.Id, out var entry) ? entry.Alias : null;
                _clusterNames[(server.Key, cluster.Id)] = cluster.Name;
                var fullRole = user.RoleForCluster(server, cluster.Id, cluster.Name, alias);
                var role = user.RoleForCluster(server, cluster.Id, cluster.Name, alias, includeInfobaseRules: true);
                if (role < ConsoleRole.Viewer)
                {
                    continue;
                }
                bool saved = await credentials.GetAsync(user, new CredentialKey(server.Key, CredentialScope.Cluster, cluster.Id), ct).ConfigureAwait(false) is not null;
                var operatorInfobases = user.Scopes?.Where(scope => scope.Role >= ConsoleRole.Operator
                        && scope.InfobaseId.HasValue && scope.Matches(server) && scope.MatchesCluster(cluster.Id, cluster.Name, alias))
                    .Select(scope => scope.InfobaseId!.Value).Distinct().ToArray();
                nodes.Add(new ClusterNode(cluster.Id, cluster.Name, cluster.Host, cluster.Port, saved, alias,
                    fullRole < ConsoleRole.Viewer ? ConsoleRole.Viewer : fullRole, fullRole < ConsoleRole.Viewer, operatorInfobases, _defaults is null ? null : options.Value.DefaultCredentials.User));
            }
            return new ServerNode(server, version, client.EndpointVersion, nodes, null, user.ServerRoleFor(server));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("RAS {Server} недоступен: {Error}", server.Key, ex.Message);
            return new ServerNode(server, null, null, [], DescribeError(ex), user.ServerRoleFor(server));
        }
    }

    public async Task<ServerNode> ProbeServerAsync(RasServerEntry entry, CancellationToken ct = default)
    {
        string host = entry.Host.Trim();
        if (host.Length == 0 || host.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("Не указан или некорректен адрес сервера RAS.");
        }
        if (entry.Port is < 1 or > 65535)
        {
            throw new ArgumentException($"Некорректный порт RAS: {entry.Port}.");
        }

        var server = entry with { Host = host };
        var ras = options.Value.Ras;
        await using var client = new RasClient(host, entry.Port, new RasConnectionOptions
        {
            ConnectTimeout = TimeSpan.FromSeconds(Math.Max(1, ras.ConnectTimeoutSeconds)),
            RequestTimeout = TimeSpan.FromSeconds(Math.Clamp(ras.RequestTimeoutSeconds, 1, 10)),
        });
        try
        {
            var clusters = await client.GetClustersAsync(ct).ConfigureAwait(false);
            string? version = null;
            try
            {
                version = await client.GetAgentVersionAsync(ct).ConfigureAwait(false);
            }
            catch (RasServerException ex)
            {
                logger.LogDebug(ex, "RAS {Server}: версия агента недоступна", server.Key);
            }
            var aliases = clusterAliases is not null
                ? await clusterAliases.GetAllAsync(ct).ConfigureAwait(false)
                : null;
            return new ServerNode(server, version, client.EndpointVersion,
                [.. clusters.Select(c => new ClusterNode(c.Id, c.Name, c.Host, c.Port, false, aliases != null && aliases.TryGetValue(c.Id, out var a) ? a.Alias : null))], null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new ServerNode(server, null, null, [], DescribeError(ex));
        }
    }

    // ---------- Аутентификация ----------

    public async Task AuthenticateAsync(ConsoleUser user, CredentialKey key, RasCredentials creds, bool remember, CancellationToken ct = default)
    {
        var server = key.Scope == CredentialScope.Agent
            ? await AuthorizeAsync(user, key.ServerKey, ConsoleRole.Admin, ct).ConfigureAwait(false)
            : await AuthorizeClusterAsync(user, key.ServerKey, key.ClusterId, ConsoleRole.Viewer, ct,
                includeInfobaseRules: key.Scope == CredentialScope.Cluster,
                infobaseId: key.Scope == CredentialScope.Infobase ? key.InfobaseId : null).ConfigureAwait(false);
        var pooled = pool.Get(user, server);
        var client = pooled.Client;

        try
        {
            switch (key.Scope)
            {
                case CredentialScope.Agent:
                    await client.AuthenticateAgentAsync(creds, ct).ConfigureAwait(false);
                    await client.GetAgentAdminsAsync(ct).ConfigureAwait(false); // проверка: без прав агент откажет
                    pooled.AgentCredentialsApplied = true;
                    break;

                case CredentialScope.Cluster:
                    // RAS проверяет пароль администратора кластера сразу при аутентификации.
                    await client.AuthenticateClusterAsync(key.ClusterId, creds, ct).ConfigureAwait(false);
                    await client.GetClusterAdminsAsync(key.ClusterId, ct).ConfigureAwait(false);
                    break;

                case CredentialScope.Infobase:
                    await ApplySavedCredentialsAsync(user, server, pooled, key.ClusterId, ct).ConfigureAwait(false);
                    await client.AuthenticateInfobaseAsync(key.ClusterId, creds, ct).ConfigureAwait(false);
                    await client.GetInfobaseAsync(key.ClusterId, key.InfobaseId, ct).ConfigureAwait(false);
                    break;
            }
        }
        catch (RasServerException ex) when (ex.IsAuthenticationError)
        {
            // Неверные данные уже переданы в соединение; сбрасываем его, чтобы не сломать остальные запросы
            // этого пользователя (при следующем обращении применятся сохранённые рабочие данные).
            await pool.InvalidateAsync(user, server.Key).ConfigureAwait(false);
            await audit.WriteAsync(user, "auth", Describe(key), $"логин {creds.User}", success: false, CancellationToken.None).ConfigureAwait(false);
            throw new CredentialsRequiredException(key.Scope, ex.Message, ex);
        }

        if (remember)
        {
            await credentials.SaveAsync(user, key, creds, ct).ConfigureAwait(false);
        }
        await audit.WriteAsync(user, "auth", Describe(key), $"логин {creds.User}, сохранено: {remember}", cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task ForgetCredentialsAsync(ConsoleUser user, CredentialKey key, CancellationToken ct = default)
    {
        await credentials.RemoveAsync(user, key, ct).ConfigureAwait(false);
        // Аутентификация живёт в соединении — закрываем его, чтобы права действительно пропали.
        await pool.InvalidateAsync(user, key.ServerKey).ConfigureAwait(false);
        await audit.WriteAsync(user, "forget-credentials", Describe(key), cancellationToken: ct).ConfigureAwait(false);
    }

    // ---------- Кластер ----------

    public Task<ClusterInfo> GetClusterAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetClusterAsync(clusterId, ct), ct);

    public async Task UpdateClusterAsync(ConsoleUser user, string serverKey, ClusterInfo cluster, CancellationToken ct = default)
    {
        var server = await AuthorizeClusterAsync(user, serverKey, cluster.Id, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, "cluster-update", $"{serverKey}/{cluster.Id}", cluster.Name,
            () => RunAsync(user, serverKey, cluster.Id, CredentialScope.Agent, c => c.RegisterClusterAsync(cluster, ct), ct), ct).ConfigureAwait(false);
        // Правила доступа по имени должны сразу видеть новое имя, а не ждать перезагрузки дерева.
        _clusterNames.Clear();
        _clusterNames[(server.Key, cluster.Id)] = cluster.Name;
    }

    public async Task UnregisterClusterAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, "cluster-unregister", $"{serverKey}/{clusterId}", null,
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.UnregisterClusterAsync(clusterId, ct), ct), ct).ConfigureAwait(false);

        await credentials.RemoveAsync(user, new CredentialKey(serverKey, CredentialScope.Cluster, clusterId), ct).ConfigureAwait(false);
        _clusterNames.Clear();
        if (clusterAliases != null)
        {
            try
            {
                await clusterAliases.RemoveAsync(clusterId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Failed to remove alias for cluster {ClusterId}", clusterId);
            }
        }
    }

    public async Task<IReadOnlyDictionary<Guid, DbmsCheckResult>> CheckClusterInfobasesOnDbmsAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Viewer, ct).ConfigureAwait(false);
        var summaries = await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetInfobasesAsync(clusterId, ct), ct).ConfigureAwait(false);
        var results = new Dictionary<Guid, DbmsCheckResult>();
        if (summaries.Count == 0 || dbmsChecker == null)
            return results;

        foreach (var s in summaries)
        {
            try
            {
                var info = await RunAsync(user, serverKey, clusterId, CredentialScope.Infobase, c => c.GetInfobaseAsync(clusterId, s.Id, ct), ct).ConfigureAwait(false);
                var check = await dbmsChecker.CheckDatabaseExistsAsync(info.Dbms, info.DbServer, info.DbName, ct).ConfigureAwait(false);
                results[s.Id] = check;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                results[s.Id] = new DbmsCheckResult
                {
                    Exists = false,
                    State = "ERROR",
                    Error = ex.Message
                };
            }
        }

        return results;
    }

    public Task<IReadOnlyList<AdminInfo>> GetClusterAdminsAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, async c =>
        {
            var admins = await c.GetClusterAdminsAsync(clusterId, ct).ConfigureAwait(false);
            return (IReadOnlyList<AdminInfo>)admins.Select(a => a with { Password = "" }).ToList();
        }, ct);

    // ---------- Информационные базы ----------

    public async Task<IReadOnlyList<InfobaseSummary>> GetInfobasesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default, bool summariesOnly = false)
    {
        var summaries = await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster,
            c => c.GetInfobasesAsync(clusterId, ct), ct, includeInfobaseRules: true).ConfigureAwait(false);
        if (user.Scopes?.Any(scope => scope.InfobaseId.HasValue) == true)
        {
            var server = await FindServerAsync(serverKey, ct).ConfigureAwait(false);
            var (name, alias) = await GetClusterIdentityAsync(user, server, clusterId, ct).ConfigureAwait(false);
            summaries = summaries.Where(baseInfo =>
                user.RoleForCluster(server, clusterId, name, alias, infobaseId: baseInfo.Id) >= ConsoleRole.Viewer).ToList();
        }
        if (summariesOnly || summaries.Count == 0) return summaries;

        var enriched = new List<InfobaseSummary>(summaries.Count);
        foreach (var s in summaries)
        {
            try
            {
                var info = await RunAsync(user, serverKey, clusterId, CredentialScope.Infobase, c => c.GetInfobaseAsync(clusterId, s.Id, ct), ct, infobaseId: s.Id).ConfigureAwait(false);
                string? resolvedHost = null;
                if (sqlHostResolver != null && !string.IsNullOrWhiteSpace(info.DbServer))
                {
                    try
                    {
                        resolvedHost = await sqlHostResolver.ResolveAsync(info.DbServer, ct).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore DNS/Consul resolution errors here
                    }
                }

                enriched.Add(s with
                {
                    SessionsDeny = info.SessionsDeny,
                    ScheduledJobsDeny = info.ScheduledJobsDeny,
                    DeniedFrom = info.DeniedFrom != default ? info.DeniedFrom : null,
                    DeniedTo = info.DeniedTo != default ? info.DeniedTo : null,
                    Dbms = info.Dbms,
                    DbServer = info.DbServer,
                    DbServerHost = !string.IsNullOrWhiteSpace(resolvedHost) ? resolvedHost : null,
                    DbName = info.DbName,
                });
            }
            catch
            {
                enriched.Add(s);
            }
        }
        return enriched;
    }

    public async Task<InfobaseInfo> GetInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid infobaseId, CancellationToken ct = default)
    {
        var info = await RunAsync(user, serverKey, clusterId, CredentialScope.Infobase, c => c.GetInfobaseAsync(clusterId, infobaseId, ct), ct, infobaseId: infobaseId).ConfigureAwait(false);
        return await EnrichInfobaseInfoAsync(info, ct).ConfigureAwait(false);
    }

    public async Task<InfobaseInfo> UpdateInfobaseAccessAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid infobaseId, InfobaseAccessUpdate update, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Operator, ct, infobaseId: infobaseId).ConfigureAwait(false);
        string details = DescribeAccessUpdate(update);
        return await AuditedAsync(user, "infobase-access", $"{serverKey}/{clusterId}/{infobaseId}", details, () =>
            RunAsync(user, serverKey, clusterId, CredentialScope.Infobase, async c =>
            {
                var current = await c.GetInfobaseAsync(clusterId, infobaseId, ct).ConfigureAwait(false);
                var changed = current with
                {
                    Id = infobaseId,
                    SessionsDeny = update.SessionsDeny ?? current.SessionsDeny,
                    ScheduledJobsDeny = update.ScheduledJobsDeny ?? current.ScheduledJobsDeny,
                    DeniedFrom = update.DeniedFrom ?? current.DeniedFrom,
                    DeniedTo = update.DeniedTo ?? current.DeniedTo,
                    DeniedMessage = update.DeniedMessage ?? current.DeniedMessage,
                    PermissionCode = update.PermissionCode ?? current.PermissionCode,
                    DeniedParameter = update.DeniedParameter ?? current.DeniedParameter,
                };
                await c.UpdateInfobaseAsync(clusterId, changed, ct).ConfigureAwait(false);
                var saved = await c.GetInfobaseAsync(clusterId, infobaseId, ct).ConfigureAwait(false);
                return await EnrichInfobaseInfoAsync(saved, ct).ConfigureAwait(false);
            }, ct, infobaseId: infobaseId), ct).ConfigureAwait(false);
    }

    public async Task<InfobaseInfo> UpdateInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, InfobaseInfo infobase, CancellationToken ct = default, bool force = false)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        return await AuditedAsync(user, force ? "infobase-update-force" : "infobase-update", $"{serverKey}/{clusterId}/{infobase.Id}", infobase.Name, () =>
            RunAsync(user, serverKey, clusterId, CredentialScope.Infobase, async c =>
            {
                var current = await c.GetInfobaseAsync(clusterId, infobase.Id, ct).ConfigureAwait(false);
                var changed = infobase with
                {
                    DbPassword = string.IsNullOrEmpty(infobase.DbPassword) ? current.DbPassword : infobase.DbPassword,
                    DbServerHost = current.DbServerHost,
                };
                if (changed == current)
                {
                    return await EnrichInfobaseInfoAsync(current, ct).ConfigureAwait(false);
                }

                var summary = new InfobaseSummary { Id = changed.Id, Name = changed.Name, Description = changed.Description };
                var onlySummaryChanged = changed == (current with { Name = changed.Name, Description = changed.Description });
                Task SaveAsync() => onlySummaryChanged
                    ? c.UpdateInfobaseSummaryAsync(clusterId, summary, ct)
                    : c.UpdateInfobaseAsync(clusterId, changed, ct);

                try
                {
                    await SaveAsync().ConfigureAwait(false);
                }
                catch (RasServerException ex) when (force && ex.HasActiveInfobaseConnections)
                {
                    var sessions = await c.GetSessionsAsync(clusterId, ct).ConfigureAwait(false);
                    foreach (var session in sessions.Where(session => session.InfobaseId == changed.Id))
                    {
                        await c.TerminateSessionAsync(clusterId, session.Id, "Сеанс завершён для изменения свойств базы.", ct).ConfigureAwait(false);
                    }

                    var connections = await c.GetConnectionsAsync(clusterId, ct).ConfigureAwait(false);
                    foreach (var connection in connections.Where(connection => connection.InfobaseId == changed.Id))
                    {
                        await c.DisconnectAsync(clusterId, connection.ProcessId, connection.Id, ct).ConfigureAwait(false);
                    }

                    await SaveAsync().ConfigureAwait(false);
                }
                var saved = await c.GetInfobaseAsync(clusterId, infobase.Id, ct).ConfigureAwait(false);
                return await EnrichInfobaseInfoAsync(saved, ct).ConfigureAwait(false);
            }, ct), ct).ConfigureAwait(false);
    }

    private async Task<InfobaseInfo> EnrichInfobaseInfoAsync(InfobaseInfo info, CancellationToken ct)
    {
        if (sqlHostResolver == null || string.IsNullOrWhiteSpace(info.DbServer))
            return info with { DbPassword = "" };

        try
        {
            string host = await sqlHostResolver.ResolveAsync(info.DbServer, ct).ConfigureAwait(false);
            return info with
            {
                DbPassword = "",
                DbServerHost = !string.IsNullOrWhiteSpace(host) ? host : null
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Failed to resolve DBMS host for {DbServer}", info.DbServer);
            return info with { DbPassword = "" };
        }
    }

    public async Task<Guid> CreateInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, InfobaseInfo infobase, InfobaseCreateMode mode, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        return await AuditedAsync(user, "infobase-create", $"{serverKey}/{clusterId}", $"{infobase.Name}, {infobase.Dbms} {infobase.DbServer}/{infobase.DbName}, режим {mode}",
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.CreateInfobaseAsync(clusterId, infobase, mode, ct), ct), ct).ConfigureAwait(false);
    }

    public async Task DropInfobaseAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid infobaseId, InfobaseDropMode mode, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, "infobase-drop", $"{serverKey}/{clusterId}/{infobaseId}", $"режим {mode}",
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Infobase, c => c.DropInfobaseAsync(clusterId, infobaseId, mode, ct), ct), ct).ConfigureAwait(false);
    }

    // ---------- Сеансы, соединения, блокировки ----------

    public Task<IReadOnlyList<SessionInfo>> GetSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? infobaseId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, async c =>
        {
            if (infobaseId is { } restrictedBase && user.Scopes?.Any(scope => scope.InfobaseId.HasValue) == true)
            {
                var scoped = await c.GetInfobaseSessionsAsync(clusterId, restrictedBase, ct).ConfigureAwait(false);
                return scoped.Where(session => session.InfobaseId == restrictedBase).ToList();
            }

            var sessionsTask = infobaseId is { } ib
                ? c.GetInfobaseSessionsAsync(clusterId, ib, ct)
                : c.GetSessionsAsync(clusterId, ct);
            var connectionsTask = c.GetConnectionsAsync(clusterId, ct);
            var processesTask = c.GetWorkingProcessesAsync(clusterId, ct);

            var sessions = await sessionsTask.ConfigureAwait(false);

            IReadOnlyList<ConnectionInfo>? connections = null;
            try
            {
                connections = await connectionsTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Failed to load connections for session rphost resolution");
            }

            IReadOnlyList<WorkingProcessInfo>? processes = null;
            try
            {
                processes = await processesTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Failed to load working processes for session rphost resolution");
            }

            // Map processId -> WorkingProcessInfo (Id -> info with Host, Pid, Port)
            var processMap = new Dictionary<Guid, WorkingProcessInfo>();
            if (processes is { Count: > 0 })
            {
                foreach (var p in processes)
                {
                    if (p.Id != Guid.Empty) processMap[p.Id] = p;
                }
            }

            // Connection mappings
            var connById = new Dictionary<Guid, Guid>();
            var connBySessionNumber = new Dictionary<int, Guid>();
            var connByIbAndHost = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

            if (connections is { Count: > 0 })
            {
                foreach (var conn in connections)
                {
                    if (conn.ProcessId != Guid.Empty)
                    {
                        if (conn.Id != Guid.Empty) connById[conn.Id] = conn.ProcessId;
                        if (conn.SessionNumber > 0) connBySessionNumber[conn.SessionNumber] = conn.ProcessId;
                        if (conn.InfobaseId != Guid.Empty && !string.IsNullOrWhiteSpace(conn.Host))
                        {
                            var key = $"{conn.InfobaseId}_{conn.Host.Trim().ToLowerInvariant()}";
                            connByIbAndHost[key] = conn.ProcessId;
                        }
                    }
                }
            }

            WorkingProcessInfo? defaultProc = processes is { Count: > 0 }
                ? (processes.FirstOrDefault(p => p.Running == 1) ?? processes[0])
                : null;
            Guid defaultProcessId = defaultProc?.Id ?? Guid.Empty;
            string clusterHostFallback = defaultProc?.Host ?? (serverKey.Contains(':') ? serverKey.Split(':')[0] : serverKey);
            string defaultServerHost = !string.IsNullOrEmpty(clusterHostFallback) ? clusterHostFallback : "";

            var enriched = new List<SessionInfo>(sessions.Count);
            foreach (var s in sessions)
            {
                Guid resolvedProcessId = Guid.Empty;
                string resolvedAppServer = "";

                if (s.ProcessId != Guid.Empty && processMap.TryGetValue(s.ProcessId, out var directProc))
                {
                    resolvedProcessId = s.ProcessId;
                    resolvedAppServer = directProc.Host;
                }
                else if (s.ConnectionId != Guid.Empty && connById.TryGetValue(s.ConnectionId, out var pidFromConn) && processMap.TryGetValue(pidFromConn, out var proc1))
                {
                    resolvedProcessId = pidFromConn;
                    resolvedAppServer = proc1.Host;
                }
                else if (connBySessionNumber.TryGetValue(s.Number, out var pidFromNum) && processMap.TryGetValue(pidFromNum, out var proc2))
                {
                    resolvedProcessId = pidFromNum;
                    resolvedAppServer = proc2.Host;
                }
                else if (s.InfobaseId != Guid.Empty && !string.IsNullOrWhiteSpace(s.Host) &&
                         connByIbAndHost.TryGetValue($"{s.InfobaseId}_{s.Host.Trim().ToLowerInvariant()}", out var pidFromIbHost) &&
                         processMap.TryGetValue(pidFromIbHost, out var proc3))
                {
                    resolvedProcessId = pidFromIbHost;
                    resolvedAppServer = proc3.Host;
                }

                if (resolvedProcessId == Guid.Empty && defaultProcessId != Guid.Empty)
                {
                    resolvedProcessId = defaultProcessId;
                }

                if (string.IsNullOrEmpty(resolvedAppServer) && !string.IsNullOrEmpty(defaultServerHost))
                {
                    resolvedAppServer = defaultServerHost;
                }

                enriched.Add(s with
                {
                    ProcessId = resolvedProcessId != Guid.Empty ? resolvedProcessId : s.ProcessId,
                    AppServerHost = !string.IsNullOrEmpty(resolvedAppServer) ? resolvedAppServer : s.AppServerHost
                });
            }
            return (IReadOnlyList<SessionInfo>)enriched;
        }, ct, infobaseId: infobaseId);

    public Task<int> TerminateSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<Guid> sessionIds, string message, CancellationToken ct = default, Guid? infobaseId = null) =>
        ForEachSessionAsync(user, serverKey, clusterId, sessionIds, message, "session-terminate",
            (c, sessionId) => c.TerminateSessionAsync(clusterId, sessionId, message, ct), ct, infobaseId);

    public Task<int> InterruptSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<Guid> sessionIds, string message, CancellationToken ct = default, Guid? infobaseId = null) =>
        ForEachSessionAsync(user, serverKey, clusterId, sessionIds, message, "session-interrupt",
            (c, sessionId) => c.InterruptCurrentServerCallAsync(clusterId, sessionId, message, ct), ct, infobaseId);

    /// <summary>Действие над несколькими сеансами: ошибка по одному сеансу не останавливает остальные.</summary>
    private async Task<int> ForEachSessionAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<Guid> sessionIds, string message,
        string action, Func<RasClient, Guid, Task> invoke, CancellationToken ct, Guid? infobaseId)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Operator, ct, infobaseId: infobaseId).ConfigureAwait(false);
        if (infobaseId is { } target)
        {
            var sessions = await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster,
                client => client.GetInfobaseSessionsAsync(clusterId, target, ct), ct, infobaseId: target).ConfigureAwait(false);
            var allowed = sessions.Where(session => session.InfobaseId == target).Select(session => session.Id).ToHashSet();
            if (sessionIds.Any(id => !allowed.Contains(id)))
                throw new UnauthorizedAccessException("Один из сеансов недоступен в выбранной базе. Обновите список.");
        }

        int done = 0;
        Exception? firstError = null;
        foreach (var sessionId in sessionIds.Distinct())
        {
            try
            {
                await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, async c =>
                {
                    await invoke(c, sessionId).ConfigureAwait(false);
                    return true;
                }, ct, infobaseId: infobaseId).ConfigureAwait(false);
                done++;
                await audit.WriteAsync(user, action, $"{serverKey}/{clusterId}/{sessionId}", message, cancellationToken: ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is RasServerException or CredentialsRequiredException)
            {
                firstError ??= ex;
                await audit.WriteAsync(user, action, $"{serverKey}/{clusterId}/{sessionId}", ex.Message, success: false, ct).ConfigureAwait(false);
                if (ex is CredentialsRequiredException)
                {
                    throw;
                }
            }
        }

        if (done == 0 && firstError is not null)
        {
            throw firstError;
        }
        return done;
    }

    // ---------- Клиенты на компьютерах пользователей ----------

    public async Task<IReadOnlyList<ClientKillPlanItem>> GetClientKillPlanAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<Guid> sessionIds, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        var plan = await BuildClientPlanAsync(user, serverKey, clusterId, sessionIds, ct).ConfigureAwait(false);
        return plan.Select(p => p.Item).ToList();
    }

    public async Task<IReadOnlyList<ClientKillResult>> KillClientSessionsAsync(ConsoleUser user, string serverKey, Guid clusterId, IReadOnlyList<ClientKillTarget> targets,
        bool clearCache, string message, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        var manager = clientProcesses ?? throw new InvalidOperationException("Завершение клиентов на компьютерах не настроено.");

        // План строится заново: между предпросмотром и подтверждением сеанс или процесс могли смениться.
        var confirmed = targets.GroupBy(t => t.SessionId).ToDictionary(g => g.Key, g => g.First().ProcessId);
        var plan = await BuildClientPlanAsync(user, serverKey, clusterId, confirmed.Keys.ToList(), ct).ConfigureAwait(false);

        var results = new List<ClientKillResult>(plan.Count);
        var killedOwners = new List<(int Index, string Host, string Sid)>();
        foreach (var (item, process) in plan)
        {
            ct.ThrowIfCancellationRequested();
            var result = new ClientKillResult
            {
                SessionId = item.SessionId,
                SessionNumber = item.SessionNumber,
                UserName = item.UserName,
                Host = item.Host,
                ProcessId = item.ProcessId,
            };
            string target = $"{serverKey}/{clusterId}/{item.SessionId}";
            if (item.Status != ClientKillStatus.Ready || process is null || process.ProcessId != confirmed[item.SessionId])
            {
                results.Add(result with
                {
                    Message = item.Status == ClientKillStatus.Ready
                        ? "Процесс сменился после предпросмотра — ничего не сделано, повторите предпросмотр."
                        : $"Ничего не сделано: {item.Reason}",
                });
                continue;
            }

            string details = $"{item.Host}: {process.Name} PID {process.ProcessId}, владелец {process.Owner}";
            try
            {
                await manager.TerminateAsync(process, ct).ConfigureAwait(false);
            }
            catch (ServiceControlException ex)
            {
                await audit.WriteAsync(user, "session-client-kill", target, $"{details}: {ex.Message}", success: false, ct).ConfigureAwait(false);
                results.Add(result with { Message = ex.Message });
                continue;
            }

            // Клиент уже завершён: аудит и закрытие сеанса доводятся до конца и при отмене запроса.
            var done = CancellationToken.None;
            await audit.WriteAsync(user, "session-client-kill", target, details, cancellationToken: done).ConfigureAwait(false);

            // Сеанс в кластере закрывается и после завершения клиента: иначе он висит до таймаута и держит лицензию.
            bool terminated;
            string note;
            try
            {
                await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, async c =>
                {
                    await c.TerminateSessionAsync(clusterId, item.SessionId, message, done).ConfigureAwait(false);
                    return true;
                }, done).ConfigureAwait(false);
                await audit.WriteAsync(user, "session-terminate", target, message, cancellationToken: done).ConfigureAwait(false);
                terminated = true;
                note = "Клиент завершён, сеанс закрыт.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Чаще всего сеанс уже закрылся вместе с клиентом.
                try
                {
                    var left = await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetSessionsAsync(clusterId, done), done).ConfigureAwait(false);
                    terminated = left.All(s => s.Id != item.SessionId);
                }
                catch (Exception check) when (check is not OperationCanceledException)
                {
                    logger.LogWarning("Не удалось проверить сеанс {Session} после завершения клиента: {Error}", item.SessionId, check.Message);
                    terminated = false;
                }
                note = terminated ? "Клиент завершён, сеанс закрылся вместе с ним." : $"Клиент завершён, сеанс закрыть не удалось: {ex.Message}";
            }
            results.Add(result with { ProcessKilled = true, SessionTerminated = terminated, Message = note });
            if (clearCache)
            {
                killedOwners.Add((results.Count - 1, item.Host, process.OwnerSid));
            }
        }

        // Кэш чистится после всех завершений: два сеанса одного пользователя на одном компьютере держат кэш оба.
        foreach (var group in killedOwners.GroupBy(o => (Host: o.Host.ToLowerInvariant(), Sid: o.Sid)))
        {
            var first = group.First();
            ClientCacheClearResult cache;
            try
            {
                cache = await manager.ClearUserCacheAsync(first.Host, first.Sid, ct).ConfigureAwait(false);
            }
            catch (ServiceControlException ex)
            {
                cache = new ClientCacheClearResult(false, 0, ex.Message);
            }
            await audit.WriteAsync(user, "client-cache-clear", $"{first.Host}/{first.Sid}", cache.Message, success: cache.Cleared, ct).ConfigureAwait(false);
            foreach (var (index, _, _) in group)
            {
                results[index] = results[index] with { CacheCleared = cache.Cleared, Message = $"{results[index].Message} {cache.Message}" };
            }
        }
        return results;
    }

    /// <summary>
    /// Строки плана по выбранным сеансам. Процессы сопоставляются со всеми клиентскими сеансами кластера на том же
    /// компьютере, чтобы процесс соседнего сеанса не достался выбранному.
    /// </summary>
    private async Task<List<(ClientKillPlanItem Item, RemoteClientProcess? Process)>> BuildClientPlanAsync(ConsoleUser user, string serverKey, Guid clusterId,
        IReadOnlyList<Guid> sessionIds, CancellationToken ct)
    {
        var manager = clientProcesses ?? throw new InvalidOperationException("Завершение клиентов на компьютерах не настроено.");
        var sessions = await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetSessionsAsync(clusterId, ct), ct).ConfigureAwait(false);
        var infobases = await RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetInfobasesAsync(clusterId, ct), ct).ConfigureAwait(false);
        var infobaseNames = infobases.ToDictionary(i => i.Id, i => i.Name);
        var byId = sessions.ToDictionary(s => s.Id);
        var maxDelay = TimeSpan.FromMinutes(Math.Max(1, options.Value.Clients.MaxStartDelayMinutes));

        var selected = sessionIds.Distinct().ToList();
        var hosts = selected
            .Select(id => byId.GetValueOrDefault(id))
            .OfType<SessionInfo>()
            .Where(s => ClientProcessMatcher.IsClientApp(s.AppId) && ClientProcessMatcher.IsValidHost(s.Host))
            .Select(s => s.Host)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Компьютеры опрашиваются параллельно: недоступный ждёт таймаут WMI и не задерживает остальные.
        using var throttle = new SemaphoreSlim(8);
        var lookups = await Task.WhenAll(hosts.Select(async host =>
        {
            await throttle.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var processes = await manager.GetClientProcessesAsync(host, ct).ConfigureAwait(false);
                var hostSessions = sessions
                    .Where(s => string.Equals(s.Host, host, StringComparison.OrdinalIgnoreCase) && ClientProcessMatcher.IsClientApp(s.AppId))
                    .Select(s => new ClientSessionRef(s.Id, s.AppId, s.StartedAt, infobaseNames.GetValueOrDefault(s.InfobaseId, ""), s.UserName))
                    .ToList();
                return (Host: host, Matches: ClientProcessMatcher.Match(hostSessions, processes, maxDelay), Error: (string?)null);
            }
            catch (ServiceControlException ex)
            {
                return (Host: host, Matches: (IReadOnlyDictionary<Guid, ClientProcessMatch>?)null, Error: ex.Message);
            }
            finally
            {
                throttle.Release();
            }
        })).ConfigureAwait(false);
        var byHost = lookups.ToDictionary(l => l.Host, StringComparer.OrdinalIgnoreCase);

        var plan = new List<(ClientKillPlanItem, RemoteClientProcess?)>(selected.Count);
        foreach (var id in selected)
        {
            if (!byId.TryGetValue(id, out var session))
            {
                plan.Add((new ClientKillPlanItem { SessionId = id, Status = ClientKillStatus.NotFound, Reason = "Сеанс уже завершён." }, null));
                continue;
            }
            var item = new ClientKillPlanItem
            {
                SessionId = session.Id,
                SessionNumber = session.Number,
                UserName = session.UserName,
                AppId = session.AppId,
                Host = session.Host,
                InfobaseName = infobaseNames.GetValueOrDefault(session.InfobaseId, ""),
                SessionStartedAt = session.StartedAt,
            };
            if (!ClientProcessMatcher.IsClientApp(session.AppId))
            {
                plan.Add((item with { Status = ClientKillStatus.Skipped, Reason = "Сеанс не клиентский (служебный, фоновый, веб-клиент или конфигуратор) — на компьютере не завершается." }, null));
                continue;
            }
            if (!ClientProcessMatcher.IsValidHost(session.Host))
            {
                plan.Add((item with { Status = ClientKillStatus.Error, Reason = "Компьютер сеанса не указан или имя некорректно." }, null));
                continue;
            }
            var lookup = byHost[session.Host];
            if (lookup.Matches is null)
            {
                plan.Add((item with { Status = ClientKillStatus.Error, Reason = lookup.Error ?? "Компьютер недоступен." }, null));
                continue;
            }
            var match = lookup.Matches[session.Id];
            plan.Add((item with
            {
                Status = match.Status,
                Reason = match.Status == ClientKillStatus.NotFound
                    ? $"Не удалось обнаружить процесс {ClientProcessMatcher.ExecutableFor(session.AppId)} на хосте {session.Host} для сеанса пользователя {session.UserName}. {match.Reason}"
                    : match.Reason,
                ProcessId = match.Process?.ProcessId ?? 0,
                ProcessName = match.Process?.Name ?? "",
                ProcessStartedAt = match.Process?.CreatedAt,
                ProcessOwner = match.Process?.Owner ?? "",
            }, match.Process));
        }
        return plan;
    }

    public Task<IReadOnlyList<ConnectionInfo>> GetConnectionsAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? infobaseId, CancellationToken ct = default) =>
        RunAsync<IReadOnlyList<ConnectionInfo>>(user, serverKey, clusterId, CredentialScope.Cluster, async c =>
        {
            if (infobaseId is not { } target)
                return await c.GetConnectionsAsync(clusterId, ct).ConfigureAwait(false);
            var connections = await c.GetInfobaseConnectionsAsync(clusterId, target, ct).ConfigureAwait(false);
            return connections.Where(connection => connection.InfobaseId == target).ToList();
        }, ct, infobaseId: infobaseId);

    public async Task DisconnectAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid processId, Guid connectionId, CancellationToken ct = default, Guid? infobaseId = null)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Operator, ct, infobaseId: infobaseId).ConfigureAwait(false);
        if (infobaseId is { } target)
        {
            var connections = await GetConnectionsAsync(user, serverKey, clusterId, target, ct).ConfigureAwait(false);
            if (!connections.Any(connection => connection.InfobaseId == target && connection.Id == connectionId && connection.ProcessId == processId))
                throw new UnauthorizedAccessException("Соединение недоступно в выбранной базе. Обновите список.");
        }

        await AuditedAsync(user, "connection-disconnect", $"{serverKey}/{clusterId}/{connectionId}", $"процесс {processId}",
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Infobase, async client =>
            {
                await client.DisconnectAsync(clusterId, processId, connectionId, ct).ConfigureAwait(false);
                return true;
            }, ct, infobaseId: infobaseId), ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<LockInfo>> GetLocksAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? infobaseId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => infobaseId is { } ib
            ? c.GetInfobaseLocksAsync(clusterId, ib, ct)
            : c.GetLocksAsync(clusterId, ct), ct, infobaseId: infobaseId);

    // ---------- Процессы, серверы, менеджеры, сервисы ----------

    public Task<IReadOnlyList<WorkingProcessInfo>> GetProcessesAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid? workingServerId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => workingServerId is { } serverId
            ? c.GetServerWorkingProcessesAsync(clusterId, serverId, ct)
            : c.GetWorkingProcessesAsync(clusterId, ct), ct);

    public Task<IReadOnlyList<WorkingServerInfo>> GetWorkingServersAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetWorkingServersAsync(clusterId, ct), ct);

    public async Task<Guid> SaveWorkingServerAsync(ConsoleUser user, string serverKey, Guid clusterId, WorkingServerInfo server, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        string action = server.Id == Guid.Empty ? "working-server-create" : "working-server-update";
        return await AuditedAsync(user, action, $"{serverKey}/{clusterId}/{server.Id}", $"{server.Name} {server.AgentHost}:{server.AgentPort}",
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.RegisterWorkingServerAsync(clusterId, server, ct), ct), ct).ConfigureAwait(false);
    }

    public async Task DeleteWorkingServerAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid workingServerId, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, "working-server-delete", $"{serverKey}/{clusterId}/{workingServerId}", null,
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.UnregisterWorkingServerAsync(clusterId, workingServerId, ct), ct), ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<ClusterManagerInfo>> GetManagersAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetManagersAsync(clusterId, ct), ct);

    public Task<IReadOnlyList<ClusterServiceInfo>> GetServicesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetServicesAsync(clusterId, ct), ct);

    public async Task<IReadOnlyList<LicenseUsageRow>> GetLicenseUsageAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default)
    {
        var sessions = await GetSessionsAsync(user, serverKey, clusterId, null, ct).ConfigureAwait(false);
        return BuildLicenseUsage(sessions);
    }

    internal static IReadOnlyList<LicenseUsageRow> BuildLicenseUsage(IEnumerable<SessionInfo> sessions) =>
        sessions
            .SelectMany(s => s.Licenses)
            .GroupBy(l => (Presentation: string.IsNullOrWhiteSpace(l.ShortPresentation) ? l.FullPresentation : l.ShortPresentation, l.IssuedByServer))
            .Select(g => new LicenseUsageRow(
                g.Key.IssuedByServer ? "Серверная" : "Клиентская",
                g.Key.Presentation,
                g.Key.IssuedByServer,
                g.Count()))
            .OrderByDescending(r => r.Count)
            .ToList();

    // ---------- Требования назначения функциональности ----------

    /// <summary>Требования всех рабочих серверов кластера, в порядке серверов и приоритета внутри сервера.</summary>
    public Task<IReadOnlyList<AssignmentRuleRow>> GetAssignmentRulesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, async c =>
        {
            var rows = new List<AssignmentRuleRow>();
            foreach (var server in await c.GetWorkingServersAsync(clusterId, ct).ConfigureAwait(false))
            {
                var rules = await c.GetAssignmentRulesAsync(clusterId, server.Id, ct).ConfigureAwait(false);
                rows.AddRange(rules.Select((rule, index) => new AssignmentRuleRow(server.Id, server.Name, index, rule)));
            }
            return (IReadOnlyList<AssignmentRuleRow>)rows;
        }, ct);

    public async Task<Guid> SaveAssignmentRuleAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid workingServerId, AssignmentRuleInfo rule, int position, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        string action = rule.Id == Guid.Empty ? "assignment-rule-create" : "assignment-rule-update";
        return await AuditedAsync(user, action, $"{serverKey}/{clusterId}/{workingServerId}/{rule.Id}",
            $"{rule.RuleType} «{rule.ObjectType}» ИБ «{rule.InfobaseName}» параметр «{rule.ApplicationExt}» приоритет {rule.Priority}, позиция {position}",
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.RegisterAssignmentRuleAsync(clusterId, workingServerId, rule, position, ct), ct), ct).ConfigureAwait(false);
    }

    public async Task DeleteAssignmentRuleAsync(ConsoleUser user, string serverKey, Guid clusterId, Guid workingServerId, Guid ruleId, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, "assignment-rule-delete", $"{serverKey}/{clusterId}/{workingServerId}/{ruleId}", null,
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.UnregisterAssignmentRuleAsync(clusterId, workingServerId, ruleId, ct), ct), ct).ConfigureAwait(false);
    }

    public async Task ApplyAssignmentRulesAsync(ConsoleUser user, string serverKey, Guid clusterId, AssignmentApplyMode mode, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, "assignment-rules-apply", $"{serverKey}/{clusterId}", $"режим {mode}",
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.ApplyAssignmentRulesAsync(clusterId, mode, ct), ct), ct).ConfigureAwait(false);
    }

    // ---------- Профили безопасности ----------

    public Task<IReadOnlyList<SecurityProfileInfo>> GetSecurityProfilesAsync(ConsoleUser user, string serverKey, Guid clusterId, CancellationToken ct = default) =>
        RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.GetSecurityProfilesAsync(clusterId, ct), ct);

    public async Task SaveSecurityProfileAsync(ConsoleUser user, string serverKey, Guid clusterId, SecurityProfileInfo profile, bool createOnly, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, createOnly ? "security-profile-create" : "security-profile-save", $"{serverKey}/{clusterId}/{profile.Name}", profile.Description,
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, async c =>
            {
                // Сообщение RAS одно на создание и изменение: без проверки «создание» молча перезапишет чужой профиль.
                if (createOnly)
                {
                    var existing = await c.GetSecurityProfilesAsync(clusterId, ct).ConfigureAwait(false);
                    if (existing.Any(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new InvalidOperationException($"Профиль безопасности {profile.Name} уже есть в кластере.");
                    }
                }
                await c.CreateSecurityProfileAsync(clusterId, profile, ct).ConfigureAwait(false);
                return true;
            }, ct), ct).ConfigureAwait(false);
    }

    public async Task DropSecurityProfileAsync(ConsoleUser user, string serverKey, Guid clusterId, string name, CancellationToken ct = default)
    {
        await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Admin, ct).ConfigureAwait(false);
        await AuditedAsync(user, "security-profile-drop", $"{serverKey}/{clusterId}/{name}", null,
            () => RunAsync(user, serverKey, clusterId, CredentialScope.Cluster, c => c.DropSecurityProfileAsync(clusterId, name, ct), ct), ct).ConfigureAwait(false);
    }


    // ---------- Внутреннее ----------

    private async Task<RasServerEntry> FindServerAsync(string serverKey, CancellationToken ct) =>
        await registry.FindAsync(serverKey, ct).ConfigureAwait(false)
        ?? throw new KeyNotFoundException($"Сервер {serverKey} не зарегистрирован в консоли.");

    private async Task<T> RunAsync<T>(ConsoleUser user, string serverKey, Guid clusterId, CredentialScope scope, Func<RasClient, Task<T>> action, CancellationToken ct,
        bool includeInfobaseRules = false, Guid? infobaseId = null)
    {
        if (clusterId == Guid.Empty && user.Scopes?.Any(scope => scope.InfobaseId.HasValue) == true)
            throw new UnauthorizedAccessException("Укажите доступный кластер.");

        // Чтение — не ниже наблюдателя на этом сервере и кластере; изменяющие операции дополнительно проверяют роль до вызова.
        var server = clusterId != Guid.Empty
            ? await AuthorizeClusterAsync(user, serverKey, clusterId, ConsoleRole.Viewer, ct, includeInfobaseRules, infobaseId).ConfigureAwait(false)
            : await AuthorizeAsync(user, serverKey, ConsoleRole.Viewer, ct).ConfigureAwait(false);
        var pooled = pool.Get(user, server);
        await ApplySavedCredentialsAsync(user, server, pooled, clusterId, ct).ConfigureAwait(false);
        if (scope == CredentialScope.Agent)
        {
            await ApplySavedAgentCredentialsAsync(user, server, pooled, ct).ConfigureAwait(false);
        }

        try
        {
            return await action(pooled.Client).ConfigureAwait(false);
        }
        catch (RasServerException ex) when (ex.IsAuthenticationError)
        {
            throw new CredentialsRequiredException(scope, ex.Message, ex);
        }
    }

    private Task RunAsync(ConsoleUser user, string serverKey, Guid clusterId, CredentialScope scope, Func<RasClient, Task> action, CancellationToken ct) =>
        RunAsync(user, serverKey, clusterId, scope, async c =>
        {
            await action(c).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>Один раз на соединение передаёт в него сохранённые учётные данные кластера и ИБ.</summary>
    private async Task ApplySavedCredentialsAsync(ConsoleUser user, RasServerEntry server, PooledRasClient pooled, Guid clusterId, CancellationToken ct)
    {
        if (pooled.CredentialsApplied.ContainsKey(clusterId))
        {
            return;
        }

        // Параллельные запросы (сеансы + базы + процессы) ждут здесь: иначе они ушли бы с неявной
        // пустой аутентификацией, пока первый ещё читает сохранённые учётные данные.
        var gate = pooled.ApplyGate(clusterId);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (pooled.CredentialsApplied.ContainsKey(clusterId))
            {
                return;
            }

            var saved = await credentials.GetForClusterAsync(user, server.Key, clusterId, ct).ConfigureAwait(false);
            var client = pooled.Client;

            // Кластер: сохранённые пользователем → пустой вход (администраторов нет) → по умолчанию → окно ввода.
            // Шаг пропускается, если пользователь только что вошёл явно.
            if (!client.IsClusterAuthenticated(clusterId))
            {
                var savedCluster = saved.FirstOrDefault(s => s.Key.Scope == CredentialScope.Cluster).Credentials;
                if (savedCluster is not null)
                {
                    await AuthenticateClusterOrRequireAsync(client, clusterId, savedCluster, "Сохранённые учётные данные кластера не подошли", ct).ConfigureAwait(false);
                }
                else
                {
                    await AuthenticateClusterWithFallbackAsync(client, clusterId, ct).ConfigureAwait(false);
                }
            }

            // ИБ: RAS перебирает все переданные учётные данные, поэтому по умолчанию добавляются вместе с сохранёнными.
            if (_defaults is not null)
            {
                await client.AuthenticateInfobaseAsync(clusterId, _defaults, ct).ConfigureAwait(false);
            }
            foreach (var (_, creds) in saved.Where(s => s.Key.Scope == CredentialScope.Infobase))
            {
                await client.AuthenticateInfobaseAsync(clusterId, creds, ct).ConfigureAwait(false);
            }
            pooled.CredentialsApplied[clusterId] = 0;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task AuthenticateClusterWithFallbackAsync(RasClient client, Guid clusterId, CancellationToken ct)
    {
        try
        {
            await client.AuthenticateClusterAsync(clusterId, RasCredentials.Empty, ct).ConfigureAwait(false);
        }
        catch (RasServerException ex) when (ex.IsAuthenticationError)
        {
            if (_defaults is null)
            {
                throw new CredentialsRequiredException(CredentialScope.Cluster, ex.Message, ex);
            }
            await AuthenticateClusterOrRequireAsync(client, clusterId, _defaults, "Нужны учётные данные администратора кластера", ct).ConfigureAwait(false);
        }
    }

    private static async Task AuthenticateClusterOrRequireAsync(RasClient client, Guid clusterId, RasCredentials creds, string message, CancellationToken ct)
    {
        try
        {
            await client.AuthenticateClusterAsync(clusterId, creds, ct).ConfigureAwait(false);
        }
        catch (RasServerException ex) when (ex.IsAuthenticationError)
        {
            throw new CredentialsRequiredException(CredentialScope.Cluster, $"{message}: {ex.Message}", ex);
        }
    }

    private async Task ApplySavedAgentCredentialsAsync(ConsoleUser user, RasServerEntry server, PooledRasClient pooled, CancellationToken ct)
    {
        if (pooled.AgentCredentialsApplied)
        {
            return;
        }
        var saved = await credentials.GetAsync(user, new CredentialKey(server.Key, CredentialScope.Agent), ct).ConfigureAwait(false);
        if (saved is not null)
        {
            await pooled.Client.AuthenticateAgentAsync(saved, ct).ConfigureAwait(false);
        }
        pooled.AgentCredentialsApplied = true;
    }

    private async Task<T> AuditedAsync<T>(ConsoleUser user, string action, string target, string? details, Func<Task<T>> operation, CancellationToken ct)
    {
        try
        {
            var result = await operation().ConfigureAwait(false);
            await audit.WriteAsync(user, action, target, details, cancellationToken: ct).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException)
        {
            // Запрос мог уже дойти до кластера: фиксируем попытку, результат неизвестен.
            await audit.WriteAsync(user, action, target, $"{details}; отменено, результат неизвестен", success: false, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            await audit.WriteAsync(user, action, target, $"{details}; ошибка: {ex.Message}", success: false, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private Task AuditedAsync(ConsoleUser user, string action, string target, string? details, Func<Task> operation, CancellationToken ct) =>
        AuditedAsync(user, action, target, details, async () =>
        {
            await operation().ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>
    /// Сервер из реестра, если у пользователя на нём есть нужная роль; иначе UnauthorizedAccessException (403).
    /// Видеть сервер даёт любое подходящее правило, менять что-то на уровне сервера — только правило на весь сервер.
    /// </summary>
    private async Task<RasServerEntry> AuthorizeAsync(ConsoleUser user, string serverKey, ConsoleRole role, CancellationToken ct)
    {
        var server = await FindServerAsync(serverKey, ct).ConfigureAwait(false);
        var actual = role <= ConsoleRole.Viewer ? user.RoleFor(server) : user.ServerRoleFor(server);
        if (actual < role)
        {
            throw new UnauthorizedAccessException(
                $"Для операции на сервере {server.Key} нужна роль {role}, у пользователя {user.Name} — {actual}.");
        }
        return server;
    }

    /// <summary>
    /// Сервер из реестра, если у пользователя на этом кластере есть нужная роль; иначе UnauthorizedAccessException (403).
    /// Роль считается только по правилам, подходящим кластеру (по имени, GUID или алиасу).
    /// </summary>
    private async Task<RasServerEntry> AuthorizeClusterAsync(ConsoleUser user, string serverKey, Guid clusterId, ConsoleRole role, CancellationToken ct,
        bool includeInfobaseRules = false, Guid? infobaseId = null)
    {
        if (infobaseId == Guid.Empty)
            throw new UnauthorizedAccessException("Укажите доступную информационную базу.");
        if (clusterId == Guid.Empty && (includeInfobaseRules || infobaseId.HasValue))
            throw new UnauthorizedAccessException("Укажите доступный кластер.");
        var server = await AuthorizeAsync(user, serverKey, clusterId != Guid.Empty ? ConsoleRole.Viewer : role, ct).ConfigureAwait(false);
        if (clusterId != Guid.Empty)
        {
            var (name, alias) = await GetClusterIdentityAsync(user, server, clusterId, ct).ConfigureAwait(false);
            var actual = user.RoleForCluster(server, clusterId, name, alias, includeInfobaseRules, infobaseId);
            if (actual < role)
            {
                throw new UnauthorizedAccessException(actual < ConsoleRole.Viewer
                    ? $"Доступ к кластеру {clusterId} на сервере {server.Key} ограничен для пользователя {user.Name}."
                    : $"Для операции на кластере {name} ({server.Key}) нужна роль {role}, у пользователя {user.Name} — {actual}.");
            }
        }
        return server;
    }

    private async Task<(string Name, string? Alias)> GetClusterIdentityAsync(ConsoleUser user, RasServerEntry server, Guid clusterId, CancellationToken ct)
    {
        var aliases = clusterAliases is not null ? await clusterAliases.GetAllAsync(ct).ConfigureAwait(false) : null;
        string? alias = aliases is not null && aliases.TryGetValue(clusterId, out var entry) ? entry.Alias : null;
        string name = await GetClusterNameAsync(user, server, clusterId, ct).ConfigureAwait(false);
        return (name, alias);
    }

    /// <summary>Имя кластера для правил доступа по имени: из кэша дерева, при промахе — список кластеров агента.</summary>
    private async Task<string> GetClusterNameAsync(ConsoleUser user, RasServerEntry server, Guid clusterId, CancellationToken ct)
    {
        if (_clusterNames.TryGetValue((server.Key, clusterId), out var cached))
        {
            return cached;
        }
        var clusters = await pool.Get(user, server).Client.GetClustersAsync(ct).ConfigureAwait(false);
        foreach (var cluster in clusters)
        {
            _clusterNames[(server.Key, cluster.Id)] = cluster.Name;
        }
        return _clusterNames.TryGetValue((server.Key, clusterId), out var name)
            ? name
            : throw new KeyNotFoundException($"Кластер {clusterId} на сервере {server.Key} не найден.");
    }

    private static string Describe(CredentialKey key) => key.Scope switch
    {
        CredentialScope.Agent => $"{key.ServerKey} (агент)",
        CredentialScope.Cluster => $"{key.ServerKey}/{key.ClusterId}",
        _ => $"{key.ServerKey}/{key.ClusterId}/{key.InfobaseId}",
    };

    private static string DescribeAccessUpdate(InfobaseAccessUpdate update)
    {
        var parts = new List<string>();
        if (update.SessionsDeny is { } sessions) parts.Add($"блокировка сеансов: {(sessions ? "вкл" : "выкл")}");
        if (update.ScheduledJobsDeny is { } jobs) parts.Add($"блокировка регламентных: {(jobs ? "вкл" : "выкл")}");
        if (update.DeniedFrom is { } from) parts.Add($"с {from:g}");
        if (update.DeniedTo is { } to) parts.Add($"по {to:g}");
        if (update.DeniedMessage is { Length: > 0 } message) parts.Add($"сообщение: {message}");
        return string.Join("; ", parts);
    }

    internal static string DescribeError(Exception ex) => ex switch
    {
        TimeoutException => ex.Message,
        System.Net.Sockets.SocketException socket => $"Нет соединения с RAS: {socket.Message}",
        IOException io => $"Соединение с RAS разорвано: {io.Message}",
        RasServerException server => server.Message,
        RasProtocolException protocol => $"Ошибка протокола RAS: {protocol.Message}",
        _ => ex.Message,
    };
}
