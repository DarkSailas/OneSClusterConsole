using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Ras.Protocol;
using OneSClusterConsole.Tests.Ras;
using OneSClusterConsole.Web.Security;

namespace OneSClusterConsole.Tests.Core;

public class AccessAndDefaultsTests
{
    private static readonly Guid ClusterId = Guid.Parse("1417751e-1f71-412f-b5e3-0600979407a4");
    private static readonly Guid InfobaseId = Guid.Parse("0670afcf-72c7-4883-9f6c-054d13d54085");
    private const string DefaultUser = "demo_admin";
    private const string DefaultPassword = "default-secret-pw";

    private static readonly SecurityIdentifier AdminGroup = new("S-1-5-21-1-2-3-5001");
    private static readonly SecurityIdentifier DevGroup = new("S-1-5-21-1-2-3-5002");
    private static readonly SecurityIdentifier ViewGroup = new("S-1-5-21-1-2-3-5003");

    private static AccessResolver Resolver() => new(
        new StaticMonitor<AccessConfig>(new AccessConfig
        {
            AdminGroups = [AdminGroup.Value],
            Rules =
            [
                new AccessRule { Groups = [DevGroup.Value], Role = ConsoleRole.Operator, ServerGroups = ["DEV"] },
                new AccessRule { Groups = [ViewGroup.Value], Role = ConsoleRole.Viewer, Servers = ["prod01:1545"] },
            ],
        }),
        NullLogger<AccessResolver>.Instance);

    private sealed class StaticMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    [Fact]
    public void AdminGroup_IsSuperAdminOnEveryServer()
    {
        var grant = Resolver().Resolve(new HashSet<SecurityIdentifier> { AdminGroup });

        grant.IsSuperAdmin.Should().BeTrue();
        var user = new ConsoleUser("S-1", "a", grant.MaxRole, grant.IsSuperAdmin);
        user.RoleFor(new RasServerEntry { Host = "any", Port = 1 }).Should().Be(ConsoleRole.Admin);
    }

    [Fact]
    public void Rules_GiveRolesOnlyOnMatchingServers()
    {
        var resolver = Resolver();
        var grant = resolver.Resolve(new HashSet<SecurityIdentifier> { DevGroup, ViewGroup });
        var user = new ConsoleUser("S-2", "dev", grant.MaxRole, false, resolver.ScopesFor(grant.RuleIndexes));

        grant.IsSuperAdmin.Should().BeFalse();
        grant.MaxRole.Should().Be(ConsoleRole.Operator);
        user.RoleFor(new RasServerEntry { Host = "dev01", Port = 1545, Group = "dev" }).Should().Be(ConsoleRole.Operator);
        user.RoleFor(new RasServerEntry { Host = "prod01", Port = 1545, Group = "PROD" }).Should().Be(ConsoleRole.Viewer);
        user.RoleFor(new RasServerEntry { Host = "prod02", Port = 1545, Group = "PROD" }).Should().Be(ConsoleRole.None);
    }

    [Fact]
    public void UserWithoutGroups_HasNoAccess()
    {
        var grant = Resolver().Resolve(new HashSet<SecurityIdentifier> { new("S-1-5-21-1-2-3-9999") });
        grant.MaxRole.Should().Be(ConsoleRole.None);
        grant.RuleIndexes.Should().BeEmpty();
    }

    /// <summary>Как реальный RAS: у кластера есть администратор, неверный логин отвергается сразу при аутентификации.</summary>
    private sealed class ClusterWithAdmin(string user, string password)
    {
        public List<RasCredentials> InfobaseAuth { get; } = [];

        public FakeReply Handle(FakeRequest request)
        {
            switch (request.Type)
            {
                case RasMessageType.GetClustersRequest:
                    return new FakeReply.Message(RasMessageType.GetClustersResponse, FakeRasServer.Body(w =>
                    {
                        w.WriteSize(1);
                        RasSerializer.WriteCluster(w, new ClusterInfo { Id = ClusterId, Name = "Кластер", Host = "app", Port = 1541 }, 10);
                    }));
                case RasMessageType.GetAgentVersionRequest:
                    return new FakeReply.Message(RasMessageType.GetAgentVersionResponse, FakeRasServer.Body(w => w.WriteString("8.3.27")));
                case RasMessageType.AuthenticateClusterRequest:
                    var reader = new RasReader(request.Body);
                    reader.ReadUuid();
                    return reader.ReadString() == user & reader.ReadString() == password
                        ? new FakeReply.Void()
                        : new FakeReply.Error("Администратор кластера не аутентифицирован");
                case RasMessageType.AddInfobaseAuthenticationRequest:
                    var ib = new RasReader(request.Body);
                    ib.ReadUuid();
                    InfobaseAuth.Add(new RasCredentials(ib.ReadString(), ib.ReadString()));
                    return new FakeReply.Void();
                case RasMessageType.GetSessionsRequest:
                    return new FakeReply.Message(RasMessageType.GetSessionsResponse, FakeRasServer.Body(w => w.WriteSize(0)));
                case RasMessageType.GetClusterAdminsRequest:
                    return new FakeReply.Message(RasMessageType.GetClusterAdminsResponse, FakeRasServer.Body(w => w.WriteSize(0)));
                case RasMessageType.GetInfobaseInfoRequest:
                    return InfobaseAuth.Contains(new RasCredentials(DefaultUser, DefaultPassword))
                        ? new FakeReply.Message(RasMessageType.GetInfobaseInfoResponse, FakeRasServer.Body(w =>
                            RasSerializer.WriteInfobase(w, new InfobaseInfo { Id = InfobaseId, Name = "zup", DbPassword = "sql-pw" }, 10)))
                        : new FakeReply.Error("Недостаточно прав пользователя на информационную базу zup");
                default:
                    return new FakeReply.Error($"unexpected {request.Type}");
            }
        }
    }

