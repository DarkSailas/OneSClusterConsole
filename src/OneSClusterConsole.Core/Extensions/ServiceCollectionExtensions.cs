using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;

namespace OneSClusterConsole.Core.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Регистрирует сервисы консоли. IDataProtectionProvider (для <see cref="CredentialStore"/>) настраивает хост.
    /// </summary>
    public static IServiceCollection AddOneSClusterConsoleCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ConsoleConfig>(configuration.GetSection("Console"));
        services.Configure<AccessConfig>(configuration.GetSection("Access"));
        services.Configure<AuditLogConfig>(configuration.GetSection("AuditLog"));
        services.Configure<ConsulConfig>(configuration.GetSection("Consul"));

        services.AddSingleton<DataPaths>();
        services.AddHttpClient<IConsulService, ConsulService>();
        services.AddSingleton<ISqlHostResolver, SqlHostResolver>();
        services.AddSingleton<IServerRegistry, ServerRegistry>();
        services.AddSingleton<ICredentialStore, CredentialStore>();
        services.AddSingleton<IRasClientPool, RasClientPool>();
        services.AddSingleton<IAuditLog, AuditLog>();
        services.AddSingleton<IWindowsServiceManager, WindowsServiceManager>();
        services.AddSingleton<IClientProcessManager, ClientProcessManager>();
        services.AddSingleton<IClusterConsoleService, ClusterConsoleService>();
        services.AddSingleton<IClusterDiscoveryService, ClusterDiscoveryService>();
        services.AddSingleton<ILicenseMonitor, LicenseMonitor>();
        services.AddSingleton<IRepositoryService, RepositoryService>();
        services.AddSingleton<IClusterAliasService, ClusterAliasService>();
        services.AddSingleton<IDbmsCheckService, DbmsCheckService>();
        services.AddSingleton<IAccessRuleStore, AccessRuleStore>();
        services.AddSingleton<IActiveDirectoryAuthService, ActiveDirectoryAuthService>();

        return services;
    }
}
