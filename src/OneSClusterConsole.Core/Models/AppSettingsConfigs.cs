namespace OneSClusterConsole.Core.Models;

/// <summary>Секция "Console" в appsettings.json.</summary>
public sealed class ConsoleConfig
{
    /// <summary>Каталог данных (реестр серверов, учётные данные, аудит). Относительный путь — от каталога приложения.</summary>
    public string DataDirectory { get; set; } = "data";

    public RasConfig Ras { get; set; } = new();

    /// <summary>
    /// Учётные данные администратора, которые пробуются автоматически (для кластера — после пустого входа,
    /// для ИБ — всегда). Пароль никогда не уходит в браузер, логи и журнал.
    /// </summary>
    public DefaultCredentialsConfig DefaultCredentials { get; set; } = new();

    public ServicesConfig Services { get; set; } = new();

    public DiscoveryConfig Discovery { get; set; } = new();

    public LicensesConfig Licenses { get; set; } = new();

    public RepositoriesConfig Repositories { get; set; } = new();

    public DbmsConfig Dbms { get; set; } = new();

    public ClientsConfig Clients { get; set; } = new();
}

/// <summary>Завершение клиентов 1С на компьютерах пользователей через WMI.</summary>
public sealed class ClientsConfig
{
    /// <summary>Таймаут подключения и запроса WMI к компьютеру пользователя.</summary>
    public int WmiTimeoutSeconds { get; set; } = 10;

    /// <summary>Насколько раньше начала сеанса мог стартовать процесс клиента (выбор базы, вход, обновление).</summary>
    public int MaxStartDelayMinutes { get; set; } = 15;

    /// <summary>Сколько ждать выхода процесса после команды Terminate.</summary>
    public int ExitTimeoutSeconds { get; set; } = 10;
}

/// <summary>Конфигурация хранилищ конфигураций 1С (1C_RepoHttp).</summary>
public sealed class RepositoriesConfig
{
    public string LiveFile { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>Хост сервера хранилищ (например test-s-1c-rep.example.int).</summary>
    public string ServerHost { get; set; } = "test-s-1c-rep.example.int";

    /// <summary>HTTPS порт публикации хранилищ (по умолчанию 443).</summary>
    public int HttpsPort { get; set; } = 443;

    /// <summary>Путь к каталогу с файлами repo-addresses-*.csv.</summary>
    public string DirectoryPath { get; set; } = "";

    /// <summary>Базовый HTTPS-адрес коротких публикаций для выгрузок без столбца ShortAddress.</summary>
    public string ShortAddressBaseUrl { get; set; } = "";

    /// <summary>Интервал автоматического перечитывания выгрузки.</summary>
    public int RefreshIntervalMinutes { get; set; } = 5;

    /// <summary>Конкретный CSV-файл с адресами хранилищ.</summary>
    public string CsvFile { get; set; } = "";

    /// <summary>Псевдоним для CsvFile.</summary>
    public string CsvPath
    {
        get => CsvFile;
        set => CsvFile = value;
    }
}

/// <summary>
/// Автообнаружение серверов RAS: на каждом хосте из Servers через WMI ищутся службы ras.exe,
/// их адреса добавляются в реестр. Если WMI недоступен — проверяются порты RAS по TCP.
/// </summary>
public sealed class DiscoveryConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>Интервал повторного обнаружения; первый проход — сразу после запуска.</summary>
    public int IntervalMinutes { get; set; } = 60;

    /// <summary>Сколько хостов опрашивать одновременно.</summary>
    public int MaxParallelHosts { get; set; } = 8;

    /// <summary>Порты RAS для проверки по TCP, когда WMI недоступен.</summary>
    public List<int> ProbeRasPorts { get; set; } = [1545, 2545, 3045, 4545, 6045, 9004, 9007, 9010];

    public int ProbeTimeoutMilliseconds { get; set; } = 800;

    public List<DiscoveryHost> Servers { get; set; } = [];
}

public sealed class DiscoveryHost
{
    public string Host { get; set; } = "";

    /// <summary>Среда (PROD/DEV) — становится группой сервера в реестре.</summary>
    public string Environment { get; set; } = "";
}

