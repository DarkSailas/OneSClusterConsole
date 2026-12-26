using System.Collections.Concurrent;
using System.Management;
using System.Text.RegularExpressions;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

public sealed partial class WindowsServiceManager
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.OrdinalIgnoreCase);

    internal static string Share(string host, string path)
    {
        if (!Regex.IsMatch(path, @"^[A-Za-z]:\\") || path[3..].Contains(':') ||
            path.Split('\\').Any(part => part is "." or "..") || path.Contains('/'))
            throw new InvalidOperationException("Не определён локальный каталог службы.");
        return $@"\\{host}\{path[0]}$" + path[2..];
    }

    public static async Task RestartAgentAsync(OneSWindowsService service, bool clear)
    {
        var gate = Locks.GetOrAdd(service.Host, _ => new(1, 1));
        if (!await gate.WaitAsync(0)) throw new InvalidOperationException("Перезапуск уже выполняется.");
        try { await Task.Run(() => Restart(service, clear)); }
        finally { gate.Release(); }
    }

    private static void Restart(OneSWindowsService service, bool clear)
    {
        var scope = ConnectHost(service.Host, 15);
        using var search = new ManagementObjectSearcher(scope, new ObjectQuery(ServicesQuery));
        using var results = search.Get();
        using var item = results.Cast<ManagementObject>().Single(x => x["Name"]?.ToString() == service.Name);
        var actual = ToService(service.Host, item);
        if (actual?.Kind != OneSServiceKind.Agent || actual.State != "Running" || actual.CommandLine != service.CommandLine)
            throw new InvalidOperationException("Параметры службы изменились.");
        var caches = new List<DirectoryInfo>();
        if (clear)
        {
            var root = new DirectoryInfo(Share(service.Host, service.Directory));
            var reg = new DirectoryInfo(Path.Combine(root.FullName, $"reg_{service.RegPort}"));
            static bool Safe(DirectoryInfo dir) => dir.Exists && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint);
            if (!Safe(root) || !Safe(reg)) throw new InvalidOperationException("Каталог кластера недоступен.");
            caches = reg.EnumerateDirectories("snccntx*").Where(d =>
                Regex.IsMatch(d.Name, @"^snccntx(?:[0-9]+|[0-9a-fA-F-]{36})?$") && Safe(d)).ToList();
            if (caches.Count == 0) throw new InvalidOperationException("Каталоги кэша не найдены.");
        }
        void WaitFor(string state)
        {
            var until = Environment.TickCount64 + 60000;
            do
            {
                item.Get();
                if (item["State"]?.ToString() == state) return;
                Thread.Sleep(500);
            } while (Environment.TickCount64 < until);
            throw new TimeoutException($"Служба не перешла в состояние {state}.");
        }
        if (Convert.ToUInt32(item.InvokeMethod("StopService", null)) != 0)
            throw new InvalidOperationException("Остановка службы отклонена.");
        try
        {
            WaitFor("Stopped");
            foreach (var dir in caches)
                dir.MoveTo(Path.Combine(dir.Parent!.FullName, $"backup-{dir.Name}-{Guid.NewGuid():N}"));
        }
        finally
        {
            item.Get();
            if (item["State"]?.ToString() == "Stop Pending") WaitFor("Stopped");
            if (item["State"]?.ToString() == "Stopped" && Convert.ToUInt32(item.InvokeMethod("StartService", null)) != 0)
                throw new InvalidOperationException("Не удалось запустить службу.");
            WaitFor("Running");
        }
    }
}
