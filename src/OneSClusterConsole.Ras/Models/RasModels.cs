namespace OneSClusterConsole.Ras.Models;

// Поля и их порядок соответствуют сериализации сервиса v8.service.Admin.Cluster.
// Комментарий "vN" — поле передаётся начиная с версии сервиса N.

public sealed record ClusterInfo
{
    public Guid Id { get; init; }
    public int ExpirationTimeout { get; init; }
    public string Host { get; init; } = "";
    public int LifetimeLimit { get; init; }
    public int Port { get; init; }
    public int MaxMemorySize { get; init; }
    public int MaxMemoryTimeLimit { get; init; }
    public string Name { get; init; } = "";
    public int SecurityLevel { get; init; }
    public int SessionFaultToleranceLevel { get; init; }
    /// <summary>0 — по производительности, 1 — по памяти.</summary>
    public int LoadBalancingMode { get; init; }
    public int ErrorsCountThreshold { get; init; }
    public bool KillProblemProcesses { get; init; }
    /// <summary>v9</summary>
    public bool KillByMemoryWithDump { get; init; }
}

public sealed record PortRange(int Low, int High);

public sealed record WorkingServerInfo
{
    public Guid Id { get; init; }
    public string AgentHost { get; init; } = "";
    public int AgentPort { get; init; }
    public string Name { get; init; } = "";
    public bool MainServer { get; init; }
    public long SafeWorkingProcessesMemoryLimit { get; init; }
    public long SafeCallMemoryLimit { get; init; }
    public int InfobasesLimit { get; init; }
    public long MemoryLimit { get; init; }
    public int ConnectionsLimit { get; init; }
    public int ClusterPort { get; init; }
    public bool DedicateManagers { get; init; }
    public IReadOnlyList<PortRange> PortRanges { get; init; } = [];
    /// <summary>v8</summary>
    public long CriticalTotalMemory { get; init; }
    /// <summary>v8</summary>
    public long TemporaryAllowedTotalMemory { get; init; }
    /// <summary>v8</summary>
    public long TemporaryAllowedTotalMemoryTimeLimit { get; init; }
}

public sealed record LicenseInfo
{
    public string FullName { get; init; } = "";
    public string FullPresentation { get; init; } = "";
    public bool IssuedByServer { get; init; }
    public int LicenseType { get; init; }
    public int MaxUsersAll { get; init; }
    public int MaxUsersCurrent { get; init; }
    public bool Net { get; init; }
    public string LicenseManagerAddress { get; init; } = "";
    public string LicenseManagerPid { get; init; } = "";
    public int LicenseManagerPort { get; init; }
    public string Series { get; init; } = "";
    public string ShortPresentation { get; init; } = "";
}

public sealed record WorkingProcessInfo
{
    public Guid Id { get; init; }
    public double AvgBackCallTime { get; init; }
    public double AvgCallTime { get; init; }
    public double AvgDbCallTime { get; init; }
    public double AvgLockCallTime { get; init; }
    public double AvgServerCallTime { get; init; }
    public double AvgThreads { get; init; }
    public int Capacity { get; init; }
    public int Connections { get; init; }
    public string Host { get; init; } = "";
    public bool Enable { get; init; }
    public IReadOnlyList<LicenseInfo> Licenses { get; init; } = [];
    public int Port { get; init; }
    public int MemoryExcessTime { get; init; }
    public int MemorySize { get; init; }
    public string Pid { get; init; } = "";
    /// <summary>1 — процесс активен.</summary>
    public int Running { get; init; }
    public int SelectionSize { get; init; }
    public DateTime StartedAt { get; init; }
    /// <summary>0 — не использовать, 1 — использовать, 2 — использовать как резервный.</summary>
    public int Use { get; init; }
    public int AvailablePerformance { get; init; }
    /// <summary>v9</summary>
    public bool Reserve { get; init; }
}

public sealed record ClusterManagerInfo
{
    public Guid Id { get; init; }
    public string Description { get; init; } = "";
    public string Host { get; init; } = "";
    /// <summary>1 — главный менеджер кластера.</summary>
    public int MainManager { get; init; }
    public int Port { get; init; }
    public string Pid { get; init; } = "";
}

