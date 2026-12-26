namespace OneSClusterConsole.Core.Models;

/// <summary>
/// Мониторинг серверов ключей защиты: службы из Services через WMI и веб-мониторы
/// 1С:СЛК (SlkPort), Guardant GLDS (GuardantPort) и Sentinel LM (SentinelPort).
/// </summary>
public sealed class LicensesConfig
{
    public string[] LegacyHaspServers { get; set; } = [];
    public string LegacyHaspDllPath { get; set; } = "hsmon.dll";
    public string MonitorReportUrl { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>Интервал фонового опроса; первый проход — сразу после запуска.</summary>
    public int IntervalMinutes { get; set; } = 5;

    /// <summary>Таймаут одного HTTP-запроса к монитору лицензий.</summary>
    public int RequestTimeoutSeconds { get; set; } = 10;

    public int MaxParallelHosts { get; set; } = 8;

    /// <summary>Имена служб Windows; пусто — <see cref="DefaultServices"/>.</summary>
    public List<string> Services { get; set; } = [];

    public int SlkPort { get; set; } = 9099;

    public int GuardantPort { get; set; } = 3185;

    public int SentinelPort { get; set; } = 1947;

    public List<DiscoveryHost> Servers { get; set; } = [];

    // Список по умолчанию не задаётся инициализатором: привязка конфигурации дописывает элементы к непустому списку.
    public static readonly IReadOnlyList<string> DefaultServices =
        ["hasplms", "LicenceAddInLoader", "LicenceServer30", "LicenceServer", "LicenceServer21", "LicenceServer20", "GLDS", "SBLicenceServer", "DalionLicenseService", "HASP Loader"];

    public IReadOnlyList<string> EffectiveServices => Services.Count > 0 ? Services : DefaultServices;
}

/// <summary>Сервер лицензий, у которого есть веб-монитор.</summary>
public enum LicenseSource
{
    /// <summary>1С:СЛК 3.0 (служба LicenceServer30).</summary>
    Slk,

    /// <summary>Guardant License Server (служба GLDS).</summary>
    Guardant,

    /// <summary>Sentinel License Manager (служба hasplms).</summary>
    Sentinel,
    LegacyHasp,
}

public enum LicenseHealth
{
    Ok,
    Warn,
    Error,
}

/// <summary>Служба Windows без разбора командной строки (Win32_Service).</summary>
public sealed record WindowsServiceState
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string State { get; init; } = "";
    public string StartMode { get; init; } = "";
    public string StartName { get; init; } = "";
    public uint ProcessId { get; init; }
    public string PathName { get; init; } = "";
}

public sealed record LicenseEndpointStatus
{
    public LicenseSource Source { get; init; }
    public string Address { get; init; } = "";
    public bool Ok { get; init; }

    /// <summary>Монитор ответил кодом ошибки HTTP (обычно закрыт удалённый доступ): сервер лицензий работает, страница недоступна.</summary>
    public bool Refused { get; init; }

    public string Error { get; init; } = "";
    public int Licenses { get; init; }
}

/// <summary>Лицензия (ключ или фича), прочитанная с монитора сервера лицензий.</summary>
public sealed record LicenseRecord
{
    public LicenseSource Source { get; init; }
    public string Product { get; init; } = "";

    /// <summary>Номер ключа: С/Н СЛК, ID Guardant, HASP ID.</summary>
    public string KeyId { get; init; } = "";

    /// <summary>Серия СЛК или номер фичи Sentinel.</summary>
    public string Series { get; init; } = "";

    public string RegNumber { get; init; } = "";
    public string LicenseType { get; init; } = "";
    public int? Total { get; init; }
    public int? InUse { get; init; }
    public bool Active { get; init; } = true;
    public string Status { get; init; } = "";

    /// <summary>«Программная» или «Аппаратная».</summary>
    public string Medium { get; init; } = "";

    public string Organization { get; init; } = "";
    public string Location { get; init; } = "";

    /// <summary>Процессы и хосты, которые держат лицензию.</summary>
    public IReadOnlyList<string> Clients { get; init; } = [];
}

public sealed record LicenseHostStatus
{
    public string Host { get; init; } = "";
    public string Environment { get; init; } = "";
    public LicenseHealth Health { get; init; }
    public IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>Ошибка WMI; пусто — службы прочитаны.</summary>
    public string ServicesError { get; init; } = "";

    public IReadOnlyList<WindowsServiceState> Services { get; init; } = [];
    public IReadOnlyList<LicenseEndpointStatus> Endpoints { get; init; } = [];
    public IReadOnlyList<LicenseRecord> Licenses { get; init; } = [];
    public DateTimeOffset CheckedAt { get; init; }
}

public sealed record LicenseReport
{
    public string MonitorNote { get; init; } = "";
    public DateTimeOffset? CheckedAt { get; init; }
    public bool IsRunning { get; init; }

    /// <summary>Мониторинг включён и список Console:Licenses:Servers не пуст.</summary>
    public bool Enabled { get; init; }
    public int IntervalMinutes { get; init; }
    public IReadOnlyList<LicenseHostStatus> Hosts { get; init; } = [];
}
