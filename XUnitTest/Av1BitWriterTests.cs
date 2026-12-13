using System.ComponentModel;
using NewLife.Imaging.Codecs.Avif;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 位写出器与读取器的往返测试</summary>
public class Av1BitWriterTests
{
    [Theory]
    [DisplayName("定长位写出后可原样读回")]
    [InlineData(0u, 1)]
    [InlineData(1u, 1)]
    [InlineData(0x2Au, 6)]
    [InlineData(0xFFFFu, 16)]
    [InlineData(0xDEADBEEFu, 32)]
    public void WritesBitsRoundTrip(UInt32 value, Int32 count)
    {
        var writer = new Av1BitWriter();
        writer.WriteBits(value, count);
        var data = writer.ToArray();

        var reader = new Av1BitReader(data, 0, data.Length);

        Assert.Equal(value, reader.ReadBits(count));
    }

    [Theory]
    [DisplayName("uvlc 写出后可原样读回")]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(7u)]
    [InlineData(63u)]
    [InlineData(1000u)]
    public void WritesUvlcRoundTrip(UInt32 value)
    {
        var writer = new Av1BitWriter();
        writer.WriteUvlc(value);
        var data = writer.ToArray();

        var reader = new Av1BitReader(data, 0, data.Length);

        Assert.Equal(value, reader.ReadUvlc());
    }

    [Theory]
    [DisplayName("leb128 写出后可原样读回")]
    [InlineData(0u)]
    [InlineData(127u)]
    [InlineData(128u)]
    [InlineData(300u)]
    [InlineData(16383u)]
    public void WritesLeb128RoundTrip(UInt32 value)
    {
        var writer = new Av1BitWriter();
        writer.WriteLeb128(value);
        var data = writer.ToArray();

        var position = 0;
        Assert.Equal((Int32)value, Av1BitReader.ReadLeb128(data, ref position));
        Assert.Equal(data.Length, position);
    }

    [Fact]
    [DisplayName("混合位序列写出后可原样读回")]
    public void WritesMixedBitsRoundTrip()
    {
        var writer = new Av1BitWriter();
        writer.WriteBit(true);
        writer.WriteBits(0b101u, 3);
        writer.WriteUvlc(5);
        writer.WriteBits(0xFFu, 8);
        var data = writer.ToArray();

        var reader = new Av1BitReader(data, 0, data.Length);

        Assert.True(reader.ReadBit());
        Assert.Equal(0b101u, reader.ReadBits(3));
        Assert.Equal(5u, reader.ReadUvlc());
        Assert.Equal(0xFFu, reader.ReadBits(8));
    }

    [Fact]
    [DisplayName("字节对齐丢弃不足一字节的零位")]
    public void ByteAlignPadsWithZeros()
    {
        var writer = new Av1BitWriter();
        writer.WriteBits(0b11u, 2);
        writer.ByteAlign();

        Assert.Equal(8, writer.Position);
        Assert.Single(writer.ToArray());
    }

    [Fact]
    [DisplayName("非字节对齐时拒绝写出 leb128")]
    public void Leb128RequiresByteAlignment()
    {
        var writer = new Av1BitWriter();
        writer.WriteBit(true);

        Assert.Throws<InvalidOperationException>(() => writer.WriteLeb128(1));
    }
}