/// <summary>Чтение состояния служб 1С (ragent, ras, crserver) на серверах через WMI.</summary>
public sealed class ServicesConfig
{
    /// <summary>Таймаут подключения и запроса WMI.</summary>
    public int WmiTimeoutSeconds { get; set; } = 10;
}

public sealed class DefaultCredentialsConfig
{
    public string User { get; set; } = "";

    public string Password { get; set; } = "";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(User);
}

public sealed class RasConfig
{
    public int ConnectTimeoutSeconds { get; set; } = 5;

    public int RequestTimeoutSeconds { get; set; } = 30;

    /// <summary>Соединение пользователя с RAS закрывается после этого простоя.</summary>
    public int IdleConnectionMinutes { get; set; } = 15;

    /// <summary>Сколько серверов опрашивать одновременно при построении дерева.</summary>
    public int MaxParallelServers { get; set; } = 16;
}

/// <summary>
/// Секция "Access". AdminGroups видят и администрируют все серверы, управляют реестром и журналом.
/// Rules выдают роль на часть серверов: по группе сервера в реестре (PROD/DEV) или по адресу RAS.
/// Группы задаются именами AD (DOMAIN\group или group) либо SID.
/// </summary>
public sealed class AccessConfig
{
    public string Domain { get; set; } = "example.int";

    public string LdapServer { get; set; } = "";

    public string ServiceUsername { get; set; } = "";

    public string ServicePassword { get; set; } = "";

    public string UserGroup { get; set; } = "onesclusterconsole_user";

    public bool PersonalAccessOnly { get; set; }

    public List<string> AdminGroups { get; set; } = [];

    public List<AccessRule> Rules { get; set; } = [];

    public string QualifiedUsername =>
        !string.IsNullOrEmpty(ServiceUsername) && !ServiceUsername.Contains('\\') && !ServiceUsername.Contains('@') && !string.IsNullOrEmpty(Domain)
            ? $"{Domain}\\{ServiceUsername}"
            : ServiceUsername;
}

public sealed class AccessRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "";

    public string? UserSid { get; set; }

    public Guid? InfobaseId { get; set; }

    public List<string> Groups { get; set; } = [];

    public ConsoleRole Role { get; set; } = ConsoleRole.Viewer;

    [System.Text.Json.Serialization.JsonIgnore]
    public ConsoleRole EffectiveRole => UserSid is not null && Role > ConsoleRole.Operator ? ConsoleRole.Operator : Role;

    /// <summary>Группы серверов из реестра (поле "Группа"). Пусто вместе с Servers — все серверы.</summary>
    public List<string> ServerGroups { get; set; } = [];

    /// <summary>Адреса RAS ("host:port") или имена хостов.</summary>
    public List<string> Servers { get; set; } = [];

    /// <summary>Имена или GUID кластеров 1С. Если список пуст — доступны все кластеры на разрешённых серверах.</summary>
    public List<string> Clusters { get; set; } = [];

    public bool ViewLicenses { get; set; }

    public bool ViewRepositories { get; set; }
}

/// <summary>Документ динамических правил доступа AD и администраторов (хранится в data/access-rules.json).</summary>
public sealed class AccessRulesDocument
{
    public Guid Revision { get; init; } = Guid.NewGuid();

    public bool PersonalAccessOnly { get; set; }
    public List<string> AdminGroups { get; set; } = [];

    public List<AccessRule> Rules { get; set; } = [];
}

/// <summary>Секция "AuditLog".</summary>
public sealed class AuditLogConfig
{
    public int RetentionDays { get; set; } = 180;
}

/// <summary>Параметры проверки наличия баз данных на СУБД (MSSQL, PostgreSQL).</summary>
public sealed class DbmsConfig
{
    public string[] SqlSnapshotServers { get; set; } = [];
    public string DefaultSqlUsername { get; set; } = "";
    public string DefaultSqlPassword { get; set; } = "";
    public string DefaultPgUsername { get; set; } = "";
    public string DefaultPgPassword { get; set; } = "";
    public int ConnectionTimeoutSeconds { get; set; } = 3;
    public bool TrustServerCertificate { get; set; } = true;
}

