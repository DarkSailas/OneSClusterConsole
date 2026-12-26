namespace OneSClusterConsole.Core.Models;

/// <summary>Запись адреса хранилища конфигураций 1С (из 1C_RepoHttp).</summary>
public sealed record RepositoryItem
{
    public string Repository { get; init; } = "";
    public string Name => Repository;
    public string Platform { get; init; } = "";
    public string OldAddress { get; init; } = "";
    public string NewAddress { get; init; } = "";
    public string ShortAddress { get; init; } = "";
    public string PreferredAddress => IsHttpsAddress(ShortAddress) ? ShortAddress
        : IsHttpsAddress(NewAddress) ? NewAddress : "";
    private static bool IsHttpsAddress(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
    public string Directory { get; init; } = "";
    public string DiskPath => Directory;
    public string LastModified { get; init; } = "";
    public string Note { get; init; } = "";
    public bool HasHttps => PreferredAddress.Length != 0;
    public bool IsActive { get; init; } = true;
    public string Host { get; init; } = "";
    public int Port { get; init; }
}

/// <summary>Сводка по запущенной службе crserver и её публикации в IIS.</summary>
public sealed record RepositoryInstanceSummary
{
    public int Port { get; init; }
    public string Platform { get; init; } = "";
    public int RepoCount { get; init; }
    public string HttpsEndpoint { get; init; } = "";
    public bool IsHttpsPublished { get; init; } = true;
}

/// <summary>Сводный отчёт по всем опубликованным хранилищам конфигураций.</summary>
public sealed record RepositoryReport
{
    public bool Warning { get; init; }
    public bool Enabled { get; init; } = true;
    public DateTimeOffset LoadedAt { get; init; } = DateTimeOffset.Now;
    public IReadOnlyList<RepositoryItem> Items { get; init; } = [];
    public int TotalCount => Items.Count;
    public int HttpsCount => Items.Count(i => i.HasHttps);
    public int TcpOnlyCount => Items.Count(i => !i.HasHttps);
    public DateTimeOffset? SourceUpdatedAt { get; init; }
    public string SourceKind { get; init; } = "";
    public string SourceFile { get; init; } = "";
    public string SourcePath => SourceFile;
    public string ServerHost { get; init; } = "test-s-1c-rep.example.int";
    public string ServerStatus { get; init; } = "Нет данных";
    public IReadOnlyList<RepositoryInstanceSummary> Instances { get; init; } = [];
}
