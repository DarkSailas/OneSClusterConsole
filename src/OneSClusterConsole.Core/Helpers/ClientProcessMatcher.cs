using System.Text.RegularExpressions;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Helpers;

/// <summary>Сеанс кластера, для которого ищется процесс клиента на компьютере пользователя.</summary>
public sealed record ClientSessionRef(Guid SessionId, string AppId, DateTime StartedAt, string InfobaseName, string UserName);

/// <summary>Итог сопоставления одного сеанса.</summary>
public sealed record ClientProcessMatch(ClientKillStatus Status, RemoteClientProcess? Process, string Reason);

/// <summary>
/// Сопоставляет сеансы 1С с процессами клиента на одном компьютере.
/// RAS не отдаёт PID клиента, поэтому процесс ищется по исполняемому файлу, базе в командной строке
/// и времени запуска: процесс стартует незадолго до начала сеанса. Владелец должен совпадать с пользователем
/// сеанса; при недоступной командной строке используем владельца и время. При сомнении процесс не выбирается.
/// </summary>
public static partial class ClientProcessMatcher
{
    /// <summary>Допустимое расхождение часов клиента и сервера 1С.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    /// <summary>Если другой свободный процесс ближе к сеансу, чем на эту величину, выбор считается неоднозначным.</summary>
    public static readonly TimeSpan AmbiguityGap = TimeSpan.FromSeconds(30);

    /// <summary>Исполняемые файлы клиентов 1С: только их консоль запрашивает и завершает на компьютерах.</summary>
    public static readonly IReadOnlyList<string> ClientExecutables = ["1cv8c.exe", "1cv8.exe"];

    /// <summary>Исполняемый файл клиента для приложения сеанса; null — сеанс не клиентский и на компьютере не завершается.</summary>
    public static string? ExecutableFor(string? appId) => appId switch
    {
        "1CV8C" => "1cv8c.exe",
        "1CV8" => "1cv8.exe",
        _ => null,
    };

    public static bool IsClientApp(string? appId) => ExecutableFor(appId) is not null;

    /// <summary>Имя компьютера из сеанса: только буквы, цифры, точка и дефис (уходит в путь WMI и UNC).</summary>
    public static bool IsValidHost(string? host) => !string.IsNullOrWhiteSpace(host) && HostRegex().IsMatch(host);

