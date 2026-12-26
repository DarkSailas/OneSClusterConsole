using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>
/// Загружает и кэширует список хранилищ конфигураций 1С со старыми (TCP) и новыми (HTTPS) адресами
/// из файлов экспорта 1C_RepoHttp (repo-addresses-*.csv).
/// </summary>
public sealed class RepositoryService : IRepositoryService
{
    private readonly IWindowsServiceManager? _services;
    private readonly RepositoriesConfig _config;
    private readonly DataPaths _paths;
    private readonly ILogger<RepositoryService> _logger;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _refreshGate = new(1);
    private RepositoryReport _current;

    public RepositoryService(IOptions<ConsoleConfig> options, DataPaths paths, ILogger<RepositoryService> logger, IWindowsServiceManager? services = null)
    {
        _services = services;
        _config = options.Value.Repositories;
        _paths = paths;
        _logger = logger;
        _current = LoadReport(includeNetwork: false);
    }

    public RepositoryReport Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public async Task<RepositoryReport> RefreshAsync(CancellationToken ct = default)
    {
        await _refreshGate.WaitAsync(ct);
        try
        {
            var report = await Task.Run(() => LoadReport(includeNetwork: true), ct);
            lock (_gate)
            {
                _current = report;
            }
            return report;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private sealed record Inventory(string Host, DateTimeOffset CheckedAt, List<RepositoryItem> Items);

    private RepositoryReport LoadReport(bool includeNetwork)
    {
        if (!_config.Enabled)
        {
            return new RepositoryReport
            {
                Enabled = false,
                LoadedAt = DateTimeOffset.Now,
                Items = [],
                SourceFile = "",
                ServerHost = _config.ServerHost,
                ServerStatus = "Отключено",
                Instances = []
            };
        }

        if (includeNetwork && !string.IsNullOrWhiteSpace(_config.LiveFile))
        {
            try
            {
                var inventory = System.Text.Json.JsonSerializer.Deserialize<Inventory>(File.ReadAllText(_config.LiveFile));
                if (inventory?.Items == null || !string.Equals(inventory.Host, _config.ServerHost, StringComparison.OrdinalIgnoreCase)
                    || inventory.CheckedAt < DateTimeOffset.UtcNow.AddMinutes(-10)
                    || inventory.CheckedAt > DateTimeOffset.UtcNow.AddMinutes(1)
                    || inventory.Items.Any(i => string.IsNullOrWhiteSpace(i.Repository) || i.Port <= 0))
                    throw new InvalidDataException("Проверьте сервер, время и содержимое выгрузки");
                return BuildReport(inventory.Items, _config.LiveFile, inventory.CheckedAt, "live")
                    with { ServerStatus = "С сервера · crserver и IIS" };
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Недоступен актуальный список хранилищ"); }
        }

        var (items, source, sourceUpdatedAt, sourceKind) = ReadExport(includeNetwork);
        if (includeNetwork && _services != null && !string.IsNullOrWhiteSpace(_config.ServerHost))
        {
            try
            {
                var host = _config.ServerHost;
                var servers = _services.GetServicesAsync(host).GetAwaiter().GetResult()
                    .Where(s => s.Kind == OneSServiceKind.Crserver && s.State == "Running").ToList();
                if (servers.Count == 0) throw new InvalidOperationException("Службы crserver не обнаружены");
                var live = new List<RepositoryItem>();
                var failed = new List<string>();
                foreach (var server in servers)
                {
                    try
                    {
                        var root = new DirectoryInfo(WindowsServiceManager.Share(host, server.Directory));
                        foreach (var dir in root.EnumerateDirectories())
                        {
                            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                            var db = dir.EnumerateFiles("1cv8ddb.1CD").FirstOrDefault();
                            if (db == null) continue;
                            int port = server.Port ?? 1542;
                            var old = items.FirstOrDefault(x => x.Port == port &&
                                x.Repository.Equals(dir.Name, StringComparison.OrdinalIgnoreCase));
                            live.Add((old ?? new RepositoryItem()) with
                            {
                                Repository = dir.Name, Platform = server.PlatformVersion, Host = host, Port = port,
                                Directory = Path.Combine(server.Directory, dir.Name),
                                OldAddress = $"tcp://{host}:{port}/{dir.Name}",
                                LastModified = db.LastWriteTimeUtc.ToString("O")
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        failed.Add((server.Port ?? 1542).ToString());
                        _logger.LogWarning(ex, "Не удалось прочитать каталог crserver {Port}", server.Port);
                    }
                }
                if (failed.Count == servers.Count) throw new IOException("Все каталоги недоступны");
                var report = BuildReport(live, host, DateTimeOffset.Now, "live");
                return failed.Count == 0 ? report : report with { Warning = true,
                    ServerStatus = "Неполный список · недоступны порты " + string.Join(", ", failed) };
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Не удалось прочитать каталоги crserver"); }
        }
        var fallback = BuildReport(items, source, sourceUpdatedAt, sourceKind);
        return includeNetwork ? fallback with { Warning = true,
            ServerStatus = "Сервер недоступен · " + fallback.ServerStatus + " · данные могут устареть" } : fallback;
    }

    private RepositoryReport BuildReport(List<RepositoryItem> items, string source, DateTimeOffset? sourceUpdatedAt, string sourceKind)
    {
        var normalized = items
            .GroupBy(i => sourceKind == "live" ? $"{i.Port}/{i.Repository}" : i.Repository, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(i => i.Repository)
            .ToList();

        string serverHost = _config.ServerHost;

        var instances = normalized
            .Where(i => i.Port > 0)
            .GroupBy(i => i.Port)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var first = g.First();
                var https = g.FirstOrDefault(x => x.HasHttps);
                string address = https?.PreferredAddress ?? "";
                int repositoryNameStart = address.LastIndexOf('/');
                string endpoint = repositoryNameStart > address.IndexOf("://", StringComparison.Ordinal) + 2
                    ? address[..repositoryNameStart]
                    : address;
                return new RepositoryInstanceSummary
                {
                    Port = g.Key,
                    Platform = first.Platform,
                    RepoCount = g.Count(),
                    HttpsEndpoint = endpoint,
                    IsHttpsPublished = https is not null
                };
            })
            .ToList();

        _logger.LogInformation("Загружено {Count} хранилищ 1С (HTTPS: {Https}) из {Source}",
            normalized.Count, normalized.Count(x => x.HasHttps), source);

        return new RepositoryReport
        {
            Enabled = true,
            LoadedAt = DateTimeOffset.Now,
            Items = normalized,
            SourceFile = source,
            SourceUpdatedAt = sourceUpdatedAt,
            SourceKind = sourceKind,
            ServerHost = serverHost,
            ServerStatus = sourceKind switch
            {
                "live" => "С сервера · crserver",
                "snapshot" => "Резервная копия",
                "export" => "Резервная выгрузка CSV",
                _ => "Нет данных"
            },
            Instances = instances
        };
    }

    private (List<RepositoryItem> Items, string Path, DateTimeOffset? UpdatedAt, string Kind) ReadExport(bool includeNetwork)
    {
        if (!string.IsNullOrWhiteSpace(_config.CsvFile))
        {
            foreach (var file in new[]
            {
                _config.CsvFile,
                Path.Combine(_paths.Root, _config.CsvFile),
                Path.Combine(AppContext.BaseDirectory, _config.CsvFile)
            }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if ((includeNetwork || !IsUncPath(file)) && TryReadCsv(file) is { } export)
                    return (export.Items, file, export.UpdatedAt, "export");
            }
        }

        var sources = new[]
        {
            (Path: _config.DirectoryPath, Kind: "export"),
            (Path: Path.Combine(_paths.Root, "repositories"), Kind: "snapshot"),
            (Path: Path.Combine(AppContext.BaseDirectory, "data", "repositories"), Kind: "snapshot")
        };
        foreach (var source in sources.DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(source.Path) || (!includeNetwork && IsUncPath(source.Path))) continue;
            try
            {
                var files = new DirectoryInfo(source.Path).GetFiles("*.csv")
                    .OrderByDescending(file => file.LastWriteTimeUtc)
                    .ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase);
                var items = new List<RepositoryItem>();
                (string Path, DateTimeOffset UpdatedAt)? primary = null;
                foreach (var file in files)
                {
                    if (TryReadCsv(file.FullName) is not { } export) continue;
                    primary ??= (file.FullName, export.UpdatedAt);
                    items.AddRange(export.Items);
                }
                if (primary is { } selected)
                    return (items, selected.Path, selected.UpdatedAt, source.Kind);
            }
            catch (DirectoryNotFoundException)
            {
                // Локальная копия используется, если каталог выгрузки недоступен.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _logger.LogWarning(ex, "Ошибка чтения каталога хранилищ {Directory}", source.Path);
            }
        }

        return ([], "", null, "");
    }

    private static bool IsUncPath(string path) => path.StartsWith(@"\\", StringComparison.Ordinal)
        || path.StartsWith("//", StringComparison.Ordinal);

    private (List<RepositoryItem> Items, DateTimeOffset UpdatedAt)? TryReadCsv(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                var before = new FileInfo(file);
                var updatedAt = before.LastWriteTimeUtc;
                var length = before.Length;
                var items = ParseCsv(file);
                var after = new FileInfo(file);
                if (after.Length == length && after.LastWriteTimeUtc == updatedAt)
                    return (items, updatedAt);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            _logger.LogWarning(ex, "Ошибка чтения CSV хранилищ из {File}", file);
        }
        return null;
    }

    private static readonly Dictionary<int, string> PortToDirectory = new()
    {
        [2042] = @"E:\1C_Retail",
        [8042] = @"E:\1C_8.3.15",
        [9042] = @"E:\1C_8.3.17.1496",
        [10042] = @"E:\1C_8.3.25.1445",
        [11042] = @"E:\1C_HRM",
        [12042] = @"E:\1C_KZ",
        [13042] = @"E:\1C_Itilium"
    };

    public static string ResolveDirectory(int port, string repositoryName, string explicitDirectory = "")
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory)) return explicitDirectory;
        if (port > 0 && PortToDirectory.TryGetValue(port, out var baseDir))
        {
            return $@"{baseDir}\{repositoryName}";
        }
        return string.IsNullOrWhiteSpace(repositoryName) ? "" : $@"E:\1C_Repositories\{repositoryName}";
    }

