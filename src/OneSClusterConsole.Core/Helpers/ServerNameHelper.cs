namespace OneSClusterConsole.Core.Helpers;

public static class ServerNameHelper
{
    private const string ConsulSuffix = ".service.consul";
    private const string DomainSuffix = ".example.int";

    /// <summary>
    /// Нормализует имя сервера БД:
    /// - Отсекает суффиксы доменов (.example.int, .service.consul и т.д.)
    /// - Приводит к нижнему регистру
    /// - Сохраняет порт (:1433) или инстанс (\inst), если указаны
    /// Пример: "lab-s-sql07.example.int" -> "lab-s-sql07"
    /// Пример: "sql-1c-demohr_UU.service.consul" -> "sql-1c-demohr_uu"
    /// </summary>
    public static string NormalizeServerName(string? serverName)
    {
        if (string.IsNullOrWhiteSpace(serverName)) return "";
        string host = serverName.Trim();

        if (host.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            host = host[4..];
        }

        string port = "";
        int colonIdx = host.IndexOf(':');
        if (colonIdx > 0)
        {
            port = host[colonIdx..];
            host = host[..colonIdx];
        }

        if (host.EndsWith(ConsulSuffix, StringComparison.OrdinalIgnoreCase))
        {
            host = host[..^ConsulSuffix.Length];
        }

        if (host.EndsWith(DomainSuffix, StringComparison.OrdinalIgnoreCase))
        {
            host = host[..^DomainSuffix.Length];
        }
        else if (host.Contains('.'))
        {
            host = host.Split('.')[0];
        }

        return (host + port).ToLowerInvariant();
    }
}
