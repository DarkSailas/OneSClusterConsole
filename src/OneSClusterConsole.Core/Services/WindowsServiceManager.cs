using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>
/// Службы ragent, ras и crserver на удалённом сервере через WMI (root\cimv2, Win32_Service).
/// Работает от учётной записи службы консоли: ей нужны права администратора на серверах 1С.
/// </summary>
public sealed partial class WindowsServiceManager(IOptions<ConsoleConfig> options) : IWindowsServiceManager
{
    // Запрос постоянный: имя службы от пользователя в WQL не попадает, служба ищется в результате.
    private const string ServicesQuery =
        "SELECT Name, DisplayName, State, StartMode, StartName, PathName, ProcessId FROM Win32_Service " +
        "WHERE PathName LIKE '%ragent.exe%' OR PathName LIKE '%ras.exe%' OR PathName LIKE '%crserver.exe%'";

    private readonly ServicesConfig _config = options.Value.Services;

    public Task<IReadOnlyList<OneSWindowsService>> GetServicesAsync(string host, CancellationToken ct = default) =>
        RunWmiAsync(host, () =>
        {
            var scope = Connect(host);
            var services = new List<OneSWindowsService>();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(ServicesQuery), EnumerationOptions());
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    if (ToService(host, item) is { } service)
                    {
                        services.Add(service);
                    }
                }
            }
            return (IReadOnlyList<OneSWindowsService>)services
                .OrderBy(s => s.Kind)
                .ThenBy(s => s.Port)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, ct);

    public Task<IReadOnlyList<WindowsServiceState>> GetServicesByNameAsync(string host, IReadOnlyCollection<string> names, CancellationToken ct = default)
    {
        var valid = names.Where(n => ServiceNameRegex().IsMatch(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (valid.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<WindowsServiceState>>([]);
        }
        // Имена берутся из appsettings.json и проверены регулярным выражением: кавычки и обратная косая в WQL не попадут.
        string query = "SELECT Name, DisplayName, State, StartMode, StartName, PathName, ProcessId FROM Win32_Service WHERE "
            + string.Join(" OR ", valid.Select(n => $"Name = '{n}'"));
        return RunWmiAsync(host, () =>
        {
            var scope = Connect(host);
            var services = new List<WindowsServiceState>();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query), EnumerationOptions());
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    services.Add(new WindowsServiceState
                    {
                        Name = item["Name"]?.ToString() ?? "",
                        DisplayName = item["DisplayName"]?.ToString() ?? "",
                        State = item["State"]?.ToString() ?? "",
                        StartMode = item["StartMode"]?.ToString() ?? "",
                        StartName = item["StartName"]?.ToString() ?? "",
                        PathName = item["PathName"]?.ToString() ?? "",
                        ProcessId = item["ProcessId"] is { } pid ? Convert.ToUInt32(pid) : 0,
                    });
                }
            }
            return (IReadOnlyList<WindowsServiceState>)services.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }, ct);
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.\- ]{1,256}$")]
    private static partial Regex ServiceNameRegex();

    private static OneSWindowsService? ToService(string host, ManagementObject item)
    {
        string pathName = item["PathName"]?.ToString() ?? "";
        if (ServiceCommandLine.KindOf(pathName) is not { } kind)
        {
            return null;
        }
        var service = new OneSWindowsService
        {
            Host = host,
            Name = item["Name"]?.ToString() ?? "",
            DisplayName = item["DisplayName"]?.ToString() ?? "",
            State = item["State"]?.ToString() ?? "",
            StartMode = item["StartMode"]?.ToString() ?? "",
            StartName = item["StartName"]?.ToString() ?? "",
            ProcessId = item["ProcessId"] is { } pid ? Convert.ToUInt32(pid) : 0,
        };
        return ServiceCommandLine.Describe(service, kind, pathName);
    }

    private System.Management.EnumerationOptions EnumerationOptions() => new()
    {
        Timeout = TimeSpan.FromSeconds(_config.WmiTimeoutSeconds),
        ReturnImmediately = false,
    };

    private ManagementScope Connect(string host) => ConnectHost(host, _config.WmiTimeoutSeconds);

    internal static ManagementScope ConnectHost(string host, int timeout)
    {
        var scope = new ManagementScope($@"\\{host}\root\cimv2", new ConnectionOptions
        {
            Timeout = TimeSpan.FromSeconds(timeout),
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
                throw new ServiceControlException($"Нет доступа к WMI на {host}: учётной записи службы консоли нужны права администратора на этом сервере.", ex);
            }
            catch (COMException ex)
            {
                throw new ServiceControlException($"WMI на {host} недоступен: {ex.Message}", ex);
            }
            catch (ManagementException ex)
            {
                throw new ServiceControlException($"Ошибка WMI на {host}: {ex.Message}", ex);
            }
        }, ct);

}
