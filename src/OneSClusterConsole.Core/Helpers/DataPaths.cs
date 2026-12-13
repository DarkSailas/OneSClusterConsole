using System.Text.Json;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Models;

namespace OneSClusterConsole.Core.Helpers;

/// <summary>Пути к файлам данных консоли.</summary>
public sealed class DataPaths
{
    public DataPaths(IOptions<ConsoleConfig> options)
        : this(options.Value.DataDirectory)
    {
    }

    public DataPaths(string dataDirectory)
    {
        Root = Path.IsPathRooted(dataDirectory)
            ? dataDirectory
            : Path.Combine(AppContext.BaseDirectory, dataDirectory);
    }

    public string Root { get; }

    public string ServersFile => Path.Combine(Root, "servers.json");

    /// <summary>Ключи серверов, удалённых из реестра после автообнаружения: повторно не добавляются.</summary>
    public string DiscoveryExcludedFile => Path.Combine(Root, "discovery-excluded.json");

    /// <summary>Алиасы (вторые имена) кластеров.</summary>
    public string ClusterAliasesFile => Path.Combine(Root, "cluster-aliases.json");

    /// <summary>Правила доступа AD и группы суперадминистраторов (RBAC).</summary>
    public string AccessRulesFile => Path.Combine(Root, "access-rules.json");

    public string CredentialsDirectory => Path.Combine(Root, "credentials");

    public string KeysDirectory => Path.Combine(Root, "keys");

    public string AuditDirectory => Path.Combine(Root, "audit");
}

/// <summary>Атомарная запись JSON: временный файл + замена, чтобы сбой не оставил полфайла.</summary>
public static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static async Task<T?> ReadAsync<T>(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return default;
        }
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        return await JsonSerializer.DeserializeAsync<T>(stream, Options, cancellationToken).ConfigureAwait(false);
    }

    public static async Task WriteAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken).ConfigureAwait(false);
        }
        File.Move(temp, path, overwrite: true);
    }
}
