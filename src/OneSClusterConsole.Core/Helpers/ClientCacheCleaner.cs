using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Helpers;

/// <summary>Удаляет только каталоги кэша баз в проверенном профиле, сохраняя настройки и ссылки.</summary>
internal static class ClientCacheCleaner
{
    internal static ClientCacheClearResult Clear(string profilePath, CancellationToken ct = default)
    {
        string profile = Path.GetFullPath(profilePath);
        int removed = 0;
        var errors = new List<string>();
        foreach (string location in new[] { "Local", "Roaming" })
        {
            try
            {
                // Проверяем каждый компонент: junction может находиться и на уровне AppData.
                string root = profile;
                foreach (string part in new[] { "AppData", location, "1C", "1cv8" })
                {
                    root = Path.Combine(root, part);
                    EnsureDirectory(root);
                }
                foreach (string directory in Directory.GetDirectories(root))
                {
                    ct.ThrowIfCancellationRequested();
                    string name = Path.GetFileName(directory);
                    if (!Guid.TryParse(name, out _) && !name.StartsWith("snccntx", StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        DeleteCacheDirectory(directory, ct);
                        removed++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        errors.Add($"{location}/{name}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
            {
                // Отсутствующий корень кэша — штатный пустой кэш.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{location}: {ex.Message}");
            }
        }
        return errors.Count == 0
            ? new(true, removed, removed == 0 ? "Кэш уже пуст." : $"Удалено папок кэша: {removed}.")
            : new(false, removed, $"Удалено папок кэша: {removed}; ошибки: {string.Join("; ", errors.Take(3))}");
    }

    private static void EnsureDirectory(string path)
    {
        var attributes = File.GetAttributes(path);
        if (!attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Каталог кэша содержит ссылку или не является папкой — очистка пропущена.");
    }

    private static void DeleteCacheDirectory(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        EnsureDirectory(path);
        foreach (string entry in Directory.GetFileSystemEntries(path))
        {
            ct.ThrowIfCancellationRequested();
            var attributes = File.GetAttributes(entry);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("В кэше обнаружена ссылка — очистка папки остановлена.");
            if (attributes.HasFlag(FileAttributes.Directory))
                DeleteCacheDirectory(entry, ct);
            else
                File.Delete(entry);
        }
        Directory.Delete(path);
    }
}
