using OneSClusterConsole.Ras.Models;

namespace OneSClusterConsole.Ras.Protocol;

internal delegate T RasReadFunc<out T>(ref RasReader reader, int version);

/// <summary>Сериализация объектов кластера с учётом версии сервиса (поля "vN" есть только при version &gt;= N).</summary>
internal static class RasSerializer
{
    public static List<T> ReadList<T>(ref RasReader reader, int version, RasReadFunc<T> readItem)
    {
        int count = reader.ReadSize();
        // Каждый элемент занимает хотя бы байт: больший счётчик — рассинхрон версий или мусор, а не повод выделять память.
        if (count > reader.Remaining)
        {
            throw new RasProtocolException($"Список из {count} элементов не помещается в оставшиеся {reader.Remaining} байт ответа.");
        }
        var list = new List<T>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(readItem(ref reader, version));
        }
        return list;
    }

    public static ClusterInfo ReadCluster(ref RasReader r, int version) => new()
    {
        Id = r.ReadUuid(),
        ExpirationTimeout = r.ReadInt(),
        Host = r.ReadString(),
        LifetimeLimit = r.ReadInt(),
        Port = r.ReadShort(),
        MaxMemorySize = r.ReadInt(),
        MaxMemoryTimeLimit = r.ReadInt(),
        Name = r.ReadString(),
        SecurityLevel = r.ReadInt(),
        SessionFaultToleranceLevel = r.ReadInt(),
        LoadBalancingMode = r.ReadInt(),
        ErrorsCountThreshold = r.ReadInt(),
        KillProblemProcesses = r.ReadBool(),
        KillByMemoryWithDump = version >= 9 && r.ReadBool(),
    };

    public static void WriteCluster(RasWriter w, ClusterInfo c, int version)
    {
        w.WriteUuid(c.Id);
        w.WriteInt(c.ExpirationTimeout);
        w.WriteString(c.Host);
        w.WriteInt(c.LifetimeLimit);
        w.WriteShort(c.Port);
        w.WriteInt(c.MaxMemorySize);
        w.WriteInt(c.MaxMemoryTimeLimit);
        w.WriteString(c.Name);
        w.WriteInt(c.SecurityLevel);
        w.WriteInt(c.SessionFaultToleranceLevel);
        w.WriteInt(c.LoadBalancingMode);
        w.WriteInt(c.ErrorsCountThreshold);
        w.WriteBool(c.KillProblemProcesses);
        if (version >= 9)
        {
            w.WriteBool(c.KillByMemoryWithDump);
        }
    }

    public static WorkingServerInfo ReadWorkingServer(ref RasReader r, int version)
    {
        var server = new WorkingServerInfo
        {
            Id = r.ReadUuid(),
            AgentHost = r.ReadString(),
            AgentPort = r.ReadShort(),
            Name = r.ReadString(),
            MainServer = r.ReadBool(),
            SafeWorkingProcessesMemoryLimit = r.ReadLong(),
            SafeCallMemoryLimit = r.ReadLong(),
            InfobasesLimit = r.ReadInt(),
            MemoryLimit = r.ReadLong(),
            ConnectionsLimit = r.ReadInt(),
            ClusterPort = r.ReadShort(),
            DedicateManagers = r.ReadBool(),
            PortRanges = ReadList(ref r, version, ReadPortRange),
        };

        if (version >= 8)
        {
            server = server with
            {
                CriticalTotalMemory = r.ReadLong(),
                TemporaryAllowedTotalMemory = r.ReadLong(),
                TemporaryAllowedTotalMemoryTimeLimit = r.ReadLong(),
            };
        }
        return server;
    }

    private static PortRange ReadPortRange(ref RasReader r, int version)
    {
        int high = r.ReadShort();
        int low = r.ReadShort();
        return new PortRange(low, high);
    }

    public static void WriteWorkingServer(RasWriter w, WorkingServerInfo s, int version)
    {
        w.WriteUuid(s.Id);
        w.WriteString(s.AgentHost);
        w.WriteShort(s.AgentPort);
        w.WriteString(s.Name);
        w.WriteBool(s.MainServer);
        w.WriteLong(s.SafeWorkingProcessesMemoryLimit);
        w.WriteLong(s.SafeCallMemoryLimit);
        w.WriteInt(s.InfobasesLimit);
        w.WriteLong(s.MemoryLimit);
        w.WriteInt(s.ConnectionsLimit);
        w.WriteShort(s.ClusterPort);
        w.WriteBool(s.DedicateManagers);
        w.WriteSize(s.PortRanges.Count);
        foreach (var range in s.PortRanges)
        {
            w.WriteShort(range.High);
            w.WriteShort(range.Low);
        }
        if (version >= 8)
        {
            w.WriteLong(s.CriticalTotalMemory);
            w.WriteLong(s.TemporaryAllowedTotalMemory);
            w.WriteLong(s.TemporaryAllowedTotalMemoryTimeLimit);
        }
    }

    public static LicenseInfo ReadLicense(ref RasReader r, int version) => new()
    {
        FullName = r.ReadString(),
        FullPresentation = r.ReadString(),
        IssuedByServer = r.ReadBool(),
        LicenseType = r.ReadInt(),
        MaxUsersAll = r.ReadInt(),
        MaxUsersCurrent = r.ReadInt(),
        Net = r.ReadBool(),
        LicenseManagerAddress = r.ReadString(),
        LicenseManagerPid = r.ReadString(),
        LicenseManagerPort = r.ReadInt(),
        Series = r.ReadString(),
        ShortPresentation = r.ReadString(),
    };

    public static WorkingProcessInfo ReadWorkingProcess(ref RasReader r, int version) => new()
    {
        Id = r.ReadUuid(),
        AvgBackCallTime = r.ReadDouble(),
        AvgCallTime = r.ReadDouble(),
        AvgDbCallTime = r.ReadDouble(),
        AvgLockCallTime = r.ReadDouble(),
        AvgServerCallTime = r.ReadDouble(),
        AvgThreads = r.ReadDouble(),
        Capacity = r.ReadInt(),
        Connections = r.ReadInt(),
        Host = r.ReadString(),
        Enable = r.ReadBool(),
        Licenses = ReadList(ref r, version, ReadLicense),
        Port = r.ReadShort(),
        MemoryExcessTime = r.ReadInt(),
        MemorySize = r.ReadInt(),
        Pid = r.ReadString(),
        Running = r.ReadInt(),
        SelectionSize = r.ReadInt(),
        StartedAt = r.ReadTime(),
        Use = r.ReadInt(),
        AvailablePerformance = r.ReadInt(),
        Reserve = version >= 9 && r.ReadBool(),
    };

    public static ClusterManagerInfo ReadManager(ref RasReader r, int version) => new()
    {
        Id = r.ReadUuid(),
        Description = r.ReadString(),
        Host = r.ReadString(),
        MainManager = r.ReadInt(),
        Port = r.ReadShort(),
        Pid = r.ReadString(),
    };

    public static ClusterServiceInfo ReadService(ref RasReader r, int version) => new()
    {
        Name = r.ReadString(),
        Description = r.ReadString(),
        MainOnly = r.ReadInt(),
        Managers = ReadList(ref r, version, static (ref RasReader rr, int _) => rr.ReadUuid()),
    };

    public static InfobaseSummary ReadInfobaseSummary(ref RasReader r, int version) => new()
    {
        Id = r.ReadUuid(),
        Description = r.ReadString(),
        Name = r.ReadString(),
    };

    public static void WriteInfobaseSummary(RasWriter w, InfobaseSummary s, int version)
    {
        w.WriteUuid(s.Id);
        w.WriteString(s.Description);
        w.WriteString(s.Name);
    }

    public static InfobaseInfo ReadInfobase(ref RasReader r, int version) => new()
    {
        Id = r.ReadUuid(),
        DateOffset = r.ReadInt(),
        Dbms = r.ReadString(),
        DbName = r.ReadString(),
        DbPassword = r.ReadString(),
        DbServer = r.ReadString(),
        DbUser = r.ReadString(),
        DeniedFrom = r.ReadTime(),
        DeniedMessage = r.ReadString(),
        DeniedParameter = r.ReadString(),
        DeniedTo = r.ReadTime(),
        Description = r.ReadString(),
        Locale = r.ReadString(),
        Name = r.ReadString(),
        PermissionCode = r.ReadString(),
        ScheduledJobsDeny = r.ReadBool(),
        SecurityLevel = r.ReadInt(),
        SessionsDeny = r.ReadBool(),
        LicenseDistribution = r.ReadInt(),
        ExternalSessionManagerConnectionString = r.ReadString(),
        ExternalSessionManagerRequired = r.ReadBool(),
        SecurityProfileName = r.ReadString(),
        SafeModeSecurityProfileName = r.ReadString(),
        ReserveWorkingProcesses = version >= 9 && r.ReadBool(),
    };

    public static void WriteInfobase(RasWriter w, InfobaseInfo i, int version)
    {
        w.WriteUuid(i.Id);
        w.WriteInt(i.DateOffset);
        w.WriteString(i.Dbms);
        w.WriteString(i.DbName);
        w.WriteString(i.DbPassword);
        w.WriteString(i.DbServer);
        w.WriteString(i.DbUser);
        w.WriteTime(i.DeniedFrom);
        w.WriteString(i.DeniedMessage);
        w.WriteString(i.DeniedParameter);
        w.WriteTime(i.DeniedTo);
        w.WriteString(i.Description);
        w.WriteString(i.Locale);
        w.WriteString(i.Name);
        w.WriteString(i.PermissionCode);
        w.WriteBool(i.ScheduledJobsDeny);
        w.WriteInt(i.SecurityLevel);
        w.WriteBool(i.SessionsDeny);
        w.WriteInt(i.LicenseDistribution);
        w.WriteString(i.ExternalSessionManagerConnectionString);
        w.WriteBool(i.ExternalSessionManagerRequired);
        w.WriteString(i.SecurityProfileName);
        w.WriteString(i.SafeModeSecurityProfileName);
        if (version >= 9)
        {
            w.WriteBool(i.ReserveWorkingProcesses);
        }
    }

    public static ConnectionInfo ReadConnection(ref RasReader r, int version) => new()
    {
        Id = r.ReadUuid(),
        Application = r.ReadString(),
        BlockedByLs = r.ReadInt(),
        ConnectedAt = r.ReadTime(),
        Number = r.ReadInt(),
        Host = r.ReadString(),
        InfobaseId = r.ReadUuid(),
        ProcessId = r.ReadUuid(),
        SessionNumber = r.ReadInt(),
    };

    public static SessionInfo ReadSession(ref RasReader r, int version)
    {
        var session = new SessionInfo
        {
            Id = r.ReadUuid(),
            AppId = r.ReadString(),
            BlockedByDbms = r.ReadInt(),
            BlockedByLs = r.ReadInt(),
            BytesAll = r.ReadLong(),
            BytesLast5Min = r.ReadLong(),
            CallsAll = r.ReadInt(),
            CallsLast5Min = r.ReadLong(),
            ConnectionId = r.ReadUuid(),
            DbmsBytesAll = r.ReadLong(),
            DbmsBytesLast5Min = r.ReadLong(),
            DbProcInfo = r.ReadString(),
            DbProcTook = r.ReadInt(),
            DbProcTookAt = r.ReadTime(),
            DurationAll = r.ReadInt(),
            DurationAllDbms = r.ReadInt(),
            DurationCurrent = r.ReadInt(),
            DurationCurrentDbms = r.ReadInt(),
            DurationLast5Min = r.ReadLong(),
            DurationLast5MinDbms = r.ReadLong(),
            Host = r.ReadString(),
            InfobaseId = r.ReadUuid(),
            LastActiveAt = r.ReadTime(),
            Hibernate = r.ReadBool(),
            PassiveSessionHibernateTime = r.ReadInt(),
            HibernateSessionTerminateTime = r.ReadInt(),
            Licenses = ReadList(ref r, version, ReadLicense),
            Locale = r.ReadString(),
            ProcessId = r.ReadUuid(),
            Number = r.ReadInt(),
            StartedAt = r.ReadTime(),
            UserName = r.ReadString(),
        };

        if (version >= 4)
        {
            session = session with
            {
                MemoryCurrent = r.ReadLong(),
                MemoryLast5Min = r.ReadLong(),
                MemoryTotal = r.ReadLong(),
                ReadCurrent = r.ReadLong(),
                ReadLast5Min = r.ReadLong(),
                ReadTotal = r.ReadLong(),
                WriteCurrent = r.ReadLong(),
                WriteLast5Min = r.ReadLong(),
                WriteTotal = r.ReadLong(),
            };
        }
        if (version >= 5)
        {
            session = session with
            {
                DurationCurrentService = r.ReadInt(),
                DurationLast5MinService = r.ReadLong(),
                DurationAllService = r.ReadInt(),
                CurrentServiceName = r.ReadString(),
            };
        }
        if (version >= 6)
        {
            session = session with
            {
                CpuTimeCurrent = r.ReadLong(),
                CpuTimeLast5Min = r.ReadLong(),
                CpuTimeTotal = r.ReadLong(),
            };
        }
        if (version >= 7)
        {
            session = session with { DataSeparation = r.ReadString() };
        }
        if (version >= 10)
        {
            session = session with { ClientIpAddress = r.ReadString() };
        }
        return session;
    }

    public static LockInfo ReadLock(ref RasReader r, int version) => new()
    {
        ConnectionId = r.ReadUuid(),
        Description = r.ReadString(),
        LockedAt = r.ReadTime(),
        ObjectId = r.ReadUuid(),
        SessionId = r.ReadUuid(),
    };

    public static AdminInfo ReadAdmin(ref RasReader r, int version) => new()
    {
        Name = r.ReadString(),
        Description = r.ReadString(),
        Password = r.ReadString(),
        PasswordAuthAllowed = r.ReadBool(),
        SysAuthAllowed = r.ReadBool(),
        SysUserName = r.ReadString(),
    };

    public static void WriteAdmin(RasWriter w, AdminInfo a, int version)
    {
        w.WriteString(a.Name);
        w.WriteString(a.Description);
        w.WriteString(a.Password);
        w.WriteBool(a.PasswordAuthAllowed);
        w.WriteBool(a.SysAuthAllowed);
        w.WriteString(a.SysUserName);
    }

    // Формат ТНФ и профилей снят с трафика официального клиента 1С (версии сервиса 5, 6, 9, 10).

    public static AssignmentRuleInfo ReadAssignmentRule(ref RasReader r, int version) => new()
    {
        Id = r.ReadUuid(),
        ObjectType = r.ReadString(),
        InfobaseName = r.ReadString(),
        RuleType = (AssignmentRuleType)r.ReadInt(),
        ApplicationExt = r.ReadString(),
        Priority = r.ReadInt(),
    };

    public static void WriteAssignmentRule(RasWriter w, AssignmentRuleInfo rule, int version)
    {
        w.WriteUuid(rule.Id);
        w.WriteString(rule.ObjectType);
        w.WriteString(rule.InfobaseName);
        w.WriteInt((int)rule.RuleType);
        w.WriteString(rule.ApplicationExt);
        w.WriteInt(rule.Priority);
    }

    public static SecurityProfileInfo ReadSecurityProfile(ref RasReader r, int version)
    {
        var profile = new SecurityProfileInfo
        {
            Name = r.ReadString(),
            Description = r.ReadString(),
            FileSystemFullAccess = r.ReadBool(),
            ComFullAccess = r.ReadBool(),
            AddInFullAccess = r.ReadBool(),
            ExternalAppFullAccess = r.ReadBool(),
            InternetFullAccess = r.ReadBool(),
            SafeModeProfile = r.ReadBool(),
            FullPrivilegedMode = r.ReadBool(),
            UnsafeExternalModuleFullAccess = r.ReadBool(),
            CryptographyAllowed = r.ReadBool(),
            RightExtension = r.ReadBool(),
            RightExtensionDefinitionRoles = r.ReadString(),
            AllModulesExtension = r.ReadBool(),
            ModulesAvailableForExtension = r.ReadString(),
            ModulesNotAvailableForExtension = r.ReadString(),
        };
        return version >= PrivilegedModeRolesVersion ? profile with { PrivilegedModeRoles = r.ReadString() } : profile;
    }

    public static void WriteSecurityProfile(RasWriter w, SecurityProfileInfo p, int version)
    {
        w.WriteString(p.Name);
        w.WriteString(p.Description);
        w.WriteBool(p.FileSystemFullAccess);
        w.WriteBool(p.ComFullAccess);
        w.WriteBool(p.AddInFullAccess);
        w.WriteBool(p.ExternalAppFullAccess);
        w.WriteBool(p.InternetFullAccess);
        w.WriteBool(p.SafeModeProfile);
        w.WriteBool(p.FullPrivilegedMode);
        w.WriteBool(p.UnsafeExternalModuleFullAccess);
        w.WriteBool(p.CryptographyAllowed);
        w.WriteBool(p.RightExtension);
        w.WriteString(p.RightExtensionDefinitionRoles);
        w.WriteBool(p.AllModulesExtension);
        w.WriteString(p.ModulesAvailableForExtension);
        w.WriteString(p.ModulesNotAvailableForExtension);
        if (version >= PrivilegedModeRolesVersion)
        {
            w.WriteString(p.PrivilegedModeRoles);
        }
    }

    /// <summary>
    /// С этой версии сервиса у профиля есть поле «роли привилегированного режима»:
    /// на трафике оно есть в версии 9 и 10 и отсутствует в 5 и 6 (серверов с 7–8 для проверки не было).
    /// </summary>
    public const int PrivilegedModeRolesVersion = 9;
}
