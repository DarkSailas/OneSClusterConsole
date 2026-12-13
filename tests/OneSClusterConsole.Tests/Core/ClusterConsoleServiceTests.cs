using System.Net;
using System.Net.Sockets;
using OneSClusterConsole.Core.Interfaces;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Core.Services;
using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Ras.Protocol;
using OneSClusterConsole.Tests.Ras;

namespace OneSClusterConsole.Tests.Core;

public class ClusterConsoleServiceTests
{
    private static readonly Guid ClusterId = Guid.Parse("b57ef5c9-bdac-46b5-8ddc-9c2a88a2c4f3");
    private static readonly Guid InfobaseId = Guid.Parse("0670afcf-72c7-4883-9f6c-054d13d54085");
    private const string NotAuthenticated = "Администратор кластера не аутентифицирован";

    /// <summary>Фейковый кластер с администратором admin/secret.</summary>
    private sealed class FakeCluster
    {
        private volatile bool _authenticated;
        public InfobaseInfo Infobase { get; set; } = new() { Id = InfobaseId, Name = "upp", DbPassword = "db-secret", DbServer = "sql01", Dbms = "MSSQLServer" };
        public InfobaseInfo? Updated { get; private set; }

        public FakeReply Handle(FakeRequest request)
        {
            switch (request.Type)
            {
                case RasMessageType.GetClustersRequest:
                    return new FakeReply.Message(RasMessageType.GetClustersResponse, FakeRasServer.Body(w =>
                    {
                        w.WriteSize(1);
                        RasSerializer.WriteCluster(w, new ClusterInfo { Id = ClusterId, Name = "Главный", Host = "app01", Port = 1541 }, 10);
                    }));
                case RasMessageType.GetAgentVersionRequest:
                    return new FakeReply.Message(RasMessageType.GetAgentVersionResponse, FakeRasServer.Body(w => w.WriteString("8.3.25.1445")));
                case RasMessageType.AuthenticateClusterRequest:
                    var reader = new RasReader(request.Body);
                    reader.ReadUuid();
                    _authenticated = reader.ReadString() == "admin" & reader.ReadString() == "secret";
                    return new FakeReply.Void();
                case RasMessageType.AddInfobaseAuthenticationRequest:
                    return new FakeReply.Void();
            }

            if (!_authenticated)
            {
                return new FakeReply.Error(NotAuthenticated);
            }

            switch (request.Type)
            {
                case RasMessageType.GetClusterAdminsRequest:
                    return new FakeReply.Message(RasMessageType.GetClusterAdminsResponse, FakeRasServer.Body(w => w.WriteSize(0)));
                case RasMessageType.GetSessionsRequest:
                    return new FakeReply.Message(RasMessageType.GetSessionsResponse, FakeRasServer.Body(w => w.WriteSize(0)));
                case RasMessageType.GetInfobaseInfoRequest:
                    return new FakeReply.Message(RasMessageType.GetInfobaseInfoResponse,
                        FakeRasServer.Body(w => RasSerializer.WriteInfobase(w, Updated ?? Infobase, 10)));
                case RasMessageType.UpdateInfobaseRequest:
                    var body = new RasReader(request.Body);
                    body.ReadUuid();
                    Updated = RasSerializer.ReadInfobase(ref body, 10);
                    return new FakeReply.Void();
                case RasMessageType.TerminateSessionRequest:
                    return new FakeReply.Void();
                default:
                    return new FakeReply.Error($"unexpected {request.Type}");
            }
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task GetTree_ReportsUnavailableServerWithoutFailingOthers()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port, Description = "живой" });
        await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = FreePort(), Description = "мёртвый" });

        var tree = await data.Console.GetTreeAsync(TestData.Viewer);

        var alive = tree.Single(n => n.Server.Description == "живой");
        alive.Error.Should().BeNull();
        alive.AgentVersion.Should().Be("8.3.25.1445");
        alive.ServiceVersion.Should().Be(10);
        alive.Clusters.Should().ContainSingle().Which.Name.Should().Be("Главный");

        var dead = tree.Single(n => n.Server.Description == "мёртвый");
        dead.Error.Should().NotBeNullOrEmpty();
        dead.Clusters.Should().BeEmpty();
    }

    [Fact]
    public async Task ClusterWithAdmin_RequiresCredentials_ThenUsesSavedOnes()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });

        var noCredentials = () => data.Console.GetSessionsAsync(TestData.Operator, entry.Key, ClusterId, null);
        (await noCredentials.Should().ThrowAsync<CredentialsRequiredException>()).Which.Scope.Should().Be(CredentialScope.Cluster);

        var key = new CredentialKey(entry.Key, CredentialScope.Cluster, ClusterId);
        var wrong = () => data.Console.AuthenticateAsync(TestData.Operator, key, new RasCredentials("admin", "bad"), remember: true);
        await wrong.Should().ThrowAsync<CredentialsRequiredException>();
        (await data.Credentials.GetAsync(TestData.Operator, key)).Should().BeNull("неверный пароль не сохраняется");

        await data.Console.AuthenticateAsync(TestData.Operator, key, new RasCredentials("admin", "secret"), remember: true);
        (await data.Console.GetSessionsAsync(TestData.Operator, entry.Key, ClusterId, null)).Should().BeEmpty();

        // Новое соединение (например, после перезапуска службы) берёт сохранённые учётные данные само.
        await data.Pool.InvalidateAsync(TestData.Operator, entry.Key);
        (await data.Console.GetSessionsAsync(TestData.Operator, entry.Key, ClusterId, null)).Should().BeEmpty();

        var tree = await data.Console.GetTreeAsync(TestData.Operator);
        tree.Single().Clusters.Single().HasSavedCredentials.Should().BeTrue();
    }

    [Fact]
    public async Task ParallelFirstRequests_WaitForSavedCredentials()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });
        await data.Credentials.SaveAsync(TestData.Operator, new CredentialKey(entry.Key, CredentialScope.Cluster, ClusterId), new RasCredentials("admin", "secret"));

        // Как браузер: сеансы, базы и процессы параллельно на свежем соединении.
        var calls = Enumerable.Range(0, 6).Select(_ => data.Console.GetSessionsAsync(TestData.Operator, entry.Key, ClusterId, null));
        var results = await Task.WhenAll(calls);

        results.Should().AllSatisfy(r => r.Should().BeEmpty());
        server.Requests.Where(r => r.Type == RasMessageType.AuthenticateClusterRequest)
            .Select(r =>
            {
                var reader = new RasReader(r.Body);
                reader.ReadUuid();
                return reader.ReadString();
            })
            .Should().AllBe("admin", "пустая неявная аутентификация не должна уходить при сохранённых данных");
    }

    [Fact]
    public async Task WrongPasswordAttempt_DoesNotBreakWorkingSavedCredentials()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });
        var key = new CredentialKey(entry.Key, CredentialScope.Cluster, ClusterId);
        await data.Console.AuthenticateAsync(TestData.Operator, key, new RasCredentials("admin", "secret"), remember: true);

        var typo = () => data.Console.AuthenticateAsync(TestData.Operator, key, new RasCredentials("admin", "secrte"), remember: true);
        await typo.Should().ThrowAsync<CredentialsRequiredException>();

        (await data.Console.GetSessionsAsync(TestData.Operator, entry.Key, ClusterId, null)).Should().BeEmpty();
    }

    [Fact]
    public async Task Credentials_OfOneUser_AreNotUsedForAnother()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });

        await data.Console.AuthenticateAsync(TestData.Admin, new CredentialKey(entry.Key, CredentialScope.Cluster, ClusterId),
            new RasCredentials("admin", "secret"), remember: true);

        // Отдельное соединение другого пользователя проходит неявную аутентификацию и получает отказ.
        var other = () => data.Console.GetSessionsAsync(TestData.Viewer, entry.Key, ClusterId, null);
        await other.Should().ThrowAsync<CredentialsRequiredException>();
    }

    [Fact]
    public async Task Viewer_CannotTerminateSessions()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });

        var act = () => data.Console.TerminateSessionsAsync(TestData.Viewer, entry.Key, ClusterId, [Guid.NewGuid()], "bye");

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        server.Requests.Should().NotContain(r => r.Type == RasMessageType.TerminateSessionRequest);
    }

    [Fact]
    public async Task UpdateInfobaseAccess_ChangesOnlyRequestedFieldsAndHidesDbPassword()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });
        await data.Console.AuthenticateAsync(TestData.Operator, new CredentialKey(entry.Key, CredentialScope.Cluster, ClusterId),
            new RasCredentials("admin", "secret"), remember: false);

        var result = await data.Console.UpdateInfobaseAccessAsync(TestData.Operator, entry.Key, ClusterId, InfobaseId,
            new InfobaseAccessUpdate { SessionsDeny = true, DeniedMessage = "Регламент", PermissionCode = "123" });

        cluster.Updated.Should().NotBeNull();
        cluster.Updated!.SessionsDeny.Should().BeTrue();
        cluster.Updated.DeniedMessage.Should().Be("Регламент");
        cluster.Updated.ScheduledJobsDeny.Should().BeFalse();
        cluster.Updated.DbPassword.Should().Be("db-secret", "пароль СУБД возвращается серверу без изменений");
        result.DbPassword.Should().BeEmpty("пароль СУБД не уходит клиенту");
        result.SessionsDeny.Should().BeTrue();

        var auditEntries = await data.Audit.ReadRecentAsync(10);
        auditEntries.Should().Contain(e => e.Action == "infobase-access" && e.Success && e.User == TestData.Operator.Name);
    }

    [Fact]
    public async Task TerminateSessions_AuditsEachSession()
    {
        var cluster = new FakeCluster();
        await using var server = new FakeRasServer(cluster.Handle);
        await using var data = new TestData();
        var entry = await data.Registry.SaveAsync(new RasServerEntry { Host = "127.0.0.1", Port = server.Port });
        await data.Console.AuthenticateAsync(TestData.Operator, new CredentialKey(entry.Key, CredentialScope.Cluster, ClusterId),
            new RasCredentials("admin", "secret"), remember: false);

        int count = await data.Console.TerminateSessionsAsync(TestData.Operator, entry.Key, ClusterId, [Guid.NewGuid(), Guid.NewGuid()], "Обновление");

        count.Should().Be(2);
        (await data.Audit.ReadRecentAsync(10)).Count(e => e.Action == "session-terminate").Should().Be(2);
    }

    [Fact]
    public void BuildLicenseUsage_GroupsByPresentationAndSource()
    {
        LicenseInfo Lic(string name, bool server) => new() { ShortPresentation = name, IssuedByServer = server };
        var sessions = new[]
        {
            new SessionInfo { Licenses = [Lic("Клиент ORG1", false)] },
            new SessionInfo { Licenses = [Lic("Клиент ORG1", false)] },
            new SessionInfo { Licenses = [Lic("Сервер 8.3", true)] },
            new SessionInfo(),
        };

        var usage = ClusterConsoleService.BuildLicenseUsage(sessions);

        usage.Should().Equal(
            new LicenseUsageRow("Клиентская", "Клиент ORG1", false, 2),
            new LicenseUsageRow("Серверная", "Сервер 8.3", true, 1));
    }
}