    [Fact]
    public async Task DefaultCredentials_AreUsedSilently_ForClusterAndInfobase()
    {
        var cluster = new ClusterWithAdmin(DefaultUser, DefaultPassword);
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData(new DefaultCredentialsConfig { User = DefaultUser, Password = DefaultPassword });
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });

        (await data.Console.GetSessionsAsync(TestData.Viewer, entry.Key, ClusterId, null)).Should().BeEmpty("пустой вход отвергнут, подошли учётные данные по умолчанию");
        var info = await data.Console.GetInfobaseAsync(TestData.Viewer, entry.Key, ClusterId, InfobaseId);

        info.Name.Should().Be("zup");
        info.DbPassword.Should().BeEmpty();
        var tree = await data.Console.GetTreeAsync(TestData.Viewer);
        tree.Single().Clusters.Single().HasSavedCredentials.Should().BeFalse("пароль по умолчанию не считается сохранённым пользователем");
        Directory.Exists(data.Paths.CredentialsDirectory).Should().BeFalse("пароль по умолчанию никуда не записывается");
        (await data.Audit.ReadRecentAsync(100)).Should().NotContain(e => (e.Details ?? "").Contains(DefaultPassword));
    }

    [Fact]
    public async Task WrongDefaultCredentials_LeadToCredentialsDialog()
    {
        var cluster = new ClusterWithAdmin("other_admin", "x");
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData(new DefaultCredentialsConfig { User = DefaultUser, Password = DefaultPassword });
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });

        var act = () => data.Console.GetSessionsAsync(TestData.Viewer, entry.Key, ClusterId, null);
        var error = (await act.Should().ThrowAsync<CredentialsRequiredException>()).Which;

        error.Scope.Should().Be(CredentialScope.Cluster);
        error.Message.Should().NotContain(DefaultPassword).And.NotContain(DefaultUser);

        await data.Console.AuthenticateAsync(TestData.Viewer, new CredentialKey(entry.Key, CredentialScope.Cluster, ClusterId),
            new RasCredentials("other_admin", "x"), remember: false);
        (await data.Console.GetSessionsAsync(TestData.Viewer, entry.Key, ClusterId, null)).Should().BeEmpty();
    }

    [Fact]
    public async Task ScopedUser_SeesOnlyAllowedServers_AndGets403Elsewhere()
    {
        var cluster = new ClusterWithAdmin("", "");
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var dev = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port, Group = "DEV" });
        var prod = await data.Registry.SaveAsync(new RasServerEntry { Host = "localhost", Port = server.Port, Group = "PROD" });
        var devOperator = new ConsoleUser("S-1-5-21-7-7-7-1", @"CORP\dev", ConsoleRole.Operator, false,
            [new AccessScope(ConsoleRole.Operator, ["DEV"], [])]);

        var tree = await data.Console.GetTreeAsync(devOperator);
        tree.Select(n => n.Server.Key).Should().Equal(dev.Key);

        var foreign = () => data.Console.GetSessionsAsync(devOperator, prod.Key, ClusterId, null);
        await foreign.Should().ThrowAsync<UnauthorizedAccessException>();
        var terminate = () => data.Console.TerminateSessionsAsync(devOperator, prod.Key, ClusterId, [Guid.NewGuid()], "x");
        await terminate.Should().ThrowAsync<UnauthorizedAccessException>();

        (await data.Console.GetSessionsAsync(devOperator, dev.Key, ClusterId, null)).Should().BeEmpty();
    }

    [Fact]
    public void CanAccessCluster_HonorsConfiguredClusterList()
    {
        var server = new RasServerEntry { Host = "test-s-app01", Port = 1545, Group = "DEV" };
        var allowedClusterId = Guid.NewGuid();
        var deniedClusterId = Guid.NewGuid();

        // 1. SuperAdmin can access any cluster
        var admin = new ConsoleUser("S-1", "admin", ConsoleRole.Admin, IsSuperAdmin: true);
        admin.CanAccessCluster(server, allowedClusterId, "MainCluster").Should().BeTrue();
        admin.CanAccessCluster(server, deniedClusterId, "OtherCluster").Should().BeTrue();

        // 2. Developer with specific cluster constraint
        var dev = new ConsoleUser("S-2", "dev", ConsoleRole.Operator, IsSuperAdmin: false,
            [new AccessScope(ConsoleRole.Operator, ["DEV"], [], [allowedClusterId.ToString(), "DevCluster"])]);
        dev.CanAccessCluster(server, allowedClusterId, "AnyName").Should().BeTrue();
        dev.CanAccessCluster(server, deniedClusterId, "DevCluster").Should().BeTrue();
        dev.CanAccessCluster(server, deniedClusterId, "ForbiddenCluster").Should().BeFalse();
        dev.RoleForCluster(server, deniedClusterId, "ForbiddenCluster").Should().Be(ConsoleRole.None);
        dev.RoleForCluster(server, allowedClusterId, "AnyName").Should().Be(ConsoleRole.Operator);

        // 3. User with empty Clusters list gets access to all clusters on the allowed server
        var operatorUser = new ConsoleUser("S-3", "op", ConsoleRole.Operator, IsSuperAdmin: false,
            [new AccessScope(ConsoleRole.Operator, ["DEV"], [], [])]);
        operatorUser.CanAccessCluster(server, allowedClusterId, "AnyCluster").Should().BeTrue();
        operatorUser.CanAccessCluster(server, deniedClusterId, "OtherCluster").Should().BeTrue();
    }
}
