using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Web.Security;
using ConnectionInfo = OneSClusterConsole.Ras.Models.ConnectionInfo;

namespace OneSClusterConsole.Web.Controllers;

public sealed record CredentialsRequest(CredentialScope Scope, Guid ClusterId, Guid InfobaseId, string User, string Password, bool Remember);

public sealed record TerminateSessionsRequest(IReadOnlyList<Guid> SessionIds, string? Message, Guid? InfobaseId = null);

public sealed record ClientKillPlanRequest(IReadOnlyList<Guid> SessionIds);

public sealed record ClientKillRequest(IReadOnlyList<ClientKillTarget> Targets, bool ClearCache, string? Message);

public sealed record DisconnectRequest(Guid ProcessId, Guid ConnectionId, Guid? InfobaseId = null);

public sealed record CreateInfobaseRequest(InfobaseInfo Infobase, bool CreateDatabase);

/// <summary>Position: место в списке требований сервера (с 0); -1 — в конец при создании, без перемещения при изменении.</summary>
public sealed record SaveAssignmentRuleRequest(Guid WorkingServerId, AssignmentRuleInfo Rule, int Position = -1);

public sealed record ApplyAssignmentRulesRequest(AssignmentApplyMode Mode);

/// <summary>Дерево серверов и объекты кластеров 1С.</summary>
[ApiController]
[Route("api")]
public partial class ClustersController(IClusterConsoleService console) : ControllerBase
{
    private ConsoleUser CurrentUser => HttpContext.GetConsoleUser();

    // ---------- Дерево и учётные данные ----------

    [HttpGet("tree")]
    public async Task<ActionResult<IReadOnlyList<ServerNode>>> GetTree(CancellationToken ct) =>
        Ok(await console.GetTreeAsync(CurrentUser, ct));

    [HttpGet("servers/{serverKey}/node")]
    public async Task<ActionResult<ServerNode>> GetNode(string serverKey, CancellationToken ct) =>
        Ok(await console.GetServerNodeAsync(CurrentUser, serverKey, ct));

    [HttpPost("servers/{serverKey}/credentials")]
    public async Task<IActionResult> Authenticate(string serverKey, [FromBody] CredentialsRequest request, CancellationToken ct)
    {
        var key = new CredentialKey(serverKey, request.Scope, request.ClusterId, request.InfobaseId);
        await console.AuthenticateAsync(CurrentUser, key, new RasCredentials(request.User ?? "", request.Password ?? ""), request.Remember, ct);
        return NoContent();
    }

    [HttpDelete("servers/{serverKey}/credentials")]
    public async Task<IActionResult> Forget(string serverKey, [FromQuery] CredentialScope scope, [FromQuery] Guid clusterId, [FromQuery] Guid infobaseId, CancellationToken ct)
    {
        await console.ForgetCredentialsAsync(CurrentUser, new CredentialKey(serverKey, scope, clusterId, infobaseId), ct);
        return NoContent();
    }

