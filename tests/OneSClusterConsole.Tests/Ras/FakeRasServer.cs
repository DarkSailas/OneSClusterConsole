using System.Net;
using System.Net.Sockets;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Tests.Ras;

/// <summary>Ответ фейкового RAS на сообщение эндпоинта.</summary>
internal abstract record FakeReply
{
    public sealed record Void : FakeReply;

    public sealed record Message(RasMessageType Type, byte[] Body) : FakeReply;

    public sealed record Error(string Text, string Cause = "") : FakeReply;

    /// <summary>Разорвать TCP-соединение вместо ответа.</summary>
    public sealed record Drop : FakeReply;
}

internal sealed record FakeRequest(RasMessageType Type, byte[] Body, int EndpointId);

/// <summary>Минимальный сервер RAS на loopback: рукопожатие + ответы по сценарию.</summary>
internal sealed class FakeRasServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<FakeRequest, FakeReply> _handler;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;

    public FakeRasServer(Func<FakeRequest, FakeReply> handler, params string[] supportedVersions)
    {
        _handler = handler;
        SupportedVersions = supportedVersions.Length > 0 ? supportedVersions : ["10.0"];
        _listener.Start();
        _acceptLoop = AcceptLoopAsync();
    }

    public IReadOnlyList<string> SupportedVersions { get; }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int ConnectionsAccepted;

    public List<FakeRequest> Requests { get; } = [];

    public List<string> OpenedVersions { get; } = [];

    public byte[]? LastNegotiate { get; private set; }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                Interlocked.Increment(ref ConnectionsAccepted);
                _ = HandleAsync(client);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            var token = _cts.Token;
            try
            {
                var negotiate = new byte[8];
                await stream.ReadExactlyAsync(negotiate, token);
                LastNegotiate = negotiate;

                var (connectType, _) = await RasFraming.ReadPacketAsync(stream, token);
                if (connectType != RasPacketType.Connect)
                {
                    return;
                }
                await SendAsync(stream, RasPacketType.ConnectAck, [], token);

                while (!token.IsCancellationRequested)
                {
                    var (type, payload) = await RasFraming.ReadPacketAsync(stream, token);
                    switch (type)
                    {
                        case RasPacketType.EndpointOpen:
                            await HandleOpenAsync(stream, payload, token);
                            break;
                        case RasPacketType.EndpointMessage:
                            if (!await HandleMessageAsync(stream, payload, token))
                            {
                                return;
                            }
                            break;
                        case RasPacketType.EndpointClose:
                        case RasPacketType.Disconnect:
                            return;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or EndOfStreamException or ObjectDisposedException)
            {
            }
        }
    }

    private async Task HandleOpenAsync(NetworkStream stream, byte[] payload, CancellationToken token)
    {
        string version = ReadOpenVersion(payload);
        lock (OpenedVersions)
        {
            OpenedVersions.Add(version);
        }

        var writer = new RasWriter();
        if (SupportedVersions.Contains(version))
        {
            writer.WriteString(RasConnection.ServiceName);
            writer.WriteString(version);
            writer.WriteNullable(1);
            writer.WriteSize(0);
            await SendAsync(stream, RasPacketType.EndpointOpenAck, writer.WrittenSpan.ToArray(), token);
            return;
        }

        writer.WriteString(RasConnection.ServiceName);
        writer.WriteString(version);
        writer.WriteNullable(0);
        writer.WriteString("com._1c.v8.core.ServiceNotSupportedException");
        writer.WriteString("Unsupported version");
        writer.WriteSize(0);
        writer.WriteString(RasConnection.ServiceName);
        writer.WriteString($"Service version is not supported: requested={version}, supported=[{string.Join(", ", SupportedVersions)}]");
        await SendAsync(stream, RasPacketType.EndpointFailure, writer.WrittenSpan.ToArray(), token);
    }

    private static string ReadOpenVersion(byte[] payload)
    {
        var reader = new RasReader(payload);
        reader.ReadString();
        return reader.ReadString();
    }

    private async Task<bool> HandleMessageAsync(NetworkStream stream, byte[] payload, CancellationToken token)
    {
        var request = ParseRequest(payload);
        lock (Requests)
        {
            Requests.Add(request);
        }

        var reply = _handler(request);
        var writer = new RasWriter();
        writer.WriteNullable(request.EndpointId);
        writer.WriteShort(256);
        switch (reply)
        {
            case FakeReply.Drop:
                return false;
            case FakeReply.Void:
                writer.WriteByte((byte)RasEndpointDataType.Void);
                break;
            case FakeReply.Message message:
                writer.WriteByte((byte)RasEndpointDataType.Message);
                writer.WriteByte((byte)message.Type);
                writer.WriteBytes(message.Body);
                break;
            case FakeReply.Error error:
                writer.WriteByte((byte)RasEndpointDataType.Exception);
                writer.WriteString("v8.service.Admin.Cluster");
                writer.WriteString(error.Text);
                writer.WriteString("v8.service.Admin.Cluster");
                writer.WriteString(error.Cause);
                break;
        }
        await SendAsync(stream, RasPacketType.EndpointMessage, writer.WrittenSpan.ToArray(), token);
        return true;
    }

    private static FakeRequest ParseRequest(byte[] payload)
    {
        var reader = new RasReader(payload);
        int endpointId = reader.ReadNullable() ?? 0;
        reader.ReadShort();
        reader.ReadByte();
        var type = (RasMessageType)reader.ReadByte();
        return new FakeRequest(type, reader.RemainingSpan.ToArray(), endpointId);
    }

    private static async Task SendAsync(NetworkStream stream, RasPacketType type, byte[] payload, CancellationToken token)
    {
        await stream.WriteAsync(RasFraming.BuildPacket(type, payload), token);
        await stream.FlushAsync(token);
    }

    public static byte[] Body(Action<RasWriter> write)
    {
        var writer = new RasWriter();
        write(writer);
        return writer.WrittenSpan.ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            await _acceptLoop;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException)
        {
        }
        _cts.Dispose();
    }
}