public sealed record ClusterServiceInfo
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public int MainOnly { get; init; }
    public IReadOnlyList<Guid> Managers { get; init; } = [];
}

public sealed record InfobaseSummary
{
    public Guid Id { get; init; }
    public string Description { get; init; } = "";
    public string Name { get; init; } = "";
    public bool? SessionsDeny { get; init; }
    public bool? ScheduledJobsDeny { get; init; }
    public DateTime? DeniedFrom { get; init; }
    public DateTime? DeniedTo { get; init; }
    public string? Dbms { get; init; }
    public string? DbServer { get; init; }
    public string? DbServerHost { get; init; }
    public string? DbName { get; init; }
}

public sealed record InfobaseInfo
{
    public Guid Id { get; init; }
    public int DateOffset { get; init; }
    public string Dbms { get; init; } = "";
    public string DbName { get; init; } = "";
    public string DbPassword { get; init; } = "";
    public string DbServer { get; init; } = "";
    public string? DbServerHost { get; init; }
    public string DbUser { get; init; } = "";
    public DateTime DeniedFrom { get; init; }
    public string DeniedMessage { get; init; } = "";
    public string DeniedParameter { get; init; } = "";
    public DateTime DeniedTo { get; init; }
    public string Description { get; init; } = "";
    public string Locale { get; init; } = "";
    public string Name { get; init; } = "";
    public string PermissionCode { get; init; } = "";
    public bool ScheduledJobsDeny { get; init; }
    public int SecurityLevel { get; init; }
    public bool SessionsDeny { get; init; }
    /// <summary>0 — запрет выдачи лицензий сервером, 1 — разрешена.</summary>
    public int LicenseDistribution { get; init; }
    public string ExternalSessionManagerConnectionString { get; init; } = "";
    public bool ExternalSessionManagerRequired { get; init; }
    public string SecurityProfileName { get; init; } = "";
    public string SafeModeSecurityProfileName { get; init; } = "";
    /// <summary>v9</summary>
    public bool ReserveWorkingProcesses { get; init; }
}

public sealed record ConnectionInfo
{
    public Guid Id { get; init; }
    public string Application { get; init; } = "";
    public int BlockedByLs { get; init; }
    public DateTime ConnectedAt { get; init; }
    public int Number { get; init; }
    public string Host { get; init; } = "";
    public Guid InfobaseId { get; init; }
    public Guid ProcessId { get; init; }
    public int SessionNumber { get; init; }
}

public sealed record SessionInfo
{
    public Guid Id { get; init; }
    public string AppId { get; init; } = "";
    public int BlockedByDbms { get; init; }
    public int BlockedByLs { get; init; }
    public long BytesAll { get; init; }
    public long BytesLast5Min { get; init; }
    public int CallsAll { get; init; }
    public long CallsLast5Min { get; init; }
    public Guid ConnectionId { get; init; }
    public long DbmsBytesAll { get; init; }
    public long DbmsBytesLast5Min { get; init; }
    public string DbProcInfo { get; init; } = "";
    public int DbProcTook { get; init; }
    public DateTime DbProcTookAt { get; init; }
    public int DurationAll { get; init; }
    public int DurationAllDbms { get; init; }
    public int DurationCurrent { get; init; }
    public int DurationCurrentDbms { get; init; }
    public long DurationLast5Min { get; init; }
    public long DurationLast5MinDbms { get; init; }
    public string Host { get; init; } = "";
    public Guid InfobaseId { get; init; }
    public DateTime LastActiveAt { get; init; }
    public bool Hibernate { get; init; }
    public int PassiveSessionHibernateTime { get; init; }
    public int HibernateSessionTerminateTime { get; init; }
    public IReadOnlyList<LicenseInfo> Licenses { get; init; } = [];
    public string Locale { get; init; } = "";
    public Guid ProcessId { get; init; }
    public int Number { get; init; }
    public DateTime StartedAt { get; init; }
    public string UserName { get; init; } = "";
    /// <summary>v4</summary>
    public long MemoryCurrent { get; init; }
    public long MemoryLast5Min { get; init; }
    public long MemoryTotal { get; init; }
    public long ReadCurrent { get; init; }
    public long ReadLast5Min { get; init; }
    public long ReadTotal { get; init; }
    public long WriteCurrent { get; init; }
    public long WriteLast5Min { get; init; }
    public long WriteTotal { get; init; }
    /// <summary>v5</summary>
    public int DurationCurrentService { get; init; }
    public long DurationLast5MinService { get; init; }
    public int DurationAllService { get; init; }
    public string CurrentServiceName { get; init; } = "";
    /// <summary>v6</summary>
    public long CpuTimeCurrent { get; init; }
    public long CpuTimeLast5Min { get; init; }
    public long CpuTimeTotal { get; init; }
    /// <summary>v7</summary>
    public string DataSeparation { get; init; } = "";
    /// <summary>v10</summary>
    public string ClientIpAddress { get; init; } = "";
    /// <summary>Хост рабочего сервера 1С (rphost), обслуживающий данный сеанс.</summary>
    public string AppServerHost { get; init; } = "";
}

