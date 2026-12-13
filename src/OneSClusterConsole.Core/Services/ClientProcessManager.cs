using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>
/// Процессы клиентов 1С на компьютерах пользователей через WMI (root\cimv2, Win32_Process, Win32_UserProfile).
/// Работает от учётной записи службы консоли: ей нужны права администратора на этих компьютерах.
/// Затрагиваются только 1cv8c.exe и 1cv8.exe; службы 1С (ragent, rmngr, rphost, ras) запрос не возвращает.
/// </summary>
public sealed partial class ClientProcessManager(IOptions<ConsoleConfig> options, ILogger<ClientProcessManager> logger) : IClientProcessManager
{
    // Запросы постоянные: в WQL попадают только числа и SID, проверенный регулярным выражением.
    // Handle (ключ Win32_Process) обязателен: без него у объекта нет пути и InvokeMethod (GetOwner, Terminate) бросает InvalidOperationException.
    private const string ClientsQuery =
        "SELECT Handle, ProcessId, Name, CommandLine, CreationDate FROM Win32_Process WHERE Name = '1cv8c.exe' OR Name = '1cv8.exe'";

    // Для проверки перед очисткой кэша: любой клиент 1С пользователя держит файлы кэша.
    private const string AnyClientQuery =
        "SELECT Handle, ProcessId, Name FROM Win32_Process WHERE Name = '1cv8c.exe' OR Name = '1cv8.exe' OR Name = '1cv8s.exe'";

    private readonly ClientsConfig _config = options.Value.Clients;

