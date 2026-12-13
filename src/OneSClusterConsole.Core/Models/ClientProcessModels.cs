namespace OneSClusterConsole.Core.Models;

/// <summary>Процесс клиента 1С (1cv8c.exe, 1cv8.exe) на компьютере пользователя, прочитанный через WMI.</summary>
public sealed record RemoteClientProcess(
    string Host,
    uint ProcessId,
    string Name,
    string CommandLine,
    DateTime CreatedAt,
    string Owner,
    string OwnerSid);

/// <summary>Состояние строки плана: что будет сделано с сеансом.</summary>
public enum ClientKillStatus
{
    /// <summary>Процесс найден однозначно, его можно завершить.</summary>
    Ready,

    /// <summary>Сеанс не клиентский (сервер администрирования, фоновое задание, веб-клиент и т. п.) — на компьютере не завершается.</summary>
    Skipped,

    /// <summary>Подходящего процесса на компьютере нет (клиент уже закрыт или запущен не оттуда).</summary>
    NotFound,

    /// <summary>Подходят несколько процессов — завершать наугад нельзя.</summary>
    Ambiguous,

    /// <summary>Компьютер недоступен по WMI или ошибка запроса.</summary>
    Error,
}

/// <summary>Строка предпросмотра: сеанс и найденный для него процесс.</summary>
public sealed record ClientKillPlanItem
{
    public Guid SessionId { get; init; }
    public int SessionNumber { get; init; }
    public string UserName { get; init; } = "";
    public string AppId { get; init; } = "";
    public string Host { get; init; } = "";
    public string InfobaseName { get; init; } = "";
    public DateTime SessionStartedAt { get; init; }
    public ClientKillStatus Status { get; init; }
    public string Reason { get; init; } = "";
    public uint ProcessId { get; init; }
    public string ProcessName { get; init; } = "";
    public DateTime? ProcessStartedAt { get; init; }
    public string ProcessOwner { get; init; } = "";
}

/// <summary>Сеанс и процесс, подтверждённые пользователем в предпросмотре.</summary>
public sealed record ClientKillTarget(Guid SessionId, uint ProcessId);

/// <summary>Итог по одному сеансу.</summary>
public sealed record ClientKillResult
{
    public Guid SessionId { get; init; }
    public int SessionNumber { get; init; }
    public string UserName { get; init; } = "";
    public string Host { get; init; } = "";
    public uint ProcessId { get; init; }
    public bool ProcessKilled { get; init; }
    public bool SessionTerminated { get; init; }

    /// <summary>null — очистка не запрашивалась.</summary>
    public bool? CacheCleared { get; init; }

    public string Message { get; init; } = "";
}

/// <summary>Результат очистки кэша 1С пользователя на компьютере.</summary>
public sealed record ClientCacheClearResult(bool Cleared, int RemovedFolders, string Message);
