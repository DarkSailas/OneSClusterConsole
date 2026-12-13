using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

public sealed class ConsulService : IConsulService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<ConsulService> _logger;
    private readonly ConcurrentDictionary<string, (string Address, DateTime CachedAt)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);

    public ConsulService(HttpClient httpClient, IOptions<ConsulConfig> config, ILogger<ConsulService> logger)
    {
        _httpClient = httpClient;
        _logger = logger;

        string url = config.Value.Url;
        if (!string.IsNullOrWhiteSpace(url))
        {
            _httpClient.BaseAddress = new Uri(url.TrimEnd('/') + "/");
        }
        _httpClient.Timeout = TimeSpan.FromSeconds(config.Value.TimeoutSeconds > 0 ? config.Value.TimeoutSeconds : 3);
    }

    public async Task<string?> GetServiceAddressAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serviceName)) return null;

        if (_cache.TryGetValue(serviceName, out var entry) && (DateTime.UtcNow - entry.CachedAt) < CacheTtl)
        {
            return entry.Address;
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));

            string requestUri = $"v1/catalog/service/{Uri.EscapeDataString(serviceName)}";
            var nodes = await _httpClient.GetFromJsonAsync<List<ConsulCatalogNode>>(requestUri, cts.Token).ConfigureAwait(false);

            if (nodes != null && nodes.Count > 0)
            {
                var node = nodes[0];
                string? addr = !string.IsNullOrWhiteSpace(node.ServiceAddress) ? node.ServiceAddress : node.Address;
                if (!string.IsNullOrWhiteSpace(addr))
                {
                    _cache[serviceName] = (addr, DateTime.UtcNow);
                    return addr;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to resolve Consul service address for {ServiceName}", serviceName);
        }

        return null;
    }

    private sealed record ConsulCatalogNode
    {
        [JsonPropertyName("ServiceAddress")]
        public string ServiceAddress { get; init; } = "";

        [JsonPropertyName("Address")]
        public string Address { get; init; } = "";
    }
}