    private List<RepositoryItem> ParseCsv(string filePath)
    {
        var result = new List<RepositoryItem>();
        var lines = File.ReadAllLines(filePath, Encoding.UTF8);
        if (lines.Length == 0) throw new FormatException("Пустой файл экспорта");

        char delimiter = lines[0].Contains(';') ? ';' : ',';
        int colRepo = -1, colPlatform = -1, colOld = -1, colNew = -1, colShort = -1;
        int colDate = -1, colNote = -1, colDirectory = -1;
        var headers = SplitCsvLine(lines[0], delimiter);
        for (int h = 0; h < headers.Count; h++)
        {
            string headerName = Clean(headers[h]).ToLowerInvariant();
            if (headerName.Contains("short") || headerName.Contains("коротк")) colShort = h;
            else if (headerName.Contains("old") || headerName.Contains("стар")) colOld = h;
            else if (headerName.Contains("new") || headerName.Contains("нов") || headerName.Contains("публикац")) colNew = h;
            else if (headerName.Contains("plat") || headerName.Contains("платформ")) colPlatform = h;
            else if (headerName.Contains("dir") || headerName.Contains("path") || headerName.Contains("каталог") || headerName.Contains("диск") || headerName.Contains("folder")) colDirectory = h;
            else if (headerName.Contains("last") || headerName.Contains("date") || headerName.Contains("изменен") || headerName.Contains("дат")) colDate = h;
            else if (headerName.Contains("note") || headerName.Contains("примеч")) colNote = h;
            else if (headerName.Contains("repo") || headerName.Contains("хранилищ")) colRepo = h;
        }

        if (colRepo < 0 || (colOld < 0 && colNew < 0 && colShort < 0))
            throw new FormatException("В CSV отсутствуют столбцы хранилища или его адреса");

        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var parts = SplitCsvLine(line, delimiter);
            if (parts.Count < 2) continue;

            string ValueAt(int index) => index >= 0 && index < parts.Count ? Clean(parts[index]) : "";

            string repo = ValueAt(colRepo);
            string platform = ValueAt(colPlatform);
            string oldAddr = ValueAt(colOld);
            string newAddr = ValueAt(colNew);
            string shortAddr = ValueAt(colShort);
            string explicitDir = ValueAt(colDirectory);
            string lastMod = ValueAt(colDate);
            string note = ValueAt(colNote);

            if (string.IsNullOrWhiteSpace(repo)) continue;

            // Если адреса перепутаны местами (old/new)
            if (oldAddr.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !newAddr.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                (newAddr, oldAddr) = (oldAddr, newAddr);
            }

            string host = "";
            int port = 0;
            var matchOld = Regex.Match(oldAddr, @"tcp://([^:/]+):(\d+)", RegexOptions.IgnoreCase);
            if (matchOld.Success)
            {
                host = matchOld.Groups[1].Value;
                _ = int.TryParse(matchOld.Groups[2].Value, out port);
            }
            else
            {
                var matchNew = Regex.Match(newAddr, @"://([^:/]+)(?::\d+)?/(\d+)/", RegexOptions.IgnoreCase);
                if (matchNew.Success)
                {
                    host = matchNew.Groups[1].Value;
                    _ = int.TryParse(matchNew.Groups[2].Value, out port);
                }
            }

            // Старый экспорт 1C_RepoHttp содержит только длинный адрес. Для него схему
            // коротких адресов задаёт администратор. Пустая явная колонка отключает вывод алиаса.
            if (colShort < 0 && Uri.TryCreate(_config.ShortAddressBaseUrl, UriKind.Absolute, out var shortBase)
                && Uri.TryCreate(newAddr, UriKind.Absolute, out var published)
                && shortBase.Scheme == Uri.UriSchemeHttps
                && shortBase.Host.Equals(published.Host, StringComparison.OrdinalIgnoreCase))
            {
                shortAddr = $"{shortBase.AbsoluteUri.TrimEnd('/')}/{Uri.EscapeDataString(repo)}";
            }

            string directory = ResolveDirectory(port, repo, explicitDir);

            result.Add(new RepositoryItem
            {
                Repository = repo,
                Platform = platform,
                OldAddress = oldAddr,
                NewAddress = newAddr,
                ShortAddress = shortAddr,
                Directory = directory,
                LastModified = lastMod,
                Note = note,
                Host = host,
                Port = port,
                IsActive = !note.Contains("8.1", StringComparison.OrdinalIgnoreCase) && (!string.IsNullOrWhiteSpace(newAddr) || !string.IsNullOrWhiteSpace(shortAddr))
            });
        }

        return result;
    }

    private static string Clean(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        string trimmed = value.Trim();
        if (trimmed.StartsWith('"') && trimmed.EndsWith('"') && trimmed.Length >= 2)
        {
            trimmed = trimmed[1..^1].Replace("\"\"", "\"").Trim();
        }
        return trimmed;
    }

    private static List<string> SplitCsvLine(string line, char delimiter)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                current.Append(c);
            }
            else if (c == delimiter && !inQuotes)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        tokens.Add(current.ToString());
        return tokens;
    }
}
