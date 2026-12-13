using System.Buffers.Binary;
using System.Text;

namespace OneSClusterConsole.Ras.Protocol;

/// <summary>Десериализатор примитивов протокола RAS поверх буфера одного пакета.</summary>
public ref struct RasReader
{
    internal const long TimeTicksDivider = 1000;

    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public RasReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public readonly int Remaining => _data.Length - _position;

    public readonly bool IsEnd => _position >= _data.Length;

    public readonly ReadOnlySpan<byte> RemainingSpan => _data[_position..];

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || _position + count > _data.Length)
        {
            throw new RasProtocolException(
                $"Неожиданный конец данных: нужно {count} байт, осталось {_data.Length - _position} (позиция {_position}).");
        }

        var slice = _data.Slice(_position, count);
        _position += count;
        return slice;
    }

    public byte ReadByte() => Take(1)[0];

    public bool ReadBool() => ReadByte() == 1;

    public int ReadShort() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));

    public int ReadInt() => BinaryPrimitives.ReadInt32BigEndian(Take(4));

    public long ReadLong() => BinaryPrimitives.ReadInt64BigEndian(Take(8));

    public double ReadDouble() => BitConverter.Int64BitsToDouble(ReadLong());

    public ReadOnlySpan<byte> ReadBytes(int count) => Take(count);

    public int ReadSize()
    {
        uint result = 0;
        int shift = 0;
        byte current;
        do
        {
            current = ReadByte();
            // Пятый байт может нести только 3 младших бита (31 бит всего) и не может продолжаться.
            if (shift == 28 && (current & 0xF8) != 0)
            {
                throw new RasProtocolException("Значение размера (varint) не помещается в int.");
            }
            result |= (uint)(current & 0x7F) << shift;
            shift += 7;
        }
        while ((current & 0x80) != 0);

        return (int)result;
    }

    /// <summary>Читает "nullable"-число; маркер 0x80 означает null.</summary>
    public int? ReadNullable()
    {
        byte first = ReadByte();
        if ((first & 0x80) != 0)
        {
            if ((first & 0x7F) != 0)
            {
                throw new RasProtocolException($"Ожидался маркер null (0x80), получено 0x{first:X2}.");
            }
            return null;
        }

        int result = first & 0x3F;
        if ((first & 0x40) == 0)
        {
            return result;
        }

        int shift = 6;
        byte current;
        do
        {
            if (shift > 27)
            {
                throw new RasProtocolException("Слишком длинное значение nullable-размера.");
            }
            current = ReadByte();
            result |= (current & 0x7F) << shift;
            shift += 7;
        }
        while ((current & 0x80) != 0);

        return result;
    }

    public string ReadString()
    {
        int? length = ReadNullable();
        if (length is null or 0)
        {
            return string.Empty;
        }
        return Encoding.UTF8.GetString(Take(length.Value));
    }

    public Guid ReadUuid() => new(Take(16), bigEndian: true);

    public DateTime ReadTime()
    {
        long value = ReadLong();
        if (value <= 0 || value > DateTime.MaxValue.Ticks / TimeTicksDivider)
        {
            return DateTime.MinValue;
        }

        return new DateTime(value * TimeTicksDivider);
    }
}
