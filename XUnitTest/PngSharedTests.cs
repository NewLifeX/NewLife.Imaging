using System.ComponentModel;
using System.Text;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Png;
using Xunit;

namespace XUnitTest;

/// <summary>PNG 校验算法与块写入单元测试</summary>
public class PngSharedTests
{
    [Fact]
    [DisplayName("Adler32 对标准样例返回已知值")]
    public void Adler32KnownValue()
    {
        Assert.Equal(0x11E60398u, PngShared.Adler32(Encoding.ASCII.GetBytes("Wikipedia")));
    }

    [Fact]
    [DisplayName("Adler32 分段累加与一次性计算结果一致")]
    public void Adler32IncrementalMatchesOneShot()
    {
        var data = CreateBytes(1000);
        var expected = PngShared.Adler32(data);

        foreach (var split in new[] { 0, 1, 17, 500, 999, 1000 })
        {
            var prefix = PngShared.Adler32Update(1, data.AsSpan(0, split));
            var actual = PngShared.Adler32Update(prefix, data.AsSpan(split));

            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [DisplayName("CRC32 与逐位参考实现一致")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(1000)]
    public void Crc32MatchesReference(Int32 length)
    {
        var data = CreateBytes(length);
        var type = Encoding.ASCII.GetBytes("IDAT");

        Assert.Equal(ReferenceCrc32(type, data), PngShared.Crc32(type, data));
    }

    [Fact]
    [DisplayName("WriteChunk 写入长度、类型、数据与 CRC")]
    public void WriteChunkLaysOutHeaderAndCrc()
    {
        var payload = CreateBytes(23);
        var type = Encoding.ASCII.GetBytes("tEXt");
        using var writer = new CodecBufferWriter();

        PngShared.WriteChunk(writer, type, payload);

        var bytes = writer.ToArray();
        Assert.Equal(4 + 4 + payload.Length + 4, bytes.Length);
        Assert.Equal((UInt32)payload.Length, ReadBE32(bytes, 0));
        Assert.Equal(type, bytes[4..8]);
        Assert.Equal(payload, bytes[8..(8 + payload.Length)]);
        Assert.Equal(ReferenceCrc32(type, payload), ReadBE32(bytes, 8 + payload.Length));
    }

    [Fact]
    [DisplayName("WriteChunk 支持空数据块")]
    public void WriteChunkSupportsEmptyPayload()
    {
        var type = Encoding.ASCII.GetBytes("IEND");
        using var writer = new CodecBufferWriter();

        PngShared.WriteChunk(writer, type, ReadOnlySpan<Byte>.Empty);

        var bytes = writer.ToArray();
        Assert.Equal(12, bytes.Length);
        Assert.Equal(0u, ReadBE32(bytes, 0));
        Assert.Equal(type, bytes[4..8]);
        Assert.Equal(ReferenceCrc32(type, ReadOnlySpan<Byte>.Empty), ReadBE32(bytes, 8));
    }

    [Fact]
    [DisplayName("zlib 压缩与解压往返一致且校验异常数据")]
    public void CompressAndDecompressRoundTrip()
    {
        var data = new Byte[5000];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)(i % 17);

        var compressed = PngShared.CompressZlib(data);

        Assert.True(compressed.Length < data.Length);
        Assert.Equal(0x78, compressed[0]);
        Assert.Equal(0x9C, compressed[1]);
        Assert.Equal(data, PngShared.DecompressZlib(compressed, data.Length));
        Assert.Throws<InvalidDataException>(() => PngShared.DecompressZlib(compressed.AsSpan(0, compressed.Length - 1), data.Length));
        Assert.Throws<InvalidDataException>(() => PngShared.DecompressZlib(compressed.AsSpan(0, 3), data.Length));
    }

    private static Byte[] CreateBytes(Int32 length)
    {
        var data = new Byte[length];
        var seed = 20241128u;
        for (var i = 0; i < length; i++)
        {
            seed = seed * 1664525 + 1013904223;
            data[i] = (Byte)(seed >> 24);
        }

        return data;
    }

    private static UInt32 ReadBE32(ReadOnlySpan<Byte> data, Int32 offset) =>
        (UInt32)(data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3]);

    /// <summary>逐位计算的 CRC32，作为 slicing-by-8 的参考实现</summary>
    private static UInt32 ReferenceCrc32(ReadOnlySpan<Byte> type, ReadOnlySpan<Byte> data)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < type.Length; i++) crc = Update(crc, type[i]);
        for (var i = 0; i < data.Length; i++) crc = Update(crc, data[i]);

        return ~crc;
    }

    private static UInt32 Update(UInt32 crc, Byte value)
    {
        crc ^= value;
        for (var i = 0; i < 8; i++)
        {
            crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }

        return crc;
    }
}
