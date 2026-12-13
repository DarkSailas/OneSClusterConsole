using System.Diagnostics;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Web.Probe;

/// <summary>
/// Проверка протокола RAS на реальном сервере без запуска службы:
///   OneSClusterConsole.Web.exe probe host[:port] [--user имя]
/// Пароль администратора кластера берётся из переменной окружения ONESCC_CLUSTER_PASSWORD
/// (не из командной строки, чтобы он не попал в список процессов и историю).
/// Только чтение: никакие изменения в кластере не выполняются.
/// </summary>
public static class RasProbe
{
    public const string PasswordVariable = "ONESCC_CLUSTER_PASSWORD";
    public const string InfobasePasswordVariable = "ONESCC_IB_PASSWORD";

    public static bool IsProbe(string[] args) => args.Length > 0 && string.Equals(args[0], "probe", StringComparison.OrdinalIgnoreCase);

    public static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length < 2)
        {
            Console.WriteLine("Использование: OneSClusterConsole.Web.exe probe host[:port] [--user имя] [--ib-user имя]");
            Console.WriteLine($"Пароли: администратора кластера — {PasswordVariable}, администратора ИБ — {InfobasePasswordVariable}.");
            return 2;
        }

        var (host, port) = ParseAddress(args[1]);
        string user = ReadOption(args, "--user") ?? "";
        string password = Environment.GetEnvironmentVariable(PasswordVariable) ?? "";
        var credentials = new RasCredentials(user, password);
        string? ibUser = ReadOption(args, "--ib-user");
        var ibCredentials = ibUser is null ? null : new RasCredentials(ibUser, Environment.GetEnvironmentVariable(InfobasePasswordVariable) ?? "");

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        var ct = cancel.Token;

        await using var client = new RasClient(host, port, new RasConnectionOptions
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            RequestTimeout = TimeSpan.FromSeconds(30),
        });

        int failures = 0;
        Console.WriteLine($"RAS {host}:{port}");

        var clusters = await StepAsync("Кластеры", () => client.GetClustersAsync(ct), list => $"{list.Count} шт.");
        if (clusters is null)
        {
            return 1;
        }
        Console.WriteLine($"  Версия сервиса RAS: {client.EndpointVersion}");
        await StepAsync("Версия агента", () => client.GetAgentVersionAsync(ct), v => v);

        foreach (var cluster in clusters)
        {
            Console.WriteLine();
            Console.WriteLine($"Кластер \"{cluster.Name}\" {cluster.Host}:{cluster.Port} ({cluster.Id})");

            bool authenticated = await StepAsync($"Аутентификация ({credentials})", async () =>
            {
                await client.AuthenticateClusterAsync(cluster.Id, credentials, ct);
                return true;
            }, _ => "OK") is true;
            if (!authenticated && credentials != RasCredentials.Empty)
            {
                authenticated = await StepAsync("Аутентификация (<пусто>)", async () =>
                {
                    await client.AuthenticateClusterAsync(cluster.Id, RasCredentials.Empty, ct);
                    return true;
                }, _ => "OK") is true;
            }
            if (!authenticated)
            {
                continue;
            }

            var infobases = await StepAsync("Информационные базы", () => client.GetInfobasesAsync(cluster.Id, ct), l => $"{l.Count}");
            await StepAsync("Рабочие серверы", () => client.GetWorkingServersAsync(cluster.Id, ct), l => $"{l.Count}: {string.Join(", ", l.Select(s => $"{s.Name} {s.AgentHost}:{s.AgentPort}"))}");
            await StepAsync("Рабочие процессы", () => client.GetWorkingProcessesAsync(cluster.Id, ct), l => $"{l.Count}: {string.Join(", ", l.Select(p => $"{p.Host}:{p.Port} pid {p.Pid}"))}");
            await StepAsync("Менеджеры кластера", () => client.GetManagersAsync(cluster.Id, ct), l => $"{l.Count}");
            await StepAsync("Сервисы кластера", () => client.GetServicesAsync(cluster.Id, ct), l => $"{l.Count}");
            await StepAsync("Сеансы", () => client.GetSessionsAsync(cluster.Id, ct), l => $"{l.Count}, лицензий {l.Sum(s => s.Licenses.Count)}" +
                (l.Count > 0 ? $"; пример: №{l[0].Number} {l[0].UserName} {l[0].AppId} {l[0].Host} начало {l[0].StartedAt:g} IP {l[0].ClientIpAddress} лицензия \"{l[0].Licenses.FirstOrDefault()?.ShortPresentation}\"" : ""));
            await StepAsync("Соединения", () => client.GetConnectionsAsync(cluster.Id, ct), l => $"{l.Count}" +
                (l.Count > 0 ? $"; пример: №{l[0].Number} {l[0].Application} {l[0].Host} с {l[0].ConnectedAt:g} сеанс {l[0].SessionNumber}" : ""));
            await StepAsync("Блокировки", () => client.GetLocksAsync(cluster.Id, ct), l => $"{l.Count}" +
                (l.Count > 0 ? $"; пример: \"{l[0].Description}\" с {l[0].LockedAt:g}" : ""));
            await StepAsync("Администраторы кластера", () => client.GetClusterAdminsAsync(cluster.Id, ct), l => $"{l.Count}");

            if (infobases is { Count: > 0 })
            {
                var first = infobases[0];
                if (ibCredentials is not null)
                {
                    await StepAsync($"Учётные данные ИБ ({ibCredentials})", async () =>
                    {
                        await client.AuthenticateInfobaseAsync(cluster.Id, ibCredentials, ct);
                        return true;
                    }, _ => "OK");
                }
                await StepAsync($"Карточка ИБ \"{first.Name}\"", () => client.GetInfobaseAsync(cluster.Id, first.Id, ct),
                    i => $"{i.Dbms} {i.DbServer}/{i.DbName}, вход запрещён: {i.SessionsDeny}, регламентные запрещены: {i.ScheduledJobsDeny}",
                    expectedFailure: true);
                await StepAsync($"Сеансы ИБ \"{first.Name}\"", () => client.GetInfobaseSessionsAsync(cluster.Id, first.Id, ct), l => $"{l.Count}");
            }
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "Проверка завершена без ошибок протокола." : $"Ошибок протокола: {failures}.");
        return failures == 0 ? 0 : 1;

        async Task<T?> StepAsync<T>(string title, Func<Task<T>> action, Func<T, string> describe, bool expectedFailure = false)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var result = await action();
                Console.WriteLine($"  [ OK ] {title}: {describe(result)} ({watch.ElapsedMilliseconds} мс)");
                return result;
            }
            catch (RasServerException ex)
            {
                // Отказ сервера (права, нет ИБ) — не ошибка протокола.
                Console.WriteLine($"  [1С  ] {title}: {ex.Message}{(expectedFailure ? " (для базы с администратором нужны учётные данные ИБ)" : "")}");
                return default;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures++;
                Console.WriteLine($"  [FAIL] {title}: {ex.GetType().Name}: {ex.Message}");
                return default;
            }
        }
    }

    internal static (string Host, int Port) ParseAddress(string value)
    {
        int colon = value.LastIndexOf(':');
        if (colon > 0 && int.TryParse(value[(colon + 1)..], out int port))
        {
            return (value[..colon], port);
        }
        return (value, 1545);
    }

    private static string? ReadOption(string[] args, string name)
    {
        int index = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