    /// <summary>Базы, явно указанные в командной строке клиента (Ref= или /S сервер\база).</summary>
    public static IReadOnlyList<string> ReferencedInfobases(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return [];
        }
        var names = new List<string>();
        foreach (Match m in RefRegex().Matches(commandLine))
        {
            names.Add(m.Groups["name"].Value.Trim());
        }
        foreach (Match m in ServerPathRegex().Matches(commandLine))
        {
            names.Add(m.Groups["name"].Value.Trim());
        }
        return names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Сопоставляет все сеансы одного компьютера с его процессами: каждый процесс достаётся не более чем одному сеансу,
    /// ближайшие по времени пары выбираются первыми. Возвращает итог для каждого переданного сеанса.
    /// </summary>
    public static IReadOnlyDictionary<Guid, ClientProcessMatch> Match(
        IReadOnlyList<ClientSessionRef> sessions,
        IReadOnlyList<RemoteClientProcess> processes,
        TimeSpan maxStartDelay)
    {
        var result = new Dictionary<Guid, ClientProcessMatch>();
        var candidates = new Dictionary<Guid, List<(RemoteClientProcess Process, TimeSpan Distance)>>();

        foreach (var session in sessions)
        {
            if (ExecutableFor(session.AppId) is not { } exe)
            {
                result[session.SessionId] = new ClientProcessMatch(ClientKillStatus.Skipped, null, "Сеанс не клиентский — на компьютере не завершается.");
                continue;
            }
            var list = new List<(RemoteClientProcess, TimeSpan)>();
            foreach (var process in processes)
            {
                if (!string.Equals(process.Name, exe, StringComparison.OrdinalIgnoreCase)
                    || !OwnerMatches(process.Owner, session.UserName)
                    || string.IsNullOrWhiteSpace(process.OwnerSid)
                    || process.CreatedAt == DateTime.MinValue
                    || (exe == "1cv8.exe" && DesignerRegex().IsMatch(process.CommandLine ?? ""))
                    || !InfobaseCompatible(process.CommandLine, session.InfobaseName))
                {
                    continue;
                }
                var gap = session.StartedAt - process.CreatedAt;
                if (gap < -ClockSkew || gap > maxStartDelay)
                {
                    continue;
                }
                list.Add((process, gap.Duration()));
            }
            candidates[session.SessionId] = list;
        }

        // Ближайшие пары первыми: процесс уходит одному сеансу, остальные его уже не получат.
        var assigned = new Dictionary<Guid, (RemoteClientProcess Process, TimeSpan Distance)>();
        var taken = new HashSet<uint>();
        foreach (var (sessionId, process, distance) in candidates
                     .SelectMany(c => c.Value.Select(v => (SessionId: c.Key, v.Process, v.Distance)))
                     .OrderBy(p => p.Distance))
        {
            if (assigned.ContainsKey(sessionId) || taken.Contains(process.ProcessId))
            {
                continue;
            }
            assigned[sessionId] = (process, distance);
            taken.Add(process.ProcessId);
        }

        foreach (var (sessionId, list) in candidates)
        {
            if (!assigned.TryGetValue(sessionId, out var chosen))
            {
                result[sessionId] = new ClientProcessMatch(ClientKillStatus.NotFound, null, list.Count == 0
                    ? "Процесс клиента, запущенный к началу сеанса, на компьютере не найден."
                    : "Подходящие процессы относятся к другим сеансам этого компьютера.");
                continue;
            }

            // Другой процесс почти так же близко по времени — свободный (сеанс другого кластера) или отданный соседнему
            // сеансу того же пользователя (пары можно переставить): не угадываем.
            bool ambiguous = list.Any(c => c.Process.ProcessId != chosen.Process.ProcessId
                                           && (c.Distance - chosen.Distance).Duration() < AmbiguityGap);
            result[sessionId] = ambiguous
                ? new ClientProcessMatch(ClientKillStatus.Ambiguous, null, "Несколько процессов клиента запущены почти одновременно — выбрать один нельзя.")
                : new ClientProcessMatch(ClientKillStatus.Ready, chosen.Process, "");
        }
        return result;
    }

    private static bool OwnerMatches(string? owner, string? userName)
    {
        string ownerAccount = AccountName(owner);
        string sessionAccount = AccountName(userName);
        return ownerAccount.Length > 0 && sessionAccount.Length > 0
            && string.Equals(ownerAccount, sessionAccount, StringComparison.OrdinalIgnoreCase);
    }

    private static string AccountName(string? account)
    {
        string value = account?.Trim() ?? "";
        return value[(value.LastIndexOf('\\') + 1)..];
    }

    private static bool InfobaseCompatible(string? commandLine, string infobaseName)
    {
        var referenced = ReferencedInfobases(commandLine);
        return referenced.Count == 0
            || string.IsNullOrEmpty(infobaseName)
            || referenced.Any(n => string.Equals(n, infobaseName, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-]{0,253}$")]
    private static partial Regex HostRegex();

    [GeneratedRegex(@"\bRef\s*=\s*""{0,2}(?<name>[^"";]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RefRegex();

    [GeneratedRegex(@"(?:^|\s)/S\s*(?:""[^""\\/]+[\\/](?<name>[^""]+)""|[^""\\/\s]+[\\/](?<name>[^""\s]+))", RegexOptions.IgnoreCase)]
    private static partial Regex ServerPathRegex();

    [GeneratedRegex(@"\bDESIGNER\b", RegexOptions.IgnoreCase)]
    private static partial Regex DesignerRegex();
}
