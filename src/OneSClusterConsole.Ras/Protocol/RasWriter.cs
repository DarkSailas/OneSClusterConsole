using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace OneSClusterConsole.Ras.Protocol;

/// <summary>
/// Сериализатор примитивов протокола RAS: числа big-endian, размеры — 7-битный varint,
/// длины строк — "nullable"-varint (6 бит в первом байте, 0x80 — null).
/// </summary>
public sealed class RasWriter
{
    private readonly ArrayBufferWriter<byte> _buffer;

    public RasWriter(int initialCapacity = 256) => _buffer = new ArrayBufferWriter<byte>(initialCapacity);

    public ReadOnlySpan<byte> WrittenSpan => _buffer.WrittenSpan;

    public ReadOnlyMemory<byte> WrittenMemory => _buffer.WrittenMemory;

    public int Length => _buffer.WrittenCount;

    public void WriteByte(byte value)
    {
        _buffer.GetSpan(1)[0] = value;
        _buffer.Advance(1);
    }

    public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    public void WriteShort(int value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(_buffer.GetSpan(2), (ushort)value);
        _buffer.Advance(2);
    }

    public void WriteInt(int value)
    {
        BinaryPrimitives.WriteInt32BigEndian(_buffer.GetSpan(4), value);
        _buffer.Advance(4);
    }

    public void WriteLong(long value)
    {
        BinaryPrimitives.WriteInt64BigEndian(_buffer.GetSpan(8), value);
        _buffer.Advance(8);
    }

    public void WriteDouble(double value) => WriteLong(BitConverter.DoubleToInt64Bits(value));

    public void WriteBytes(ReadOnlySpan<byte> bytes) => _buffer.Write(bytes);

    public void WriteSize(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        uint rest = (uint)value;
        do
        {
            byte current = (byte)(rest & 0x7F);
            rest >>= 7;
            if (rest != 0)
            {
                current |= 0x80;
            }
            WriteByte(current);
        }
        while (rest != 0);
    }

    public void WriteNullable(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        uint rest = (uint)value >> 6;
        WriteByte((byte)((value & 0x3F) | (rest != 0 ? 0x40 : 0)));
        while (rest != 0)
        {
            byte current = (byte)(rest & 0x7F);
            rest >>= 7;
            if (rest != 0)
            {
                current |= 0x80;
            }
            WriteByte(current);
        }
    }

    public void WriteString(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            WriteByte(0);
            return;
        }

        int byteCount = Encoding.UTF8.GetByteCount(value);
        WriteNullable(byteCount);
        int written = Encoding.UTF8.GetBytes(value, _buffer.GetSpan(byteCount));
        _buffer.Advance(written);
    }

    public void WriteUuid(Guid value)
    {
        value.TryWriteBytes(_buffer.GetSpan(16), bigEndian: true, out _);
        _buffer.Advance(16);
    }

    /// <summary>Время RAS — десятые доли миллисекунды с 01.01.0001 (тики .NET / 1000).</summary>
    public void WriteTime(DateTime value) => WriteLong(value.Ticks / RasReader.TimeTicksDivider);
}
