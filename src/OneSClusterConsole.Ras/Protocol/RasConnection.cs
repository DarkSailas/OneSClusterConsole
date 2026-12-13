using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace OneSClusterConsole.Ras.Protocol;

public sealed class RasConnectionOptions
{
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Версия сервиса, запрашиваемая первой; при отказе берётся максимальная из поддерживаемых сервером.</summary>
    public string PreferredEndpointVersion { get; init; } = RasConnection.KnownEndpointVersions[0];
}

/// <summary>Ответ эндпоинта: тело сообщения и версия сервиса, в которой его нужно разбирать.</summary>
public readonly record struct RasResponse(byte[] Body, int Version);

/// <summary>
/// Одно TCP-соединение с RAS и открытый эндпоинт v8.service.Admin.Cluster.
/// Протокол строго "запрос-ответ", поэтому вызовы сериализуются.
/// После сетевой ошибки соединение закрывается и открывается заново при следующем вызове;
/// <see cref="Generation"/> растёт с каждым подключением; аутентификацию верхний слой восстанавливает в <see cref="OnConnected"/>.
/// </summary>
public sealed partial class RasConnection : IAsyncDisposable
{
    public const string ServiceName = "v8.service.Admin.Cluster";

    /// <summary>Версии сервиса по убыванию.</summary>
    public static readonly IReadOnlyList<string> KnownEndpointVersions =
        ["10.0", "9.0", "8.0", "7.0", "6.0", "5.0", "4.0", "3.0"];

    private readonly Func<CancellationToken, ValueTask<Stream>> _streamFactory;
    private readonly RasConnectionOptions _options;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private Stream? _stream;
    private int _endpointId;
    private int _endpointVersion;
    private long _generation;
    private bool _disposed;

    public RasConnection(string host, int port, RasConnectionOptions? options = null, ILogger? logger = null)
        : this(ct => ConnectTcpAsync(host, port, ct), options, logger)
    {
        Address = $"{host}:{port}";
    }

    internal RasConnection(Func<CancellationToken, ValueTask<Stream>> streamFactory, RasConnectionOptions? options = null, ILogger? logger = null)
    {
        _streamFactory = streamFactory;
        _options = options ?? new RasConnectionOptions();
        _logger = logger ?? NullLogger.Instance;
        Address = "stream";
    }

    public string Address { get; }

    /// <summary>Мажорная версия открытого эндпоинта (0 — ещё не подключались).</summary>
    public int EndpointVersion => Volatile.Read(ref _endpointVersion);

    /// <summary>Номер текущего подключения; меняется после переподключения.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    public bool IsConnected => _stream is not null;

