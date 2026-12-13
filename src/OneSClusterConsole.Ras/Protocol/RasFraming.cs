namespace OneSClusterConsole.Ras.Protocol;

/// <summary>Кадрирование пакетов RAS: [тип:byte][размер:varint][данные].</summary>
internal static class RasFraming
{
    /// <summary>Сигнатура рукопожатия (отправляется без кадра).</summary>
    public const int NegotiateMagic = 475223888;

    /// <summary>Версия протокола и формата сериализации (codec256).</summary>
    public const int ProtocolVersion = 256;

    /// <summary>Защита от мусора в потоке: RAS не присылает пакеты такого размера.</summary>
    public const int MaxPacketSize = 64 * 1024 * 1024;

    public static byte[] BuildNegotiate()
    {
        var writer = new RasWriter(8);
        writer.WriteInt(NegotiateMagic);
        writer.WriteShort(ProtocolVersion);
        writer.WriteShort(ProtocolVersion);
        return writer.WrittenSpan.ToArray();
    }

    public static byte[] BuildPacket(RasPacketType type, ReadOnlySpan<byte> payload)
    {
        var writer = new RasWriter(payload.Length + 6);
        writer.WriteByte((byte)type);
        writer.WriteSize(payload.Length);
        writer.WriteBytes(payload);
        return writer.WrittenSpan.ToArray();
    }

    public static async ValueTask<(RasPacketType Type, byte[] Payload)> ReadPacketAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[1];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var type = (RasPacketType)header[0];

        int size = 0;
        int shift = 0;
        while (true)
        {
            await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            size |= (header[0] & 0x7F) << shift;
            if ((header[0] & 0x80) == 0)
            {
                break;
            }
            shift += 7;
            if (shift > 28)
            {
                throw new RasProtocolException("Некорректный размер пакета RAS.");
            }
        }

        if (size < 0 || size > MaxPacketSize)
        {
            throw new RasProtocolException($"Недопустимый размер пакета RAS: {size} байт.");
        }

        var payload = size == 0 ? [] : new byte[size];
        if (size > 0)
        {
            await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        }
        return (type, payload);
    }
}
