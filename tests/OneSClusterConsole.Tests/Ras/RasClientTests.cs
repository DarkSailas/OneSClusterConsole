using OneSClusterConsole.Ras;
using OneSClusterConsole.Ras.Models;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Tests.Ras;

public class RasClientTests
{
    private static readonly Guid ClusterId = Guid.Parse("a2251481-7566-4863-8f5c-c770a78d66fe");
    private static readonly Guid InfobaseId = Guid.Parse("f16b9e4c-0105-44ab-8a2d-567e3cf38585");

    private static readonly RasConnectionOptions FastOptions = new()
    {
        ConnectTimeout = TimeSpan.FromSeconds(3),
        RequestTimeout = TimeSpan.FromSeconds(3),
    };

    private static byte[] ClustersBody(int version) => FakeRasServer.Body(w =>
    {
        w.WriteSize(1);
        RasSerializer.WriteCluster(w, new ClusterInfo
        {
            Id = ClusterId,
            Host = "lab-s-sql01",
            Port = 1541,
            Name = "Локальный кластер",
            LifetimeLimit = 86400,
            KillProblemProcesses = true,
            KillByMemoryWithDump = true,
        }, version);
    });

    private static byte[] SessionBody(RasWriter w, int number, string user)
    {
        w.WriteUuid(Guid.NewGuid());
        w.WriteString("1CV8C");
        w.WriteInt(0); w.WriteInt(0);
        w.WriteLong(100); w.WriteLong(10);
        w.WriteInt(5); w.WriteLong(1);
        w.WriteUuid(Guid.Empty);
        w.WriteLong(0); w.WriteLong(0);
        w.WriteString("");
        w.WriteInt(0);
        w.WriteTime(DateTime.MinValue);
        w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4);
        w.WriteLong(5); w.WriteLong(6);
        w.WriteString("PC-01");
        w.WriteUuid(InfobaseId);
        w.WriteTime(new DateTime(2026, 9, 29, 10, 0, 0));
        w.WriteBool(false);
        w.WriteInt(0); w.WriteInt(0);
        w.WriteSize(1);
        w.WriteString("file://C:/lic"); w.WriteString("Клиентская лицензия"); w.WriteBool(false); w.WriteInt(0);
        w.WriteInt(0); w.WriteInt(0); w.WriteBool(false); w.WriteString(""); w.WriteString(""); w.WriteInt(0);
        w.WriteString("ORG"); w.WriteString("Клиент");
        w.WriteString("ru_RU");
        w.WriteUuid(Guid.Empty);
        w.WriteInt(number);
        w.WriteTime(new DateTime(2026, 9, 29, 9, 0, 0));
        w.WriteString(user);
        for (int i = 0; i < 9; i++) w.WriteLong(i);          // v4
        w.WriteInt(7); w.WriteLong(8); w.WriteInt(9); w.WriteString("Service"); // v5
        w.WriteLong(11); w.WriteLong(12); w.WriteLong(13); // v6
        w.WriteString("sep");                              // v7
        w.WriteString("10.0.0.5");                         // v10
        return [];
    }

    [Fact]
    public async Task GetClusters_ParsesListWithVersionedField()
    {
        await using var server = new FakeRasServer(_ => new FakeReply.Message(RasMessageType.GetClustersResponse, ClustersBody(10)));
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        var clusters = await client.GetClustersAsync();

        var cluster = clusters.Should().ContainSingle().Which;
        cluster.Id.Should().Be(ClusterId);
        cluster.Name.Should().Be("Локальный кластер");
        cluster.Port.Should().Be(1541);
        cluster.KillByMemoryWithDump.Should().BeTrue();
    }

    [Fact]
    public async Task GetClusters_OldServiceVersion_OmitsNewFields()
    {
        await using var server = new FakeRasServer(_ => new FakeReply.Message(RasMessageType.GetClustersResponse, ClustersBody(8)),
            "3.0", "4.0", "5.0", "6.0", "7.0", "8.0");
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        var cluster = (await client.GetClustersAsync()).Single();

        client.EndpointVersion.Should().Be(8);
        cluster.KillProblemProcesses.Should().BeTrue();
        cluster.KillByMemoryWithDump.Should().BeFalse();
    }

    [Fact]
    public async Task GetSessions_AuthenticatesClusterFirstAndParsesAllVersions()
    {
        await using var server = new FakeRasServer(request => request.Type switch
        {
            RasMessageType.AuthenticateClusterRequest => new FakeReply.Void(),
            RasMessageType.GetSessionsRequest => new FakeReply.Message(RasMessageType.GetSessionsResponse, FakeRasServer.Body(w =>
            {
                w.WriteSize(2);
                SessionBody(w, 1, "Иванов");
                SessionBody(w, 2, "Петров");
            })),
            _ => new FakeReply.Error("unexpected"),
        });
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        await client.AuthenticateClusterAsync(ClusterId, new RasCredentials("admin", "secret"));
        var sessions = await client.GetSessionsAsync(ClusterId);

        sessions.Select(s => s.UserName).Should().Equal("Иванов", "Петров");
        var first = sessions[0];
        first.InfobaseId.Should().Be(InfobaseId);
        first.Licenses.Should().ContainSingle().Which.ShortPresentation.Should().Be("Клиент");
        first.CurrentServiceName.Should().Be("Service");
        first.CpuTimeTotal.Should().Be(13);
        first.ClientIpAddress.Should().Be("10.0.0.5");

        server.Requests.Select(r => r.Type).Should().Equal(RasMessageType.AuthenticateClusterRequest, RasMessageType.GetSessionsRequest);
        var auth = new RasReader(server.Requests[0].Body);
        auth.ReadUuid().Should().Be(ClusterId);
        auth.ReadString().Should().Be("admin");
        auth.ReadString().Should().Be("secret");
    }

    [Fact]
    public async Task ClusterCall_WithoutCredentials_UsesImplicitAuthentication()
    {
        await using var server = new FakeRasServer(request => request.Type == RasMessageType.GetLocksRequest
            ? new FakeReply.Message(RasMessageType.GetLocksResponse, FakeRasServer.Body(w => w.WriteSize(0)))
            : new FakeReply.Void());
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        (await client.GetLocksAsync(ClusterId)).Should().BeEmpty();
        (await client.GetLocksAsync(ClusterId)).Should().BeEmpty();

        server.Requests.Select(r => r.Type).Should().Equal(
            RasMessageType.AuthenticateClusterRequest, RasMessageType.GetLocksRequest, RasMessageType.GetLocksRequest);
        var auth = new RasReader(server.Requests[0].Body);
        auth.ReadUuid();
        auth.ReadString().Should().BeEmpty();
    }

    [Fact]
    public async Task Reconnect_RepeatsClusterAndInfobaseAuthentication()
    {
        int infoCalls = 0;
        await using var server = new FakeRasServer(request => request.Type switch
        {
            RasMessageType.GetInfobaseInfoRequest when Interlocked.Increment(ref infoCalls) == 1 => new FakeReply.Drop(),
            RasMessageType.GetInfobaseInfoRequest => new FakeReply.Message(RasMessageType.GetInfobaseInfoResponse,
                FakeRasServer.Body(w => RasSerializer.WriteInfobase(w, new InfobaseInfo { Id = InfobaseId, Name = "upp", SessionsDeny = true }, 10))),
            _ => new FakeReply.Void(),
        });
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        await client.AuthenticateClusterAsync(ClusterId, new RasCredentials("admin", "1"));
        await client.AuthenticateInfobaseAsync(ClusterId, new RasCredentials("ib-admin", "2"));
        var act = () => client.GetInfobaseAsync(ClusterId, InfobaseId);
        await act.Should().ThrowAsync<Exception>();

        var info = await client.GetInfobaseAsync(ClusterId, InfobaseId);

        info.Name.Should().Be("upp");
        info.SessionsDeny.Should().BeTrue();
        server.ConnectionsAccepted.Should().Be(2);
        server.Requests.Select(r => r.Type).Should().Equal(
            RasMessageType.AuthenticateClusterRequest,
            RasMessageType.AddInfobaseAuthenticationRequest,
            RasMessageType.GetInfobaseInfoRequest,
            RasMessageType.AuthenticateClusterRequest,
            RasMessageType.AddInfobaseAuthenticationRequest,
            RasMessageType.GetInfobaseInfoRequest);
        var reauth = new RasReader(server.Requests[3].Body);
        reauth.ReadUuid().Should().Be(ClusterId);
        reauth.ReadString().Should().Be("admin");
        var reauthInfobase = new RasReader(server.Requests[4].Body);
        reauthInfobase.ReadUuid();
        reauthInfobase.ReadString().Should().Be("ib-admin");
    }

    [Fact]
    public async Task Reconnect_ReplaysInfobaseCredentialsWithSameUserAndDifferentPasswords()
    {
        int calls = 0;
        await using var server = new FakeRasServer(request => request.Type == RasMessageType.GetLocksRequest && Interlocked.Increment(ref calls) == 1
            ? new FakeReply.Drop()
            : request.Type == RasMessageType.GetLocksRequest
                ? new FakeReply.Message(RasMessageType.GetLocksResponse, FakeRasServer.Body(w => w.WriteSize(0)))
                : new FakeReply.Void());
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        await client.AuthenticateInfobaseAsync(ClusterId, new RasCredentials("Администратор", "pw-base1"));
        await client.AuthenticateInfobaseAsync(ClusterId, new RasCredentials("Администратор", "pw-base2"));
        var drop = () => client.GetLocksAsync(ClusterId);
        await drop.Should().ThrowAsync<Exception>();
        await client.GetLocksAsync(ClusterId);

        var replayedPasswords = server.Requests
            .Skip(4) // implicit auth, 2x ib auth, dropped GetLocks
            .Where(r => r.Type == RasMessageType.AddInfobaseAuthenticationRequest)
            .Select(r =>
            {
                var reader = new RasReader(r.Body);
                reader.ReadUuid();
                reader.ReadString();
                return reader.ReadString();
            });
        replayedPasswords.Should().BeEquivalentTo(["pw-base1", "pw-base2"]);
    }

    [Fact]
    public async Task ConcurrentFirstCalls_AuthenticateOnceAndBeforeRequests()
    {
        await using var server = new FakeRasServer(request => request.Type == RasMessageType.GetLocksRequest
            ? new FakeReply.Message(RasMessageType.GetLocksResponse, FakeRasServer.Body(w => w.WriteSize(0)))
            : new FakeReply.Void());
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.GetLocksAsync(ClusterId)));

        server.Requests.Count(r => r.Type == RasMessageType.AuthenticateClusterRequest).Should().Be(1);
        server.Requests[0].Type.Should().Be(RasMessageType.AuthenticateClusterRequest);
    }

    [Fact]
    public async Task WrongClusterPassword_IsNotRemembered()
    {
        await using var server = new FakeRasServer(request => request.Type == RasMessageType.AuthenticateClusterRequest
            ? new FakeReply.Error("Администратор кластера не аутентифицирован")
            : new FakeReply.Void());
        await using var client = new RasClient("127.0.0.1", server.Port, FastOptions);

        var act = () => client.AuthenticateClusterAsync(ClusterId, new RasCredentials("admin", "bad"));
        (await act.Should().ThrowAsync<RasServerException>()).Which.IsAuthenticationError.Should().BeTrue();

        var call = () => client.TerminateSessionAsync(ClusterId, Guid.NewGuid(), "bye");
        await call.Should().ThrowAsync<RasServerException>();
        var retry = new RasReader(server.Requests[1].Body);
        retry.ReadUuid();
        retry.ReadString().Should().BeEmpty("после отказа сохранённых учётных данных нет, используется неявная аутентификация");
    }
}
