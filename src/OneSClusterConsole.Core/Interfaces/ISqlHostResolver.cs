namespace OneSClusterConsole.Core.Interfaces;

public interface ISqlHostResolver
{
    /// <summary>
    /// Разрешает реальное имя физического сервера СУБД из строки подключения кластера 1С:
    /// - Если имя заканчивается на .service.consul, запрашивает адрес ноды в Consul API
    /// - Убирает доменные суффиксы (.example.int)
    /// - Сохраняет инстанс СУБД или порт (\inst1, :1433)
    /// Возвращает чистое имя (например: lab-s-sql07) или пустую строку / исходную строку при невозможности разрешить.
    /// </summary>
    Task<string> ResolveAsync(string? server, CancellationToken cancellationToken = default);
}
