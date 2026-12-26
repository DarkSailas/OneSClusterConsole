using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Services;

/// <summary>Журнал действий пользователей: JSON Lines по месяцам в data/audit/audit-yyyy-MM.jsonl.</summary>
public sealed class AuditLog(DataPaths paths, IOptions<AuditLogConfig> options, ILogger<AuditLog> logger) : IAuditLog
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly int _retentionDays = options.Value.RetentionDays;
    private DateTime _lastCleanup = DateTime.MinValue;

    public async Task WriteAsync(ConsoleUser user, string action, string target, string? details = null, bool success = true, CancellationToken cancellationToken = default)
    {
        System.Diagnostics.Activity.Current?.SetCustomProperty("ConsoleAudited", true);
        var entry = new AuditEntry(DateTime.Now, user.Name, action, target, details, success);
        logger.LogInformation("AUDIT {User} {Action} {Target} {Details} success={Success}", user.Name, action, target, details, success);

        string line = JsonSerializer.Serialize(entry, JsonFile.Options).ReplaceLineEndings(" ") + Environment.NewLine;
        // Отмена запроса не должна терять запись о уже выполненном действии.
        await _lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(paths.AuditDirectory);
            await File.AppendAllTextAsync(FileFor(entry.Timestamp), line, Encoding.UTF8, CancellationToken.None).ConfigureAwait(false);
            CleanupLocked();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Сбой журнала не должен превращать уже выполненную в кластере операцию в ошибку для пользователя.
            logger.LogError(ex, "Не удалось записать аудит {Action} {Target}", action, target);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<IReadOnlyList<AuditEntry>> ReadRecentAsync(int limit, CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 5000);
        var result = new List<AuditEntry>(limit);
        if (!Directory.Exists(paths.AuditDirectory))
        {
            return result;
        }

        var files = Directory.GetFiles(paths.AuditDirectory, "audit-*.jsonl").OrderDescending();
        foreach (var file in files)
        {
            string[] lines;
            await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                lines = await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _lock.Release();
            }

            for (int i = lines.Length - 1; i >= 0 && result.Count < limit; i--)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                {
                    continue;
                }
                try
                {
                    if (JsonSerializer.Deserialize<AuditEntry>(lines[i], JsonFile.Options) is { } entry)
                    {
                        result.Add(entry);
                    }
                }
                catch (JsonException)
                {
                    // Повреждённая строка не должна ломать просмотр журнала.
                }
            }
            if (result.Count >= limit)
            {
                break;
            }
        }
        return result;
    }

    private string FileFor(DateTime timestamp) => Path.Combine(paths.AuditDirectory, $"audit-{timestamp:yyyy-MM}.jsonl");

    private void CleanupLocked()
    {
        if (_retentionDays <= 0 || DateTime.Now - _lastCleanup < TimeSpan.FromDays(1))
        {
            return;
        }
        _lastCleanup = DateTime.Now;
        var threshold = DateTime.Now.AddDays(-_retentionDays);
        foreach (var file in Directory.GetFiles(paths.AuditDirectory, "audit-*.jsonl"))
        {
            if (File.GetLastWriteTime(file) < threshold)
            {
                File.Delete(file);
            }
        }
    }
}
