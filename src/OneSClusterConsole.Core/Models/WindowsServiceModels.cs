namespace OneSClusterConsole.Core.Models;

/// <summary>Вид службы 1С по исполняемому файлу.</summary>
public enum OneSServiceKind
{
    /// <summary>ragent.exe — агент сервера (кластер).</summary>
    Agent,

    /// <summary>ras.exe — сервер администрирования.</summary>
    Ras,

    /// <summary>crserver.exe — сервер хранилища конфигураций.</summary>
    Crserver,
}

/// <summary>Служба Windows с платформой 1С и параметрами из её командной строки.</summary>
public sealed record OneSWindowsService
{
    public string Host { get; init; } = "";
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public OneSServiceKind Kind { get; init; }

    /// <summary>Running, Stopped, Start Pending, Stop Pending и т. д. (Win32_Service.State).</summary>
    public string State { get; init; } = "";

    /// <summary>Auto, Manual, Disabled.</summary>
    public string StartMode { get; init; } = "";

    /// <summary>Учётная запись службы.</summary>
    public string StartName { get; init; } = "";

    public uint ProcessId { get; init; }
    public string PlatformVersion { get; init; } = "";

    /// <summary>x64 или x86 по каталогу установки (Program Files / Program Files (x86)); пусто, если каталог нестандартный.</summary>
    public string Bitness { get; init; } = "";

    /// <summary>ragent: -port; ras: --port; crserver: -port.</summary>
    public int? Port { get; init; }

    /// <summary>ragent: -regport (менеджер кластера).</summary>
    public int? RegPort { get; init; }

    /// <summary>ragent: -range.</summary>
    public string PortRange { get; init; } = "";

    /// <summary>ragent и crserver: -d.</summary>
    public string Directory { get; init; } = "";

    /// <summary>ras: адрес агента, к которому он подключается (host:port).</summary>
    public string AgentAddress { get; init; } = "";

    public string CommandLine { get; init; } = "";
}

/// <summary>Ошибка WMI при работе со службами удалённого сервера (нет доступа, RPC недоступен и т. п.).</summary>
public sealed class ServiceControlException(string message, Exception? inner = null) : Exception(message, inner);
