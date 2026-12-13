using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Tests.Core;

/// <summary>Службы в памяти вместо WMI: запоминает вызовы управления.</summary>
internal sealed class FakeWindowsServiceManager : IWindowsServiceManager
{
    public List<OneSWindowsService> Services { get; } = [];

    /// <summary>Хосты, на которых WMI «недоступен».</summary>
    public HashSet<string> UnreachableHosts { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<OneSWindowsService>> GetServicesAsync(string host, CancellationToken ct = default) =>
        UnreachableHosts.Contains(host)
            ? Task.FromException<IReadOnlyList<OneSWindowsService>>(new UnauthorizedAccessException("Отказано в доступе"))
            : Task.FromResult<IReadOnlyList<OneSWindowsService>>(Services.Where(s => s.Host == host).ToList());

    /// <summary>Службы ключей по хостам для GetServicesByNameAsync.</summary>
    public Dictionary<string, List<WindowsServiceState>> NamedServices { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<WindowsServiceState>> GetServicesByNameAsync(string host, IReadOnlyCollection<string> names, CancellationToken ct = default) =>
        UnreachableHosts.Contains(host)
            ? Task.FromException<IReadOnlyList<WindowsServiceState>>(new ServiceControlException($"WMI на {host} недоступен: RPC-сервер недоступен"))
            : Task.FromResult<IReadOnlyList<WindowsServiceState>>(
                NamedServices.GetValueOrDefault(host, []).Where(s => names.Contains(s.Name, StringComparer.OrdinalIgnoreCase)).ToList());
}