    private static async ValueTask<Stream> ConnectTcpAsync(string host, int port, CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            return new OwnedNetworkStream(client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Гарантирует открытое соединение и возвращает его номер.</summary>
    public async Task<long> EnsureConnectedAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureConnectedLockedAsync(cancellationToken).ConfigureAwait(false);
            return _generation;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Отправляет сообщение эндпоинту. Если <paramref name="expectedResponse"/> задан — ждёт сообщение этого типа,
    /// иначе ожидается пустой (void) ответ.
    /// </summary>
    public async Task<RasResponse> InvokeAsync(
        RasMessageType request,
        Action<RasWriter>? writeBody,
        RasMessageType? expectedResponse,
        CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureConnectedLockedAsync(cancellationToken).ConfigureAwait(false);
            return await ExchangeLockedAsync(request, writeBody, expectedResponse, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Вызывается под блокировкой соединения сразу после (пере)подключения, до любого другого запроса.
    /// Первый аргумент отправляет запрос с пустым ответом в этом же соединении.
    /// Верхний слой восстанавливает здесь аутентификацию, поэтому ни один запрос не уйдёт без неё.
    /// </summary>
    public Func<Func<RasMessageType, Action<RasWriter>, Task>, CancellationToken, Task>? OnConnected { get; set; }

    private async Task<RasResponse> ExchangeLockedAsync(
        RasMessageType request,
        Action<RasWriter>? writeBody,
        RasMessageType? expectedResponse,
        CancellationToken cancellationToken)
    {
        var body = new RasWriter();
        body.WriteNullable(_endpointId);
        body.WriteShort(RasFraming.ProtocolVersion);
        body.WriteByte((byte)RasEndpointDataType.Message);
        body.WriteByte((byte)request);
        writeBody?.Invoke(body);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.RequestTimeout);

        try
        {
            await SendPacketLockedAsync(RasPacketType.EndpointMessage, body.WrittenSpan.ToArray(), timeout.Token).ConfigureAwait(false);
            var (type, payload) = await ReceiveLockedAsync(timeout.Token).ConfigureAwait(false);
            return ParseEndpointReply(request, expectedResponse, type, payload);
        }
        catch (RasServerException)
        {
            throw; // соединение в порядке, сервер просто отказал
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await CloseLockedAsync().ConfigureAwait(false);
            throw new TimeoutException($"RAS {Address} не ответил за {_options.RequestTimeout.TotalSeconds:0} с на {request}.");
        }
        catch
        {
            // Состояние потока неизвестно (обрыв, отмена посреди обмена) — соединение не переиспользуем.
            await CloseLockedAsync().ConfigureAwait(false);
            throw;
        }
    }

    private RasResponse ParseEndpointReply(RasMessageType request, RasMessageType? expectedResponse, RasPacketType type, byte[] payload)
    {
        if (type == RasPacketType.EndpointFailure)
        {
            throw ParseEndpointFailure(payload);
        }
        if (type != RasPacketType.EndpointMessage)
        {
            throw new RasProtocolException($"На {request} ожидался пакет EndpointMessage, получен {type}.");
        }

        var reader = new RasReader(payload);
        reader.ReadNullable(); // endpoint id
        reader.ReadShort();    // format
        var dataType = (RasEndpointDataType)reader.ReadByte();

        switch (dataType)
        {
            case RasEndpointDataType.Void:
                if (expectedResponse is not null)
                {
                    throw new RasProtocolException($"На {request} ожидался ответ {expectedResponse}, получен пустой.");
                }
                return new RasResponse([], _endpointVersion);

            case RasEndpointDataType.Message:
                var messageType = (RasMessageType)reader.ReadByte();
                if (expectedResponse is null)
                {
                    throw new RasProtocolException($"На {request} ожидался пустой ответ, получен {messageType}.");
                }
                if (messageType != expectedResponse)
                {
                    throw new RasProtocolException($"На {request} ожидался ответ {expectedResponse}, получен {messageType}.");
                }
                return new RasResponse(reader.RemainingSpan.ToArray(), _endpointVersion);

            case RasEndpointDataType.Exception:
                throw ParseEndpointException(ref reader);

            default:
                throw new RasProtocolException($"Неизвестный тип данных эндпоинта: {(byte)dataType}.");
        }
    }

    private static RasServerException ParseEndpointException(ref RasReader reader)
    {
        string serviceId = reader.ReadString();
        string message = reader.ReadString();
        string? cause = TryReadCause(ref reader);
        return new RasServerException(string.IsNullOrWhiteSpace(message) ? "Ошибка сервера 1С" : message, serviceId, cause);
    }

    internal static RasServerException ParseEndpointFailure(byte[] payload)
    {
        var reader = new RasReader(payload);
        string serviceId = reader.ReadString();
        reader.ReadString();   // version
        reader.ReadNullable(); // endpoint id
        reader.ReadString();   // class cause
        string message = reader.ReadString();
        string? cause = null;
        if (!reader.IsEnd)
        {
            try
            {
                int traceCount = reader.ReadSize();
                for (int i = 0; i < traceCount; i++)
                {
                    reader.ReadString();
                }
                cause = TryReadCause(ref reader);
            }
            catch (RasProtocolException)
            {
                // Хвост с трассировкой не обязателен для диагностики.
            }
        }
        return new RasServerException(string.IsNullOrWhiteSpace(message) ? "Отказ эндпоинта RAS" : message, serviceId, cause);
    }

    private static string? TryReadCause(ref RasReader reader)
    {
        if (reader.IsEnd)
        {
            return null;
        }
        try
        {
            reader.ReadString(); // service id
            string message = reader.ReadString();
            return string.IsNullOrWhiteSpace(message) ? null : message;
        }
        catch (RasProtocolException)
        {
            return null;
        }
    }

    private async Task EnsureConnectedLockedAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_stream is not null)
        {
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ConnectTimeout + _options.RequestTimeout);

        try
        {
            using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
            {
                connectTimeout.CancelAfter(_options.ConnectTimeout);
                _stream = await _streamFactory(connectTimeout.Token).ConfigureAwait(false);
            }

            await _stream.WriteAsync(RasFraming.BuildNegotiate(), timeout.Token).ConfigureAwait(false);
            await SendPacketLockedAsync(RasPacketType.Connect, [0x00], timeout.Token).ConfigureAwait(false);
            var (ackType, _) = await ReceiveLockedAsync(timeout.Token).ConfigureAwait(false);
            if (ackType != RasPacketType.ConnectAck)
            {
                throw new RasProtocolException($"RAS {Address}: на Connect ожидался ConnectAck, получен {ackType}.");
            }

            await OpenEndpointLockedAsync(timeout.Token).ConfigureAwait(false);
            Interlocked.Increment(ref _generation);

            if (OnConnected is { } onConnected)
            {
                await onConnected(
                    async (type, write) => await ExchangeLockedAsync(type, write, null, timeout.Token).ConfigureAwait(false),
                    timeout.Token).ConfigureAwait(false);
                if (_stream is null)
                {
                    throw new IOException($"RAS {Address}: соединение разорвано при восстановлении аутентификации.");
                }
            }
            _logger.LogDebug("RAS {Address}: соединение открыто, версия сервиса {Version}", Address, _endpointVersion);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await CloseLockedAsync().ConfigureAwait(false);
            throw new TimeoutException($"RAS {Address}: истекло время подключения.");
        }
        catch
        {
            await CloseLockedAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task OpenEndpointLockedAsync(CancellationToken cancellationToken)
    {
        var (type, payload) = await SendEndpointOpenLockedAsync(_options.PreferredEndpointVersion, cancellationToken).ConfigureAwait(false);

        if (type == RasPacketType.EndpointFailure)
        {
            var failure = ParseEndpointFailure(payload);
            string? supported = DetectSupportedVersion(failure.Message);
            if (supported is null || supported == _options.PreferredEndpointVersion)
            {
                throw failure;
            }

            _logger.LogDebug("RAS {Address}: версия {Preferred} не поддерживается, используется {Supported}",
                Address, _options.PreferredEndpointVersion, supported);
            (type, payload) = await SendEndpointOpenLockedAsync(supported, cancellationToken).ConfigureAwait(false);
            if (type == RasPacketType.EndpointFailure)
            {
                throw ParseEndpointFailure(payload);
            }
        }

        if (type != RasPacketType.EndpointOpenAck)
        {
            throw new RasProtocolException($"RAS {Address}: на EndpointOpen ожидался EndpointOpenAck, получен {type}.");
        }

        var reader = new RasReader(payload);
        reader.ReadString(); // service
        string version = reader.ReadString();
        _endpointId = reader.ReadNullable() ?? 0;
        Volatile.Write(ref _endpointVersion, ParseMajorVersion(version));
    }

    private async Task<(RasPacketType, byte[])> SendEndpointOpenLockedAsync(string version, CancellationToken cancellationToken)
    {
        var writer = new RasWriter();
        writer.WriteString(ServiceName);
        writer.WriteString(version);
        writer.WriteSize(0); // params
        await SendPacketLockedAsync(RasPacketType.EndpointOpen, writer.WrittenSpan.ToArray(), cancellationToken).ConfigureAwait(false);
        return await ReceiveLockedAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Выбирает максимальную известную версию из текста отказа вида "... supported=[3.0, 4.0, ...]".</summary>
    internal static string? DetectSupportedVersion(string failureText)
    {
        var match = SupportedVersionsRegex().Match(failureText);
        if (!match.Success)
        {
            return null;
        }

        string supported = match.Groups[1].Value;
        foreach (var version in KnownEndpointVersions)
        {
            if (Regex.IsMatch(supported, $@"(?<![\d.]){Regex.Escape(version)}(?![\d])"))
            {
                return version;
            }
        }
        return null;
    }

    internal static int ParseMajorVersion(string version)
    {
        var major = version.AsSpan();
        int dot = major.IndexOf('.');
        if (dot >= 0)
        {
            major = major[..dot];
        }
        return int.TryParse(major, out int value) ? value : 0;
    }

    [GeneratedRegex(@"supported=\[?(.*?)\]", RegexOptions.Singleline)]
    private static partial Regex SupportedVersionsRegex();

    private async Task SendPacketLockedAsync(RasPacketType type, byte[] payload, CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new InvalidOperationException("Соединение с RAS не открыто.");
        await stream.WriteAsync(RasFraming.BuildPacket(type, payload), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<(RasPacketType Type, byte[] Payload)> ReceiveLockedAsync(CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new InvalidOperationException("Соединение с RAS не открыто.");
        while (true)
        {
            var packet = await RasFraming.ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false);
            switch (packet.Type)
            {
                case RasPacketType.KeepAlive:
                    continue;
                case RasPacketType.Disconnect:
                    throw new IOException($"RAS {Address} закрыл соединение.");
                default:
                    return packet;
            }
        }
    }

    private async Task CloseLockedAsync()
    {
        var stream = _stream;
        _stream = null;
        _endpointId = 0;
        if (stream is not null)
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_stream is not null)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    var close = new RasWriter();
                    close.WriteNullable(_endpointId);
                    await SendPacketLockedAsync(RasPacketType.EndpointClose, close.WrittenSpan.ToArray(), timeout.Token).ConfigureAwait(false);
                    await SendPacketLockedAsync(RasPacketType.Disconnect, [0x00], timeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    // Вежливое закрытие не обязательно: сокет всё равно будет закрыт.
                }
            }
            await CloseLockedAsync().ConfigureAwait(false);
        }
        finally
        {
            // SemaphoreSlim без AvailableWaitHandle не держит неуправляемых ресурсов;
            // не освобождаем его, чтобы ожидающие вызовы получили ObjectDisposedException от соединения, а не зависли.
            _lock.Release();
        }
    }

    /// <summary>NetworkStream, который закрывает и свой TcpClient.</summary>
    private sealed class OwnedNetworkStream(TcpClient client) : NetworkStream(client.Client, ownsSocket: true)
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                client.Dispose();
            }
        }
    }
}
