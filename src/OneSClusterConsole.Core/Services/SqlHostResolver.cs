using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;

namespace OneSClusterConsole.Core.Services;

public sealed class SqlHostResolver : ISqlHostResolver
{
    private const string ConsulSuffix = ".service.consul";
    private readonly IConsulService _consulService;
    private readonly ILogger<SqlHostResolver> _logger;
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);

    public SqlHostResolver(IConsulService consulService, ILogger<SqlHostResolver> logger)
    {
        _consulService = consulService;
        _logger = logger;
    }

    /// <summary>
    /// Разделяет "host\INSTANCE", "host,1433" и "host:5432" на имя хоста и неизменяемый суффикс.
    /// </summary>
    public static (string Host, string Suffix) SplitServer(string server)
    {
        string s = server.Trim();
        if (s.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) s = s[4..];

        int idx = s.IndexOfAny(['\\', ',', ':']);
        return idx > 0 ? (s[..idx], s[idx..]) : (s, "");
    }

    public async Task<string> ResolveAsync(string? server, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(server) || server.Equals("Неизвестно", StringComparison.OrdinalIgnoreCase))
            return "";

        string trimmed = server.Trim();
        if (_cache.TryGetValue(trimmed, out var cached))
            return cached;

        var (host, suffix) = SplitServer(trimmed);
        if (host.Length == 0 || host == "." || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith('('))
            return trimmed;

        string? machine = null;

        if (host.EndsWith(ConsulSuffix, StringComparison.OrdinalIgnoreCase))
        {
            string serviceName = host[..^ConsulSuffix.Length];
            try
            {
                machine = await _consulService.GetServiceAddressAsync(serviceName, cancellationToken).ConfigureAwait(false);
                if (machine != null && IPAddress.TryParse(machine, out _))
                {
                    machine = await DnsReverseLookupAsync(machine, cancellationToken).ConfigureAwait(false) ?? machine;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Ошибка при разрешении Consul сервиса {ServiceName}", serviceName);
            }
        }
        else if (!IPAddress.TryParse(host, out _))
        {
            machine = await DnsCanonicalNameAsync(host, cancellationToken).ConfigureAwait(false) ?? host;
        }

        string result;
        if (!string.IsNullOrWhiteSpace(machine) && !IPAddress.TryParse(machine, out _))
        {
            result = ServerNameHelper.NormalizeServerName(machine) + suffix.ToLowerInvariant();
        }
        else
        {
            // Fallback: нормализуем то, что есть (отсекаем .service.consul и доменные суффиксы)
            result = ServerNameHelper.NormalizeServerName(host) + suffix.ToLowerInvariant();
        }

        _cache[trimmed] = result;
        return result;
    }

    private static async Task<string?> DnsReverseLookupAsync(string ip, CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            var entry = await Dns.GetHostEntryAsync(ip, cts.Token).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(entry.HostName) ? null : entry.HostName;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> DnsCanonicalNameAsync(string host, CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            var entry = await Dns.GetHostEntryAsync(host, cts.Token).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(entry.HostName) ? null : entry.HostName;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }
}
