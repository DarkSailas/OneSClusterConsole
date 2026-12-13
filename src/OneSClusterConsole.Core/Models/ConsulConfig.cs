namespace OneSClusterConsole.Core.Models;

/// <summary>
/// Настройки интеграции с сервисом обнаружения HashiCorp Consul.
/// </summary>
public sealed class ConsulConfig
{
    /// <summary>
    /// URL кластера Consul (по умолчанию: http://main-s-consul01:8500).
    /// </summary>
    public string Url { get; set; } = "http://main-s-consul01:8500";

    /// <summary>
    /// Таймаут запросов к Consul API в секундах.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 3;
}
