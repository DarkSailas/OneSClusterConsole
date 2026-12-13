using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Tests.Ras;

public class RasConnectionTests
{
    private static readonly RasConnectionOptions FastOptions = new()
    {
        ConnectTimeout = TimeSpan.FromSeconds(3),
        RequestTimeout = TimeSpan.FromSeconds(3),
    };

    private static FakeReply VersionReply(FakeRequest request) => request.Type == RasMessageType.GetAgentVersionRequest
        ? new FakeReply.Message(RasMessageType.GetAgentVersionResponse, FakeRasServer.Body(w => w.WriteString("8.3.27.1936")))
        : new FakeReply.Void();

    private static async Task<string> ReadVersionAsync(RasConnection connection)
    {
        var response = await connection.InvokeAsync(RasMessageType.GetAgentVersionRequest, null, RasMessageType.GetAgentVersionResponse);
        return new RasReader(response.Body).ReadString();
    }

    [Fact]
    public async Task Handshake_SendsNegotiateAndOpensEndpoint()
    {
        await using var server = new FakeRasServer(VersionReply);
        await using var connection = new RasConnection("127.0.0.1", server.Port, FastOptions);

        (await ReadVersionAsync(connection)).Should().Be("8.3.27.1936");

        server.LastNegotiate.Should().Equal(Convert.FromHexString("1C53575001000100"));
        server.OpenedVersions.Should().Equal("10.0");
        connection.EndpointVersion.Should().Be(10);
        server.Requests.Single().EndpointId.Should().Be(1);
    }

    [Fact]
    public async Task Handshake_FallsBackToHighestSupportedVersion()
    {
        await using var server = new FakeRasServer(VersionReply, "3.0", "4.0", "5.0", "6.0", "7.0", "8.0", "9.0");
        await using var connection = new RasConnection("127.0.0.1", server.Port, FastOptions);

        await ReadVersionAsync(connection);

        server.OpenedVersions.Should().Equal("10.0", "9.0");
        connection.EndpointVersion.Should().Be(9);
    }

    [Fact]
    public async Task ServerException_IsThrownAndConnectionStaysOpen()
    {
        int calls = 0;
        await using var server = new FakeRasServer(request => Interlocked.Increment(ref calls) == 1
            ? new FakeReply.Error("Администратор кластера не аутентифицирован", "Недостаточно прав пользователя")
            : VersionReply(request));
        await using var connection = new RasConnection("127.0.0.1", server.Port, FastOptions);

        var act = () => ReadVersionAsync(connection);
        var error = (await act.Should().ThrowAsync<RasServerException>()).Which;
        error.IsAuthenticationError.Should().BeTrue();
        error.Message.Should().Contain("Недостаточно прав пользователя");

        long generation = connection.Generation;
        (await ReadVersionAsync(connection)).Should().Be("8.3.27.1936");
        connection.Generation.Should().Be(generation);
        server.ConnectionsAccepted.Should().Be(1);
    }

    [Fact]
    public async Task DroppedConnection_ReconnectsOnNextCall()
    {
        int calls = 0;
        await using var server = new FakeRasServer(request => Interlocked.Increment(ref calls) == 1
            ? new FakeReply.Drop()
            : VersionReply(request));
        await using var connection = new RasConnection("127.0.0.1", server.Port, FastOptions);

        var act = () => ReadVersionAsync(connection);
        await act.Should().ThrowAsync<Exception>();
        connection.IsConnected.Should().BeFalse();

        (await ReadVersionAsync(connection)).Should().Be("8.3.27.1936");
        connection.Generation.Should().Be(2);
        server.ConnectionsAccepted.Should().Be(2);
    }

    [Fact]
    public async Task UnexpectedResponseType_ThrowsProtocolException()
    {
        await using var server = new FakeRasServer(_ =>
            new FakeReply.Message(RasMessageType.GetClustersResponse, FakeRasServer.Body(w => w.WriteSize(0))));
        await using var connection = new RasConnection("127.0.0.1", server.Port, FastOptions);

        var act = () => ReadVersionAsync(connection);
        await act.Should().ThrowAsync<RasProtocolException>();
    }

    [Fact]
    public async Task VoidRequest_AcceptsEmptyReply()
    {
        await using var server = new FakeRasServer(_ => new FakeReply.Void());
        await using var connection = new RasConnection("127.0.0.1", server.Port, FastOptions);

        var response = await connection.InvokeAsync(RasMessageType.TerminateSessionRequest, w => w.WriteUuid(Guid.NewGuid()), null);

        response.Body.Should().BeEmpty();
    }

    [Theory]
    [InlineData("requested=10.0, supported=[3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0]", "9.0")]
    [InlineData("supported=[3.0, 4.0]", "4.0")]
    [InlineData("supported=[11.0, 12.0]", null)]
    [InlineData("нет списка", null)]
    public void DetectSupportedVersion_PicksHighestKnown(string text, string? expected)
    {
        RasConnection.DetectSupportedVersion(text).Should().Be(expected);
    }
}
