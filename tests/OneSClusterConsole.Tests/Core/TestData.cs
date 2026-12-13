using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;

namespace OneSClusterConsole.Tests.Core;

/// <summary>Временный каталог данных и собранные сервисы Core для тестов.</summary>
internal sealed class TestData : IAsyncDisposable
{
    public TestData(DefaultCredentialsConfig? defaults = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "OneSClusterConsole.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Paths = new DataPaths(Root);
        Config = Options.Create(new ConsoleConfig
        {
            DataDirectory = Root,
            Ras = new RasConfig { ConnectTimeoutSeconds = 3, RequestTimeoutSeconds = 3 },
            DefaultCredentials = defaults ?? new DefaultCredentialsConfig(),
        });
        Registry = new ServerRegistry(Paths, NullLogger<ServerRegistry>.Instance);
        Credentials = new CredentialStore(Paths, Protection, NullLogger<CredentialStore>.Instance);
        Audit = new AuditLog(Paths, Options.Create(new AuditLogConfig()), NullLogger<AuditLog>.Instance);
        Pool = new RasClientPool(Config, NullLoggerFactory.Instance);
        Console = new ClusterConsoleService(Registry, Pool, Credentials, Audit, Config, NullLogger<ClusterConsoleService>.Instance);
    }

    public static readonly ConsoleUser Admin = new("S-1-5-21-1000-1000-1000-1001", @"CORP\admin", ConsoleRole.Admin);
    public static readonly ConsoleUser Operator = new("S-1-5-21-1000-1000-1000-1002", @"CORP\operator", ConsoleRole.Operator);
    public static readonly ConsoleUser Viewer = new("S-1-5-21-1000-1000-1000-1003", @"CORP\viewer", ConsoleRole.Viewer);

    public FakeWindowsServiceManager WindowsServices { get; } = new();
    public string Root { get; }
    public DataPaths Paths { get; }
    public IOptions<ConsoleConfig> Config { get; }
    public IDataProtectionProvider Protection { get; } = new EphemeralDataProtectionProvider();
    public ServerRegistry Registry { get; }
    public CredentialStore Credentials { get; }
    public AuditLog Audit { get; }
    public RasClientPool Pool { get; }
    public ClusterConsoleService Console { get; }

    public async ValueTask DisposeAsync()
    {
        await Pool.DisposeAsync();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