    // ---------- Кластер ----------

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}")]
    public async Task<ActionResult<ClusterInfo>> GetCluster(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetClusterAsync(CurrentUser, serverKey, clusterId, ct));

    [HttpPut("servers/{serverKey}/clusters/{clusterId:guid}")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<IActionResult> UpdateCluster(string serverKey, Guid clusterId, [FromBody] ClusterInfo cluster, CancellationToken ct)
    {
        await console.UpdateClusterAsync(CurrentUser, serverKey, cluster with { Id = clusterId }, ct);
        return NoContent();
    }

    [HttpDelete("servers/{serverKey}/clusters/{clusterId:guid}")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    public async Task<IActionResult> UnregisterCluster(string serverKey, Guid clusterId, CancellationToken ct)
    {
        await console.UnregisterClusterAsync(CurrentUser, serverKey, clusterId, ct);
        return NoContent();
    }

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/check-dbms")]
    public async Task<ActionResult<IReadOnlyDictionary<Guid, DbmsCheckResult>>> CheckClusterDbms(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.CheckClusterInfobasesOnDbmsAsync(CurrentUser, serverKey, clusterId, ct));

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/admins")]
    public async Task<ActionResult<IReadOnlyList<AdminInfo>>> GetAdmins(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetClusterAdminsAsync(CurrentUser, serverKey, clusterId, ct));

    // ---------- Информационные базы ----------

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/infobases")]
    public async Task<ActionResult<IReadOnlyList<InfobaseSummary>>> GetInfobases(string serverKey, Guid clusterId, CancellationToken ct, [FromQuery] bool summariesOnly = false) =>
        Ok(await console.GetInfobasesAsync(CurrentUser, serverKey, clusterId, ct, summariesOnly));

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/infobases/{infobaseId:guid}")]
    public async Task<ActionResult<InfobaseInfo>> GetInfobase(string serverKey, Guid clusterId, Guid infobaseId, CancellationToken ct) =>
        Ok(await console.GetInfobaseAsync(CurrentUser, serverKey, clusterId, infobaseId, ct));

    [HttpPatch("servers/{serverKey}/clusters/{clusterId:guid}/infobases/{infobaseId:guid}/access")]
    [Authorize(Policy = ConsolePolicies.Operator)]
    public async Task<ActionResult<InfobaseInfo>> UpdateAccess(string serverKey, Guid clusterId, Guid infobaseId, [FromBody] InfobaseAccessUpdate update, CancellationToken ct) =>
        Ok(await console.UpdateInfobaseAccessAsync(CurrentUser, serverKey, clusterId, infobaseId, update, ct));

    [HttpPut("servers/{serverKey}/clusters/{clusterId:guid}/infobases/{infobaseId:guid}")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<ActionResult<InfobaseInfo>> UpdateInfobase(string serverKey, Guid clusterId, Guid infobaseId, [FromBody] InfobaseInfo infobase, CancellationToken ct, [FromQuery] bool force = false) =>
        Ok(await console.UpdateInfobaseAsync(CurrentUser, serverKey, clusterId, infobase with { Id = infobaseId }, ct, force));

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/infobases")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<ActionResult<object>> CreateInfobase(string serverKey, Guid clusterId, [FromBody] CreateInfobaseRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Infobase.Name))
        {
            return BadRequest(new { message = "Не указано имя информационной базы." });
        }
        var mode = request.CreateDatabase ? InfobaseCreateMode.CreateDatabase : InfobaseCreateMode.DoNotCreateDatabase;
        var id = await console.CreateInfobaseAsync(CurrentUser, serverKey, clusterId, request.Infobase with { Id = Guid.Empty }, mode, ct);
        return Ok(new { id });
    }

    [HttpDelete("servers/{serverKey}/clusters/{clusterId:guid}/infobases/{infobaseId:guid}")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<IActionResult> DropInfobase(string serverKey, Guid clusterId, Guid infobaseId,
        [FromBody] LoginRequest confirmation, [FromQuery] InfobaseDropMode mode = InfobaseDropMode.KeepDatabase, CancellationToken ct = default)
    {
        var user = await ConfirmAsync(confirmation.Username, confirmation.Password, ct);
        if (user is null) return BadRequest(new { message = "Проверьте учётную запись и пароль текущего пользователя." });
        await console.DropInfobaseAsync(user, serverKey, clusterId, infobaseId, mode, ct);
        return NoContent();
    }

    /// <summary>Ярлык 1С (.v8i) для подключения к базе.</summary>
    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/infobases/{infobaseId:guid}/v8i")]
    public async Task<IActionResult> DownloadV8i(string serverKey, Guid clusterId, Guid infobaseId, CancellationToken ct)
    {
        var cluster = await console.GetClusterAsync(CurrentUser, serverKey, clusterId, ct);
        var infobases = await console.GetInfobasesAsync(CurrentUser, serverKey, clusterId, ct);
        var infobase = infobases.FirstOrDefault(i => i.Id == infobaseId)
            ?? throw new KeyNotFoundException("Информационная база не найдена в кластере.");

        string content = V8iBuilder.Build(infobase.Name, cluster.Host, cluster.Port, infobase.Id);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(content)).ToArray();
        return File(bytes, "application/octet-stream", V8iBuilder.FileName(infobase.Name));
    }

    // ---------- Сеансы, соединения, блокировки ----------

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/sessions")]
    public async Task<ActionResult<IReadOnlyList<SessionInfo>>> GetSessions(string serverKey, Guid clusterId, [FromQuery] Guid? infobaseId, CancellationToken ct) =>
        Ok(await console.GetSessionsAsync(CurrentUser, serverKey, clusterId, infobaseId, ct));

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/sessions/{sessionId:guid}/sql")]
    [Authorize(Policy = ConsolePolicies.SuperAdmin)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<SqlSnapshot>> GetSqlSnapshot(string serverKey, Guid clusterId, Guid sessionId,
        [FromQuery] Guid infobaseId, [FromQuery] int spid, [FromServices] IDbmsCheckService dbms, CancellationToken ct)
    {
        if (infobaseId == Guid.Empty || spid is < 1 or > 32767) return BadRequest();
        var sessions = await console.GetSessionsAsync(CurrentUser, serverKey, clusterId, infobaseId, ct);
        var session = sessions.FirstOrDefault(s => s.Id == sessionId && s.InfobaseId == infobaseId);
        if (session is null || !int.TryParse(session.DbProcInfo, out var current) || current != spid)
            return Ok(new SqlSnapshot("Сеанс завершён или соединение уже изменилось. Обновите список сеансов."));
        var info = await console.GetInfobaseAsync(CurrentUser, serverKey, clusterId, infobaseId, ct);
        return Ok(await dbms.ReadSnapshotAsync(info.Dbms, info.DbServer, info.DbName, current, ct));
    }

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/sessions/terminate")]
    [Authorize(Policy = ConsolePolicies.Operator)]
    public async Task<ActionResult<object>> TerminateSessions(string serverKey, Guid clusterId, [FromBody] TerminateSessionsRequest request, CancellationToken ct)
    {
        if (request.SessionIds is not { Count: > 0 })
        {
            return BadRequest(new { message = "Не выбраны сеансы." });
        }
        int terminated = await console.TerminateSessionsAsync(CurrentUser, serverKey, clusterId, request.SessionIds, request.Message ?? "", ct, request.InfobaseId);
        return Ok(new { terminated, requested = request.SessionIds.Count });
    }

    /// <summary>Предпросмотр завершения клиентов на компьютерах пользователей: ничего не меняет.</summary>
    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/sessions/client-plan")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<ActionResult<IReadOnlyList<ClientKillPlanItem>>> GetClientKillPlan(string serverKey, Guid clusterId, [FromBody] ClientKillPlanRequest request, CancellationToken ct)
    {
        if (request.SessionIds is not { Count: > 0 })
        {
            return BadRequest(new { message = "Не выбраны сеансы." });
        }
        return Ok(await console.GetClientKillPlanAsync(CurrentUser, serverKey, clusterId, request.SessionIds, ct));
    }

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/sessions/client-kill")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<ActionResult<IReadOnlyList<ClientKillResult>>> KillClientSessions(string serverKey, Guid clusterId, [FromBody] ClientKillRequest request, CancellationToken ct)
    {
        if (request.Targets is not { Count: > 0 })
        {
            return BadRequest(new { message = "Не выбраны сеансы." });
        }
        return Ok(await console.KillClientSessionsAsync(CurrentUser, serverKey, clusterId, request.Targets, request.ClearCache, request.Message ?? "", ct));
    }

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/sessions/interrupt")]
    [Authorize(Policy = ConsolePolicies.Operator)]
    public async Task<ActionResult<object>> InterruptSessions(string serverKey, Guid clusterId, [FromBody] TerminateSessionsRequest request, CancellationToken ct)
    {
        if (request.SessionIds is not { Count: > 0 })
        {
            return BadRequest(new { message = "Не выбраны сеансы." });
        }
        int interrupted = await console.InterruptSessionsAsync(CurrentUser, serverKey, clusterId, request.SessionIds, request.Message ?? "", ct, request.InfobaseId);
        return Ok(new { interrupted, requested = request.SessionIds.Count });
    }

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/connections")]
    public async Task<ActionResult<IReadOnlyList<ConnectionInfo>>> GetConnections(string serverKey, Guid clusterId, [FromQuery] Guid? infobaseId, CancellationToken ct) =>
        Ok(await console.GetConnectionsAsync(CurrentUser, serverKey, clusterId, infobaseId, ct));

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/connections/disconnect")]
    [Authorize(Policy = ConsolePolicies.Operator)]
    public async Task<IActionResult> Disconnect(string serverKey, Guid clusterId, [FromBody] DisconnectRequest request, CancellationToken ct)
    {
        await console.DisconnectAsync(CurrentUser, serverKey, clusterId, request.ProcessId, request.ConnectionId, ct, request.InfobaseId);
        return NoContent();
    }

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/locks")]
    public async Task<ActionResult<IReadOnlyList<LockInfo>>> GetLocks(string serverKey, Guid clusterId, [FromQuery] Guid? infobaseId, CancellationToken ct) =>
        Ok(await console.GetLocksAsync(CurrentUser, serverKey, clusterId, infobaseId, ct));

    // ---------- Процессы, серверы, менеджеры, сервисы, лицензии ----------

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/processes")]
    public async Task<ActionResult<IReadOnlyList<WorkingProcessInfo>>> GetProcesses(string serverKey, Guid clusterId, [FromQuery] Guid? serverId, CancellationToken ct) =>
        Ok(await console.GetProcessesAsync(CurrentUser, serverKey, clusterId, serverId, ct));

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/working-servers")]
    public async Task<ActionResult<IReadOnlyList<WorkingServerInfo>>> GetWorkingServers(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetWorkingServersAsync(CurrentUser, serverKey, clusterId, ct));

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/working-servers")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<ActionResult<object>> SaveWorkingServer(string serverKey, Guid clusterId, [FromBody] WorkingServerInfo server, CancellationToken ct)
    {
        var id = await console.SaveWorkingServerAsync(CurrentUser, serverKey, clusterId, server, ct);
        return Ok(new { id });
    }

    [HttpDelete("servers/{serverKey}/clusters/{clusterId:guid}/working-servers/{workingServerId:guid}")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<IActionResult> DeleteWorkingServer(string serverKey, Guid clusterId, Guid workingServerId, CancellationToken ct)
    {
        await console.DeleteWorkingServerAsync(CurrentUser, serverKey, clusterId, workingServerId, ct);
        return NoContent();
    }

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/managers")]
    public async Task<ActionResult<IReadOnlyList<ClusterManagerInfo>>> GetManagers(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetManagersAsync(CurrentUser, serverKey, clusterId, ct));

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/services")]
    public async Task<ActionResult<IReadOnlyList<ClusterServiceInfo>>> GetServices(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetServicesAsync(CurrentUser, serverKey, clusterId, ct));

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/licenses")]
    public async Task<ActionResult<IReadOnlyList<LicenseUsageRow>>> GetLicenses(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetLicenseUsageAsync(CurrentUser, serverKey, clusterId, ct));

    // ---------- Требования назначения функциональности ----------

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/assignment-rules")]
    public async Task<ActionResult<IReadOnlyList<AssignmentRuleRow>>> GetAssignmentRules(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetAssignmentRulesAsync(CurrentUser, serverKey, clusterId, ct));

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/assignment-rules")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<ActionResult<object>> SaveAssignmentRule(string serverKey, Guid clusterId, [FromBody] SaveAssignmentRuleRequest request, CancellationToken ct)
    {
        if (request.WorkingServerId == Guid.Empty || request.Rule is null)
        {
            return BadRequest(new { message = "Не указан рабочий сервер или требование." });
        }
        if (!Enum.IsDefined(request.Rule.RuleType))
        {
            return BadRequest(new { message = "Неизвестный тип требования." });
        }
        var rule = request.Rule with
        {
            ObjectType = request.Rule.ObjectType ?? "",
            InfobaseName = request.Rule.InfobaseName ?? "",
            ApplicationExt = request.Rule.ApplicationExt ?? "",
        };
        var id = await console.SaveAssignmentRuleAsync(CurrentUser, serverKey, clusterId, request.WorkingServerId, rule, Math.Max(request.Position, -1), ct);
        return Ok(new { id });
    }

    [HttpDelete("servers/{serverKey}/clusters/{clusterId:guid}/assignment-rules/{workingServerId:guid}/{ruleId:guid}")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<IActionResult> DeleteAssignmentRule(string serverKey, Guid clusterId, Guid workingServerId, Guid ruleId, CancellationToken ct)
    {
        await console.DeleteAssignmentRuleAsync(CurrentUser, serverKey, clusterId, workingServerId, ruleId, ct);
        return NoContent();
    }

    [HttpPost("servers/{serverKey}/clusters/{clusterId:guid}/assignment-rules/apply")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<IActionResult> ApplyAssignmentRules(string serverKey, Guid clusterId, [FromBody] ApplyAssignmentRulesRequest request, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Mode))
        {
            return BadRequest(new { message = "Неизвестный режим применения." });
        }
        await console.ApplyAssignmentRulesAsync(CurrentUser, serverKey, clusterId, request.Mode, ct);
        return NoContent();
    }

    // ---------- Профили безопасности ----------

    [HttpGet("servers/{serverKey}/clusters/{clusterId:guid}/security-profiles")]
    public async Task<ActionResult<IReadOnlyList<SecurityProfileInfo>>> GetSecurityProfiles(string serverKey, Guid clusterId, CancellationToken ct) =>
        Ok(await console.GetSecurityProfilesAsync(CurrentUser, serverKey, clusterId, ct));

    [HttpPut("servers/{serverKey}/clusters/{clusterId:guid}/security-profiles")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<IActionResult> SaveSecurityProfile(string serverKey, Guid clusterId, [FromBody] SecurityProfileInfo profile, [FromQuery] bool create, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            return BadRequest(new { message = "Не указано имя профиля безопасности." });
        }
        var normalized = profile with
        {
            Name = profile.Name.Trim(),
            Description = profile.Description ?? "",
            RightExtensionDefinitionRoles = profile.RightExtensionDefinitionRoles ?? "",
            ModulesAvailableForExtension = profile.ModulesAvailableForExtension ?? "",
            ModulesNotAvailableForExtension = profile.ModulesNotAvailableForExtension ?? "",
            PrivilegedModeRoles = profile.PrivilegedModeRoles ?? "",
        };
        await console.SaveSecurityProfileAsync(CurrentUser, serverKey, clusterId, normalized, create, ct);
        return NoContent();
    }

    // Имя в query, а не в пути: в имени профиля может быть «/».
    [HttpDelete("servers/{serverKey}/clusters/{clusterId:guid}/security-profiles")]
    [Authorize(Policy = ConsolePolicies.Admin)]
    public async Task<IActionResult> DropSecurityProfile(string serverKey, Guid clusterId, [FromQuery] string name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return BadRequest(new { message = "Не указано имя профиля безопасности." });
        }
        await console.DropSecurityProfileAsync(CurrentUser, serverKey, clusterId, name, ct);
        return NoContent();
    }
}