    public Task<IReadOnlyList<RemoteClientProcess>> GetClientProcessesAsync(string host, CancellationToken ct = default)
    {
        EnsureHost(host);
        return RunWmiAsync<IReadOnlyList<RemoteClientProcess>>(host, () =>
        {
            var scope = Connect(host);
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(ClientsQuery), EnumerationOptions());
            using var results = searcher.Get();
            var list = new List<RemoteClientProcess>();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    ct.ThrowIfCancellationRequested();
                    var (owner, sid) = ReadOwner(item);
                    list.Add(new RemoteClientProcess(
                        host,
                        Convert.ToUInt32(item["ProcessId"]),
                        item["Name"]?.ToString() ?? "",
                        item["CommandLine"]?.ToString() ?? "",
                        ReadCreationDate(item),
                        owner,
                        sid));
                }
            }
            return list;
        }, ct);
    }

    public async Task TerminateAsync(RemoteClientProcess expected, CancellationToken ct = default)
    {
        string host = expected.Host;
        uint processId = expected.ProcessId;
        EnsureHost(host);
        // SID и время запуска обязательны для защиты от повторного PID; WMI может скрывать командную строку.
        if (string.IsNullOrWhiteSpace(expected.OwnerSid) || expected.CreatedAt == DateTime.MinValue)
        {
            throw new ServiceControlException($"У процесса {processId} на {host} не прочитаны владелец или время запуска — не завершён.");
        }
        var scope = await RunWmiAsync(host, () => Connect(host), ct).ConfigureAwait(false);
        string query = $"SELECT Handle, ProcessId, Name, CommandLine, CreationDate FROM Win32_Process WHERE ProcessId = {processId}";

        uint code = await RunWmiAsync(host, () =>
        {
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query), EnumerationOptions());
            using var results = searcher.Get();
            var process = results.Cast<ManagementObject>().FirstOrDefault()
                ?? throw new ServiceControlException($"Процесс {processId} на {host} уже завершён.");
            using (process)
            {
                // PID мог достаться другому процессу после предпросмотра (в том числе конфигуратору):
                // сверяем имя, доступную в предпросмотре командную строку, SID владельца и время запуска.
                string name = process["Name"]?.ToString() ?? "";
                string commandLine = process["CommandLine"]?.ToString() ?? "";
                if (!ClientProcessMatcher.ClientExecutables.Contains(name, StringComparer.OrdinalIgnoreCase)
                    || !string.Equals(name, expected.Name, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(expected.CommandLine)
                        && !string.Equals(commandLine, expected.CommandLine, StringComparison.Ordinal))
                    || (ReadCreationDate(process) - expected.CreatedAt).Duration() > TimeSpan.FromSeconds(1)
                    || !string.Equals(ReadOwner(process).Sid, expected.OwnerSid, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ServiceControlException($"Процесс {processId} на {host} уже не тот клиент 1С, что в предпросмотре — не завершён.");
                }
                using var args = process.GetMethodParameters("Terminate");
                args["Reason"] = 1u;
                using var output = process.InvokeMethod("Terminate", args, null);
                return Convert.ToUInt32(output?["ReturnValue"] ?? 8u);
            }
        }, ct).ConfigureAwait(false);

        if (code != 0)
        {
            throw new ServiceControlException($"Не удалось завершить процесс {processId} на {host}: {DescribeTerminateCode(code)} (код {code}).");
        }

        // Процесс уже получил Terminate: ожидание выхода ограничено таймаутом и отменой запроса не прерывается,
        // чтобы вызывающий успел записать аудит и закрыть сеанс.
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(1, _config.ExitTimeoutSeconds));
        while (true)
        {
            bool exists = await RunWmiAsync(host, () =>
            {
                using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query), EnumerationOptions());
                using var results = searcher.Get();
                return results.Count > 0;
            }, CancellationToken.None).ConfigureAwait(false);
            if (!exists)
            {
                logger.LogInformation("Процесс {ProcessId} на {Host} завершён", processId, host);
                return;
            }
            if (DateTime.UtcNow >= deadline)
            {
                throw new ServiceControlException($"Процесс {processId} на {host} не завершился за {_config.ExitTimeoutSeconds} с.");
            }
            await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
        }
    }

    public Task<ClientCacheClearResult> ClearUserCacheAsync(string host, string ownerSid, CancellationToken ct = default)
    {
        EnsureHost(host);
        if (!SidRegex().IsMatch(ownerSid ?? ""))
        {
            return Task.FromResult(new ClientCacheClearResult(false, 0, "Владелец процесса неизвестен — кэш не очищен."));
        }

        return RunWmiAsync(host, () =>
        {
            var scope = Connect(host);

            // Кэш занят, пока у пользователя открыт любой клиент 1С: удалять его наполовину нельзя.
            using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(AnyClientQuery), EnumerationOptions()))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject item in results)
                {
                    using (item)
                    {
                        string sid = ReadOwner(item).Sid;
                        if (string.Equals(sid, ownerSid, StringComparison.OrdinalIgnoreCase))
                        {
                            return new ClientCacheClearResult(false, 0, "У пользователя на компьютере открыт другой клиент 1С — кэш не очищен.");
                        }
                        // Владельца не прочитать — это может быть клиент того же пользователя: кэш не трогаем.
                        if (sid.Length == 0)
                        {
                            return new ClientCacheClearResult(false, 0, "Не удалось определить владельца одного из клиентов 1С на компьютере — кэш не очищен.");
                        }
                    }
                }
            }

            string? localPath;
            using (var searcher = new ManagementObjectSearcher(scope,
                       new ObjectQuery($"SELECT LocalPath FROM Win32_UserProfile WHERE SID = '{ownerSid}'"), EnumerationOptions()))
            using (var results = searcher.Get())
            {
                var profile = results.Cast<ManagementObject>().FirstOrDefault();
                using (profile)
                {
                    localPath = profile?["LocalPath"]?.ToString();
                }
            }
            if (localPath is null || !ProfilePathRegex().IsMatch(localPath) || localPath.Contains(".."))
            {
                return new ClientCacheClearResult(false, 0, "Профиль пользователя на компьютере не найден — кэш не очищен.");
            }

            // C:\Users\ivanov → \\host\C$\Users\ivanov: работает от той же учётной записи через административный ресурс.
            string unc = $@"\\{host}\{localPath[0]}$\{localPath[3..]}";
            // Directory.Exists молчит и при отказе в доступе: без видимого профиля «кэш пуст» сказать нельзя.
            if (!Directory.Exists(unc))
            {
                return new ClientCacheClearResult(false, 0, $"Профиль {localPath} на {host} недоступен через {localPath[0]}$ — кэш не очищен.");
            }
            var result = ClientCacheCleaner.Clear(unc, ct);
            logger.LogInformation("Кэш 1С профиля {Sid} на {Host}: удалено папок {Removed}, очищен {Cleared}", ownerSid, host, result.RemovedFolders, result.Cleared);
            return result;
        }, ct);
    }

    private static (string Owner, string Sid) ReadOwner(ManagementObject process)
    {
        string owner = "", sid = "";
        try
        {
            using var result = process.InvokeMethod("GetOwner", null, null);
            if (result is not null && Convert.ToUInt32(result["ReturnValue"]) == 0)
            {
                string domain = result["Domain"]?.ToString() ?? "";
                string user = result["User"]?.ToString() ?? "";
                owner = domain.Length > 0 ? $@"{domain}\{user}" : user;
            }
            using var sidResult = process.InvokeMethod("GetOwnerSid", null, null);
            if (sidResult is not null && Convert.ToUInt32(sidResult["ReturnValue"]) == 0)
            {
                sid = sidResult["Sid"]?.ToString() ?? "";
            }
        }
        catch (ManagementException)
        {
            // Процесс завершился между выборкой и запросом владельца — владелец остаётся пустым.
        }
        return (owner, sid);
    }

    private static DateTime ReadCreationDate(ManagementBaseObject process) =>
        process["CreationDate"]?.ToString() is { Length: > 0 } dmtf
            ? ManagementDateTimeConverter.ToDateTime(dmtf)
            : DateTime.MinValue;

    private static void EnsureHost(string host)
    {
        if (!ClientProcessMatcher.IsValidHost(host))
        {
            throw new ArgumentException($"Недопустимое имя компьютера: {host}");
        }
    }

    private System.Management.EnumerationOptions EnumerationOptions() => new()
    {
        Timeout = TimeSpan.FromSeconds(_config.WmiTimeoutSeconds),
        ReturnImmediately = false,
    };

    private ManagementScope Connect(string host)
    {
        var scope = new ManagementScope($@"\\{host}\root\cimv2", new ConnectionOptions
        {
            Timeout = TimeSpan.FromSeconds(_config.WmiTimeoutSeconds),
            Impersonation = ImpersonationLevel.Impersonate,
            Authentication = AuthenticationLevel.PacketPrivacy,
            EnablePrivileges = true,
        });
        scope.Connect();
        return scope;
    }

    /// <summary>Синхронный вызов WMI в пуле потоков; ошибки WMI — в <see cref="ServiceControlException"/>.</summary>
    private static Task<T> RunWmiAsync<T>(string host, Func<T> action, CancellationToken ct) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return action();
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new ServiceControlException($"Нет доступа к {host}: учётной записи службы консоли нужны права администратора на этом компьютере.", ex);
            }
            catch (COMException ex)
            {
                throw new ServiceControlException($"WMI на {host} недоступен: {ex.Message}", ex);
            }
            catch (ManagementException ex)
            {
                throw new ServiceControlException($"Ошибка WMI на {host}: {ex.Message}", ex);
            }
            catch (IOException ex)
            {
                throw new ServiceControlException($"Ошибка доступа к файлам на {host}: {ex.Message}", ex);
            }
        }, ct);

    private static string DescribeTerminateCode(uint code) => code switch
    {
        2 => "доступ запрещён",
        3 => "недостаточно прав",
        9 => "путь не найден",
        21 => "неверный параметр",
        _ => "ошибка Win32_Process",
    };

    [GeneratedRegex(@"^S-1-[0-9]+(-[0-9]+)+$")]
    private static partial Regex SidRegex();

    [GeneratedRegex(@"^[A-Za-z]:\\[^:*?""<>|]+$")]
    private static partial Regex ProfilePathRegex();
}
