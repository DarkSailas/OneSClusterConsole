using System.Security.Principal;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Helpers;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;
using OneSClusterConsole.Web.Security;
using Xunit;

namespace OneSClusterConsole.Tests.Core;

public class ClusterAliasAndAccessRuleTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DataPaths _paths;

    public ClusterAliasAndAccessRuleTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "OneSClusterConsole.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _paths = new DataPaths(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup failure
        }
    }

    [Fact]
    public void PersonalGroup_UsesOnlyTheCurrentUsersSidAssignments()
    {
        const string sid = "S-1-5-21-9-9-9-1001";
        var config = new AccessConfig
        {
            Domain = "example.test",
            Rules = [
                new AccessRule { Groups = ["legacy"], Role = ConsoleRole.Operator },
                new AccessRule { UserSid = sid, InfobaseId = Guid.NewGuid() },
                new AccessRule { UserSid = "S-1-5-21-9-9-9-1002", InfobaseId = Guid.NewGuid() }
            ]
        };
        var resolver = new AccessResolver(new StaticMonitor<AccessConfig>(config), NullLogger<AccessResolver>.Instance);
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"EXAMPLE\onesclusterconsole_user", "legacy" };
        var grant = resolver.Resolve(new HashSet<SecurityIdentifier>(), groups, userSid: sid);
        grant.MaxRole.Should().Be(ConsoleRole.Viewer);
        grant.RuleIndexes.Should().Equal(1);

        resolver.Resolve(new HashSet<SecurityIdentifier>(), groups, userSid: "S-1-5-21-9-9-9-1003")
            .RuleIndexes.Should().BeEmpty();
        resolver.Resolve(new HashSet<SecurityIdentifier>(), new HashSet<string> { "legacy" }, userSid: sid)
            .RuleIndexes.Should().Equal(0);
        config.PersonalAccessOnly = true;
        resolver.Resolve(new HashSet<SecurityIdentifier>(), new HashSet<string> { "legacy" }, userSid: sid)
            .MaxRole.Should().Be(ConsoleRole.None);
    }

    [Fact]
    public async Task ClusterAliasService_SetGetAndPersist_WorksCorrectly()
    {
        var service1 = new ClusterAliasService(_paths, NullLogger<ClusterAliasService>.Instance);
        var clusterId = Guid.NewGuid();

        await service1.SetAsync(clusterId, "ЗУП ПРОД", "Основной продуктивный кластер");

        var entry = await service1.GetAsync(clusterId);
        entry.Should().NotBeNull();
        entry!.Alias.Should().Be("ЗУП ПРОД");
        entry.Description.Should().Be("Основной продуктивный кластер");

        // Verify persistence with a second instance reading from the same file
        var service2 = new ClusterAliasService(_paths, NullLogger<ClusterAliasService>.Instance);
        var all = await service2.GetAllAsync();
        all.Should().ContainKey(clusterId);
        all[clusterId].Alias.Should().Be("ЗУП ПРОД");

        // Remove alias
        await service2.RemoveAsync(clusterId);
        var afterRemove = await service2.GetAsync(clusterId);
        afterRemove.Should().BeNull();
    }

    [Fact]
    public async Task AccessRuleStore_SavesAndResolvesDynamicRules()
    {
        var adminGroup = new SecurityIdentifier("S-1-5-21-9-9-9-1001");
        var devGroup = new SecurityIdentifier("S-1-5-21-9-9-9-1002");
        var cluster1 = Guid.NewGuid();

        var fallbackConfig = Options.Create(new AccessConfig
        {
            AdminGroups = [adminGroup.Value]
        });

        var store = new AccessRuleStore(_paths, fallbackConfig, NullLogger<AccessRuleStore>.Instance);

        // Initially seeded from fallback
        var initial = await store.GetRulesAsync();
        initial.AdminGroups.Should().Contain(adminGroup.Value);

        // Save new dynamic rule
        var newDoc = new AccessRulesDocument
        {
            AdminGroups = [adminGroup.Value],
            Rules =
            [
                new AccessRule
                {
                    Name = "Dev Group Rule",
                    Groups = [devGroup.Value],
                    Role = ConsoleRole.Operator,
                    ServerGroups = ["DEV"],
                    Clusters = [cluster1.ToString("D")]
                }
            ]
        };

        await store.SaveRulesAsync(newDoc);

        // Integrate with AccessResolver
        var resolver = new AccessResolver(
            new StaticMonitor<AccessConfig>(fallbackConfig.Value),
            NullLogger<AccessResolver>.Instance,
            store);

        var grant = resolver.Resolve(new HashSet<SecurityIdentifier> { devGroup });
        grant.IsSuperAdmin.Should().BeFalse();
        grant.MaxRole.Should().Be(ConsoleRole.Operator);
        grant.RuleIndexes.Should().Contain(0);

        var scopes = resolver.ScopesFor(grant.RuleIndexes);
        scopes.Should().HaveCount(1);
        scopes[0].Role.Should().Be(ConsoleRole.Operator);
        scopes[0].ServerGroups.Should().Contain("DEV");
        scopes[0].MatchesCluster(cluster1, "AnyName").Should().BeTrue();
    }

    [Fact]
    public void ClusterMatching_WildcardsAndAliases_MatchExpectedClusters()
    {
        var clusterId = Guid.NewGuid();
        var scopeWithUppMask = new AccessScope(ConsoleRole.Operator, [], [], ["*upp*"]);

        // Matches cluster name containing upp
        scopeWithUppMask.MatchesCluster(clusterId, "upp-prod-cluster", null).Should().BeTrue();

        // Matches alias containing upp
        scopeWithUppMask.MatchesCluster(clusterId, "cluster-1545", "UPP Production").Should().BeTrue();

        // Matches cyrillic wildcard
        var scopeWithCyrillic = new AccessScope(ConsoleRole.Operator, [], [], ["*упп*"]);
        scopeWithCyrillic.MatchesCluster(clusterId, "cluster-1545", "УПП ПРОД").Should().BeTrue();

        // Does not match unrelated cluster
        scopeWithUppMask.MatchesCluster(clusterId, "erp-prod", "ERP Продакшн").Should().BeFalse();

        // Substring matching without explicit wildcard
        var scopeSimple = new AccessScope(ConsoleRole.Operator, [], [], ["ERP"]);
        scopeSimple.MatchesCluster(clusterId, "cluster_erp_main", null).Should().BeTrue();
        scopeSimple.MatchesCluster(clusterId, "cluster-01", "ERP Тестовый").Should().BeTrue();
    }

    [Fact]
    public void AccessResolver_GroupWildcards_MatchCorrectly()
    {
        var fallbackConfig = Options.Create(new AccessConfig
        {
            AdminGroups = ["*admins*"],
            Rules =
            [
                new AccessRule
                {
                    Name = "UPP Rule",
                    Groups = ["*upp*"],
                    Role = ConsoleRole.Operator,
                    Clusters = ["*upp*"]
                }
            ]
        });

        var resolver = new AccessResolver(
            new StaticMonitor<AccessConfig>(fallbackConfig.Value),
            NullLogger<AccessResolver>.Instance);

        var grantAdmin = resolver.Resolve(new HashSet<SecurityIdentifier>(), new HashSet<string> { "DOMAIN\\1C_Admins_Global" });
        grantAdmin.IsSuperAdmin.Should().BeTrue();

        var grantUpp = resolver.Resolve(new HashSet<SecurityIdentifier>(), new HashSet<string> { "DOMAIN\\grp_1c_upp_devs" });
        grantUpp.IsSuperAdmin.Should().BeFalse();
        grantUpp.MaxRole.Should().Be(ConsoleRole.Operator);
        grantUpp.RuleIndexes.Should().Contain(0);
    }

    private sealed class StaticMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