public sealed record LockInfo
{
    public Guid ConnectionId { get; init; }
    public string Description { get; init; } = "";
    public DateTime LockedAt { get; init; }
    public Guid ObjectId { get; init; }
    public Guid SessionId { get; init; }
}

public sealed record AdminInfo
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Password { get; init; } = "";
    public bool PasswordAuthAllowed { get; init; }
    public bool SysAuthAllowed { get; init; }
    public string SysUserName { get; init; } = "";
}

/// <summary>Требование назначения функциональности рабочего сервера.</summary>
public sealed record AssignmentRuleInfo
{
    /// <summary>Guid.Empty при создании.</summary>
    public Guid Id { get; init; }

    /// <summary>Тип объекта требования (как в консоли 1С, например «Клиентское соединение»); пустая строка — любой объект.</summary>
    public string ObjectType { get; init; } = "";

    /// <summary>Имя информационной базы; пустая строка — любая.</summary>
    public string InfobaseName { get; init; } = "";

    public AssignmentRuleType RuleType { get; init; }

    /// <summary>Значение дополнительного параметра.</summary>
    public string ApplicationExt { get; init; } = "";

    public int Priority { get; init; }
}

public enum AssignmentRuleType
{
    Auto = 0,
    Always = 1,
    Never = 2,
}

/// <summary>Режим применения требований назначения функциональности.</summary>
public enum AssignmentApplyMode
{
    Partial = 0,
    Full = 1,
}

/// <summary>Профиль безопасности кластера. Флаги *FullAccess = «полный доступ» (без списков разрешённых объектов).</summary>
public sealed record SecurityProfileInfo
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public bool FileSystemFullAccess { get; init; }
    public bool ComFullAccess { get; init; }
    public bool AddInFullAccess { get; init; }
    public bool ExternalAppFullAccess { get; init; }
    public bool InternetFullAccess { get; init; }

    /// <summary>Профиль может использоваться как профиль безопасного режима.</summary>
    public bool SafeModeProfile { get; init; }

    public bool FullPrivilegedMode { get; init; }
    public bool UnsafeExternalModuleFullAccess { get; init; }
    public bool CryptographyAllowed { get; init; }
    public bool RightExtension { get; init; }
    public string RightExtensionDefinitionRoles { get; init; } = "";
    public bool AllModulesExtension { get; init; }
    public string ModulesAvailableForExtension { get; init; } = "";
    public string ModulesNotAvailableForExtension { get; init; } = "";

    /// <summary>Роли, доступные в привилегированном режиме. Передаётся с версии сервиса 9.</summary>
    public string PrivilegedModeRoles { get; init; } = "";
}

/// <summary>Режим создания базы: создавать ли базу данных в СУБД.</summary>
public enum InfobaseCreateMode
{
    DoNotCreateDatabase = 0,
    CreateDatabase = 1,
}

/// <summary>Режим удаления базы: что делать с базой данных в СУБД.</summary>
public enum InfobaseDropMode
{
    KeepDatabase = 0,
    DropDatabase = 1,
    ClearDatabase = 2,
}
