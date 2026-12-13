using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Tests.Ras;

public class RasCodecTests
{
    private static byte[] Write(Action<RasWriter> action)
    {
        var writer = new RasWriter();
        action(writer);
        return writer.WrittenSpan.ToArray();
    }

    [Theory]
    [InlineData(0, "00")]
    [InlineData(127, "7F")]
    [InlineData(128, "8001")]
    [InlineData(300, "AC02")]
    public void Size_RoundTrips(int value, string hex)
    {
        var bytes = Write(w => w.WriteSize(value));
        bytes.Should().Equal(Convert.FromHexString(hex));

        var reader = new RasReader(bytes);
        reader.ReadSize().Should().Be(value);
        reader.Remaining.Should().Be(0);
    }

    [Theory]
    [InlineData(0, "00")]
    [InlineData(63, "3F")]
    [InlineData(64, "4001")]
    [InlineData(100, "6401")]
    [InlineData(10000, "509C01")]
    public void Nullable_RoundTrips(int value, string hex)
    {
        var bytes = Write(w => w.WriteNullable(value));
        bytes.Should().Equal(Convert.FromHexString(hex));

        var reader = new RasReader(bytes);
        reader.ReadNullable().Should().Be(value);
        reader.Remaining.Should().Be(0);
    }

    [Fact]
    public void Nullable_NullMarker_ReadsAsNull()
    {
        var reader = new RasReader([0x80]);
        reader.ReadNullable().Should().BeNull();
    }

    [Theory]
    [InlineData("", "00")]
    [InlineData("abc", "03616263")]
    [InlineData("Я", "02D0AF")]
    public void String_RoundTrips(string value, string hex)
    {
        var bytes = Write(w => w.WriteString(value));
        bytes.Should().Equal(Convert.FromHexString(hex));

        new RasReader(bytes).ReadString().Should().Be(value);
    }

    [Fact]
    public void String_NullMarker_ReadsAsEmpty()
    {
        new RasReader([0x80]).ReadString().Should().BeEmpty();
    }

    [Fact]
    public void Uuid_UsesRfcByteOrder()
    {
        var id = Guid.Parse("a2251481-7566-4863-8f5c-c770a78d66fe");
        var bytes = Write(w => w.WriteUuid(id));
        bytes.Should().Equal(Convert.FromHexString("A225148175664863 8F5CC770A78D66FE".Replace(" ", "")));

        new RasReader(bytes).ReadUuid().Should().Be(id);
    }

    [Fact]
    public void Numbers_AreBigEndian()
    {
        var bytes = Write(w =>
        {
            w.WriteShort(256);
            w.WriteInt(475223888);
            w.WriteLong(0x0102030405060708);
            w.WriteBool(true);
            w.WriteByte(0x2A);
        });
        bytes.Should().Equal(Convert.FromHexString("0100" + "1C535750" + "0102030405060708" + "01" + "2A"));

        var reader = new RasReader(bytes);
        reader.ReadShort().Should().Be(256);
        reader.ReadInt().Should().Be(475223888);
        reader.ReadLong().Should().Be(0x0102030405060708);
        reader.ReadBool().Should().BeTrue();
        reader.ReadByte().Should().Be(0x2A);
    }

    [Fact]
    public void Double_RoundTrips()
    {
        var bytes = Write(w => w.WriteDouble(12.5));
        bytes.Should().Equal(Convert.FromHexString("4029000000000000"));
        new RasReader(bytes).ReadDouble().Should().Be(12.5);
    }

    [Fact]
    public void Time_UsesTenthsOfMillisecondSinceYearOne()
    {
        var time = new DateTime(2026, 9, 29, 12, 0, 0);
        var bytes = Write(w => w.WriteTime(time));
        bytes.Should().Equal(Convert.FromHexString("00024567F81CB400"));

        new RasReader(bytes).ReadTime().Should().Be(time);
    }

    [Fact]
    public void Time_Zero_ReadsAsMinValue()
    {
        new RasReader(new byte[8]).ReadTime().Should().Be(DateTime.MinValue);
    }

    [Theory]
    [InlineData("FFFFFFFF0F")] // 2^35-1: не помещается в int
    [InlineData("8080808080")] // продолжение после пятого байта
    public void Size_Overflow_ThrowsProtocolException(string hex)
    {
        var act = () => new RasReader(Convert.FromHexString(hex)).ReadSize();
        act.Should().Throw<RasProtocolException>();
    }

    [Fact]
    public void Size_MaxInt_IsAccepted()
    {
        new RasReader(Convert.FromHexString("FFFFFFFF07")).ReadSize().Should().Be(int.MaxValue);
    }

    [Fact]
    public void ReadList_CountLargerThanPayload_ThrowsInsteadOfAllocating()
    {
        var bytes = Convert.FromHexString("FFFFFFFF07" + "00");
        var act = () =>
        {
            var reader = new RasReader(bytes);
            RasSerializer.ReadList(ref reader, 10, RasSerializer.ReadLock);
        };
        act.Should().Throw<RasProtocolException>();
    }

    [Fact]
    public void Reader_PastEnd_ThrowsProtocolException()
    {
        var act = () => new RasReader([0x01]).ReadInt();
        act.Should().Throw<RasProtocolException>();
    }
}
