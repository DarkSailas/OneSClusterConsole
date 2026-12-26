using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>
/// Опрос серверов ключей: службы через WMI, затем веб-мониторы запущенных серверов лицензий.
/// Если WMI недоступен, проверяются все три монитора. Один опрос на всех: параллельные вызовы ждут его результат.
/// </summary>
public sealed class LicenseMonitor : ILicenseMonitor, IDisposable
{
    private static readonly (LicenseSource Source, string Service, string Title)[] Sources =
    [
        (LicenseSource.Slk, "LicenceServer30", "1С:СЛК"),
        (LicenseSource.Slk, "LicenceServer", "1С:СЛК"),
        (LicenseSource.Slk, "LicenceServer21", "1С:СЛК"),
        (LicenseSource.Guardant, "GLDS", "Guardant"),
        (LicenseSource.Sentinel, "hasplms", "Sentinel"),
    ];

    private readonly LicensesConfig _config;
    private readonly IWindowsServiceManager _services;
    private readonly ILogger<LicenseMonitor> _logger;
    private readonly HttpClient _http;
    private readonly Lock _gate = new();
    private Task<LicenseReport>? _running;
    private LicenseReport _current;

    public LicenseMonitor(IOptions<ConsoleConfig> options, IWindowsServiceManager services, ILogger<LicenseMonitor> logger, HttpMessageHandler? handler = null)
    {
        _config = options.Value.Licenses;
        _services = services;
        _logger = logger;
        // Мониторы лицензий во внутренней сети: системный прокси не нужен.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(Math.Max(1, _config.RequestTimeoutSeconds)),
        };
        _current = new LicenseReport { IntervalMinutes = _config.IntervalMinutes, Enabled = _config.Enabled && (_config.Servers.Count > 0 || _config.LegacyHaspServers.Length > 0) };
    }

    public LicenseReport Current
    {
        get
        {
            lock (_gate)
            {
                return _running is { IsCompleted: false } ? _current with { IsRunning = true } : _current;
            }
        }
    }

    public Task<LicenseReport> RefreshAsync(CancellationToken ct = default)
    {
        Task<LicenseReport> task;
        lock (_gate)
        {
            // Общий опрос не отменяется отменой одного запроса; длительность ограничена таймаутами WMI и HTTP.
            _running = _running is { IsCompleted: false } ? _running : Task.Run(RunAsync, CancellationToken.None);
            task = _running;
        }
        return task.WaitAsync(ct);
    }

    private async Task<LicenseReport> RunAsync()
    {
        var hosts = _config.Servers.Where(s => !string.IsNullOrWhiteSpace(s.Host)).ToList();
        var direct = ReadHaspAsync();
        var results = new LicenseHostStatus[hosts.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, hosts.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _config.MaxParallelHosts) },
            async (i, ct) => results[i] = await CheckHostAsync(hosts[i], ct).ConfigureAwait(false)).ConfigureAwait(false);

        var merged = results.ToList();
        var modules = await direct;
        string note = modules.Count == 0 ? "" : MergeHasp(merged, System.Text.Json.JsonSerializer.SerializeToElement(
            new { checkedAt = DateTimeOffset.UtcNow, licenses = modules.Values.Select(m => new {
                source = "LegacyHasp", host = m.Host, keyId = m.Key, product = m.Total > 0 ? $"NetHASP · {m.Total} мест" : "NetHASP",
                total = m.Total > 0 ? m.Total : (int?)null, inUse = m.Used }) }));
        string[] Missing() => _config.LegacyHaspServers.Where(name => !merged.Any(h =>
            h.Host.Equals(name, StringComparison.OrdinalIgnoreCase) && h.Licenses.Any(l => l.Source == LicenseSource.LegacyHasp))).ToArray();
        if (!string.IsNullOrWhiteSpace(_config.MonitorReportUrl) && (modules.Count == 0 || Missing().Length > 0))
        {
            try
            {
                using var response = await _http.GetAsync(_config.MonitorReportUrl);
                response.EnsureSuccessStatusCode();
                using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
                note = MergeHasp(merged, doc.RootElement);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Ошибка чтения NetHASP");
                note = "NetHASP · нет связи с OneSLicenseMonitor";
            }
        }
        if (_config.LegacyHaspServers.Length > 0)
        {
            var missing = Missing();
            int found = merged.Sum(h => h.Licenses.Count(l => l.Source == LicenseSource.LegacyHasp));
            note = $"NetHASP · ключей: {found}" + (missing.Length == 0 ? "" : " · нет данных: " + string.Join(", ", missing));
        }
        var report = new LicenseReport
        {
            CheckedAt = DateTimeOffset.Now,
            IntervalMinutes = _config.IntervalMinutes,
            Enabled = _config.Enabled && (hosts.Count > 0 || _config.LegacyHaspServers.Length > 0),
            Hosts = merged,
            MonitorNote = note,
        };
        lock (_gate)
        {
            _current = report;
        }
        _logger.LogInformation("Серверы ключей опрошены: {Hosts}, с ошибками {Errors}, с предупреждениями {Warnings}",
            results.Length, results.Count(r => r.Health == LicenseHealth.Error), results.Count(r => r.Health == LicenseHealth.Warn));
        return report;
    }

    private sealed record ModuleInfo(string Host, string Manager, string Module, int Total, int Used)
    {
        public string Key => $"{Host}_{Manager}_{Module}";
    }

    private async Task<Dictionary<string, ModuleInfo>> ReadHaspAsync()
    {
        var modules = new Dictionary<string, ModuleInfo>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows() || _config.LegacyHaspServers.Length == 0) return modules;
        DirectoryInfo? temp = null;
        try
        {
            var dll = Path.GetFullPath(_config.LegacyHaspDllPath, AppContext.BaseDirectory);
            if (!File.Exists(dll)) throw new FileNotFoundException("Не найден hsmon.dll", dll);
            temp = Directory.CreateTempSubdirectory("NetHasp-");
            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    @"SysWOW64\WindowsPowerShell\v1.0\powershell.exe"),
                WorkingDirectory = temp.FullName, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-File", Path.Combine(AppContext.BaseDirectory,
                    "Collect-LegacyHasp.ps1"), "-DllPath", dll, "-Hosts", string.Join(",", _config.LegacyHaspServers) }
            };
            using var process = System.Diagnostics.Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(true); await process.WaitForExitAsync(); }
            foreach (var line in (await output).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var module = System.Text.Json.JsonSerializer.Deserialize<ModuleInfo>(line);
                // GET SLOTS уточняет ёмкость после первого ответа GET MODULES.
                if (module != null) modules[module.Key] = module;
            }
            if (process.ExitCode != 0) _logger.LogWarning("NetHASP: {Error}", await errors);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Ошибка прямого опроса NetHASP"); }
        finally
        {
            try { temp?.Delete(true); }
            catch (IOException ex) { _logger.LogWarning(ex, "Очистка каталога NetHASP"); }
        }
        return modules;
    }

    public static string MergeHasp(List<LicenseHostStatus> hosts, System.Text.Json.JsonElement report)
    {
        var time = report.GetProperty("checkedAt").GetDateTimeOffset();
        if (time < DateTimeOffset.UtcNow.AddMinutes(-20))
            return "NetHASP · устаревшие данные исключены";
        var keys = report.GetProperty("licenses").EnumerateArray()
            .Where(x => x.GetProperty("source").ToString() is "5" or "LegacyHasp")
            .GroupBy(x => x.GetProperty("host").GetString()!, StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (var group in keys)
        {
            int index = hosts.FindIndex(x => x.Host.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            var host = index < 0 ? new LicenseHostStatus { Host = group.Key, CheckedAt = time,
                Environment = group.First().TryGetProperty("environment", out var env) ? env.GetString() ?? "" : "" }
                : hosts[index];
            var licenses = host.Licenses.ToList();
            foreach (var row in group)
            {
                string key = row.GetProperty("keyId").GetString()!;
                if (string.IsNullOrWhiteSpace(key) || licenses.Any(x => x.KeyId == key)) continue;
                licenses.Add(new LicenseRecord
                {
                    Source = LicenseSource.LegacyHasp, Product = row.GetProperty("product").GetString() ?? "NetHASP",
                    KeyId = key, Medium = "Аппаратная", LicenseType = "Сетевой HASP",
                    Total = row.TryGetProperty("total", out var total) && total.ValueKind == System.Text.Json.JsonValueKind.Number ? total.GetInt32() : null,
                    InUse = row.TryGetProperty("inUse", out var used) && used.ValueKind == System.Text.Json.JsonValueKind.Number ? used.GetInt32() : null
                });
                count++;
            }
            var endpoints = host.Endpoints.Where(e => e.Source != LicenseSource.LegacyHasp).ToList();
            endpoints.Add(new LicenseEndpointStatus { Source = LicenseSource.LegacyHasp, Address = group.Key,
                Ok = true, Licenses = licenses.Count(l => l.Source == LicenseSource.LegacyHasp) });
            var updated = host with { Licenses = licenses, Endpoints = endpoints };
            if (index < 0) hosts.Add(updated);
            else hosts[index] = updated;
        }
        return $"NetHASP · {count} ключей ({time.ToLocalTime():HH:mm})";
    }

    private async Task<LicenseHostStatus> CheckHostAsync(DiscoveryHost target, CancellationToken ct)
    {
        string host = target.Host.Trim();
        IReadOnlyList<WindowsServiceState> services = [];
        string servicesError = "";
        try
        {
            services = await _services.GetServicesByNameAsync(host, _config.EffectiveServices.ToList(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            servicesError = ex.Message;
        }

        // Без WMI или без известных служб (службы названы иначе) проверяются все три монитора.
        bool probeAll = servicesError.Length > 0 || services.Count == 0;
        var sourcesToProbe = probeAll
            ? Sources.Select(s => s.Source).Distinct()
            : Sources.Where(s => services.Any(x => x.Name.Equals(s.Service, StringComparison.OrdinalIgnoreCase) && IsRunning(x)))
                     .Select(s => s.Source)
                     .Distinct();

        var probes = sourcesToProbe.Select(source => ProbeAsync(host, source, ct));
        var answers = await Task.WhenAll(probes).ConfigureAwait(false);

        // При проверке всех мониторов неответивший ничего не говорит: сервера лицензий такого вида на хосте может и не быть.
        var endpoints = answers.Select(a => a.Endpoint).Where(e => !probeAll || e.Ok || e.Refused).ToList();
        var licenses = answers.SelectMany(a => a.Licenses).ToList();
        var (health, problems) = Assess(servicesError, services, endpoints, licenses);
        return new LicenseHostStatus
        {
            Host = host,
            Environment = target.Environment,
            Health = health,
            Problems = problems,
            ServicesError = servicesError,
            Services = services,
            Endpoints = endpoints,
            Licenses = licenses,
            CheckedAt = DateTimeOffset.Now,
        };
    }

    private async Task<(LicenseEndpointStatus Endpoint, List<LicenseRecord> Licenses)> ProbeAsync(string host, LicenseSource source, CancellationToken ct)
    {
        var (port, path) = source switch
        {
            LicenseSource.Slk => (_config.SlkPort, "/"),
            LicenseSource.Guardant => (_config.GuardantPort, "/monitor.htm"),
            _ => (_config.SentinelPort, "/_int_/tab_feat.html"),
        };
        string address = $"{host}:{port}";

        if (source == LicenseSource.Slk)
        {
            try
            {
                string html = await _http.GetStringAsync(new Uri($"http://{address}{path}"), ct).ConfigureAwait(false);
                var licenses = LicensePageParser.ParseSlk(html);
                return (new LicenseEndpointStatus { Source = source, Address = address, Ok = true, Licenses = licenses.Count }, licenses);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogDebug("HTTP опрос СЛК {Address} не удался ({Error}), проверяем TCP протокол 5.5 (СЛК 2.x)", address, ex.Message);
                return await ProbeSlkTcpAsync(host, address, ct).ConfigureAwait(false);
            }
        }

        try
        {
            string html = await _http.GetStringAsync(new Uri($"http://{address}{path}"), ct).ConfigureAwait(false);
            var licenses = source switch
            {
                LicenseSource.Guardant => LicensePageParser.ParseGuardant(html),
                _ => LicensePageParser.ParseSentinel(html),
            };
            return (new LicenseEndpointStatus { Source = source, Address = address, Ok = true, Licenses = licenses.Count }, licenses);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            string error = $"HTTP {(int)status} {status}";
            _logger.LogDebug("Монитор лицензий {Address} ответил {Error}", address, error);
            return (new LicenseEndpointStatus { Source = source, Address = address, Refused = true, Error = error }, []);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException && !ct.IsCancellationRequested)
        {
            string error = ex is TaskCanceledException ? $"нет ответа за {_http.Timeout.TotalSeconds:0} с" : ex.Message;
            _logger.LogDebug("Монитор лицензий {Address} не ответил: {Error}", address, error);
            return (new LicenseEndpointStatus { Source = source, Address = address, Error = error }, []);
        }
    }

    private async Task<(LicenseEndpointStatus Endpoint, List<LicenseRecord> Licenses)> ProbeSlkTcpAsync(string host, string address, CancellationToken ct)
    {
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Min(2, _config.RequestTimeoutSeconds)));
            await tcp.ConnectAsync(host, _config.SlkPort, cts.Token).ConfigureAwait(false);
            using var stream = tcp.GetStream();
            stream.ReadTimeout = 2000;
            var buf = new byte[64];
            int read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), cts.Token).ConfigureAwait(false);
            if (read >= 2 && buf[0] == 0xAA && buf[1] == 0x55)
            {
                string ver = read >= 18
                    ? $"{buf[16]}.{buf[14]}.{buf[12]}.{(ushort)(buf[10] | (buf[11] << 8))}"
                    : "2.1";
                string proto = read >= 8 ? $"{buf[6]}.{buf[7]}" : "5.5";

                var list = new List<LicenseRecord>();
                list.Add(new LicenseRecord
                {
                    Source = LicenseSource.Slk,
                    Product = $"1С:СЛК {ver} (протокол {proto})",
                    Series = "СЛК-2",
                    KeyId = $"{host}:9099",
                    LicenseType = "Служба СЛК 2.x",
                    Total = 1,
                    InUse = 0,
                    Active = true,
                    Medium = "Служба",
                    Status = "Работает"
                });


                _logger.LogInformation("Обнаружен сервер 1С:СЛК 2.x по TCP: {Host}:9099, версия {Ver}, протокол {Proto}", host, ver, proto);
                return (new LicenseEndpointStatus { Source = LicenseSource.Slk, Address = address, Ok = true, Licenses = list.Count }, list);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogDebug("Таймаут подключения TCP к 1С:СЛК {Address}", address);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug("Проверка TCP 1С:СЛК {Address} не удалась: {Error}", address, ex.Message);
        }

        return (new LicenseEndpointStatus { Source = LicenseSource.Slk, Address = address, Error = "СЛК 2.x/3.0 не отвечает (HTTP/TCP)" }, []);
    }

    /// <summary>Итог по хосту: остановленные службы и неответившие мониторы — ошибка, истёкшие и занятые лицензии — предупреждение.</summary>
    internal static (LicenseHealth Health, List<string> Problems) Assess(
        string servicesError, IReadOnlyList<WindowsServiceState> services, IReadOnlyList<LicenseEndpointStatus> endpoints, IReadOnlyList<LicenseRecord> licenses)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (servicesError.Length > 0)
        {
            if (endpoints.Any(e => e.Ok))
            {
                warnings.Add($"Службы не проверены: {servicesError}");
            }
            else
            {
                errors.Add($"Нет ответа: {servicesError}; мониторы лицензий не отвечают");
            }
        }
        else
        {
            if (services.Count == 0)
            {
                if (endpoints.Any(e => e.Ok || e.Refused))
                {
                    warnings.Add("Службы из списка Services не найдены, монитор лицензий отвечает");
                }
                else
                {
                    errors.Add("Службы ключей не найдены");
                }
            }
            foreach (var service in services.Where(s => !IsRunning(s) && !s.StartMode.Equals("Disabled", StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Служба {Title(service)}: {StateText(service.State)}");
            }
            // Ответ с кодом ошибки HTTP — служба работает, закрыт только веб-монитор: не проблема.
            foreach (var endpoint in endpoints.Where(e => !e.Ok && !e.Refused))
            {
                errors.Add($"{SourceTitle(endpoint.Source)} не отвечает ({endpoint.Address}): {endpoint.Error}");
            }
        }

        int inactive = licenses.Count(l => !l.Active);
        if (inactive > 0)
        {
            warnings.Add($"Неактивных лицензий: {inactive}");
        }
        foreach (var product in licenses.Where(l => l.Active && l.Total > 0 && l.InUse >= l.Total).GroupBy(l => l.Product))
        {
            var keys = product.ToList();
            warnings.Add(keys.Count == 1
                ? $"Заняты все места: {product.Key} ({keys[0].KeyId}), {keys[0].InUse} из {keys[0].Total}"
                : $"Заняты все места: {product.Key}, ключей {keys.Count}");
        }

        var health = errors.Count > 0 ? LicenseHealth.Error : warnings.Count > 0 ? LicenseHealth.Warn : LicenseHealth.Ok;
        return (health, [.. errors, .. warnings]);
    }

    private static bool IsRunning(WindowsServiceState service) => service.State.Equals("Running", StringComparison.OrdinalIgnoreCase);

    private static string Title(WindowsServiceState service) =>
        service.DisplayName.Length > 0 && !service.DisplayName.Equals(service.Name, StringComparison.OrdinalIgnoreCase)
            ? $"{service.Name} ({service.DisplayName})" : service.Name;

    private static string StateText(string state) => state switch
    {
        "Stopped" => "остановлена",
        "Start Pending" => "запускается",
        "Stop Pending" => "останавливается",
        "Paused" => "приостановлена",
        "" => "состояние неизвестно",
        _ => state,
    };

    private static string SourceTitle(LicenseSource source) => Sources.First(s => s.Source == source).Title;

    public void Dispose() => _http.Dispose();
}
