namespace OneSClusterConsole.Core.Interfaces;

public interface IConsulService
{
    /// <summary>
    /// Возвращает физический адрес сервиса (ServiceAddress или Node Address) по имени сервиса в Consul.
    /// Результаты кэшируются в памяти.
    /// </summary>
    Task<string?> GetServiceAddressAsync(string serviceName, CancellationToken cancellationToken = default);
}
