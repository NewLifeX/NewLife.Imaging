using System;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using NewLife.Imaging.Codecs.Png;
using Xunit;

namespace XUnitTest;

/// <summary>纯托管 zlib 解压器测试</summary>
public class ZlibInflateTests
{
    private static Byte[] Inflate(Byte[] zlib, Int32 expected)
    {
        var dest = new Byte[expected];
        var written = PngShared.InflateZlib(zlib, dest);

        Assert.Equal(expected, written);
        return dest;
    }

    private static Byte[] Compress(Byte[] data) => PngShared.CompressZlib(data);

    [Fact]
    [DisplayName("InflateZlib_随机数据_与原始数据一致")]
    public void InflateZlib_RandomData_RoundTrips()
    {
        var data = new Byte[100_000];
        new Random(1234).NextBytes(data);

        var restored = Inflate(Compress(data), data.Length);

        Assert.Equal(data, restored);
    }

    [Theory]
    [DisplayName("InflateZlib_典型重复度数据_与原始数据一致")]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(256)]
    [InlineData(4096)]
    [InlineData(65_536)]
    public void InflateZlib_RepetitiveData_RoundTrips(Int32 length)
    {
        var data = new Byte[length];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)('A' + i % 7);

        var restored = Inflate(Compress(data), data.Length);

        Assert.Equal(data, restored);
    }

    [Fact]
    [DisplayName("InflateZlib_长距离匹配_与原始数据一致")]
    public void InflateZlib_LongDistanceMatch_RoundTrips()
    {
        // 前半段随机、后半段引用前半段，覆盖大距离复制分支
        var data = new Byte[200_000];
        new Random(99).NextBytes(data.AsSpan(0, 100_000));
        Array.Copy(data, 0, data, 100_000, 100_000);

        var restored = Inflate(Compress(data), data.Length);

        Assert.Equal(data, restored);
    }

    [Fact]
    [DisplayName("InflateZlib_跨框架压缩结果_可被本实现解压")]
    public void InflateZlib_FrameworkZlib_RoundTrips()
    {
        var data = new Byte[80_000];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)(i * 37 % 251);

        Byte[] compressed;
        using (var output = new MemoryStream())
        {
            output.WriteByte(0x78);
            output.WriteByte(0x9C);
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true)) deflate.Write(data, 0, data.Length);
            var adler = PngShared.Adler32(data);
            output.WriteByte((Byte)(adler >> 24));
            output.WriteByte((Byte)(adler >> 16));
            output.WriteByte((Byte)(adler >> 8));
            output.WriteByte((Byte)adler);
            compressed = output.ToArray();
        }

        var restored = Inflate(compressed, data.Length);

        Assert.Equal(data, restored);
    }

    [Fact]
    [DisplayName("InflateZlib_校验和不匹配_抛出InvalidDataException")]
    public void InflateZlib_BadChecksum_Throws()
    {
        var data = new Byte[1024];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)i;

        var compressed = Compress(data);
        compressed[^1] ^= 0xFF;

        var dest = new Byte[data.Length];
        Assert.Throws<InvalidDataException>(() => PngShared.InflateZlib(compressed, dest));
    }

    [Fact]
    [DisplayName("InflateZlib_数据截断_抛出InvalidDataException")]
    public void InflateZlib_Truncated_Throws()
    {
        var data = new Byte[4096];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)(i % 13);

        var compressed = Compress(data);
        var truncated = compressed.AsSpan(0, compressed.Length / 2).ToArray();
        var dest = new Byte[data.Length];

        Assert.Throws<InvalidDataException>(() => PngShared.InflateZlib(truncated, dest));
    }

    [Fact]
    [DisplayName("InflateZlib_目标缓冲区偏小_只写入缓冲区长度并校验失败")]
    public void InflateZlib_SmallDestination_Throws()
    {
        var data = new Byte[8192];
        for (var i = 0; i < data.Length; i++) data[i] = (Byte)(i * 3);

        var compressed = Compress(data);
        var dest = new Byte[data.Length / 2];

        Assert.Throws<InvalidDataException>(() => PngShared.InflateZlib(compressed, dest));
    }

    [Fact]
    [DisplayName("InflateZlib_非zlib头_抛出InvalidDataException")]
    public void InflateZlib_BadHeader_Throws()
    {
        var payload = new Byte[64];
        payload[0] = 0x00;

        var dest = new Byte[32];
        Assert.Throws<InvalidDataException>(() => PngShared.InflateZlib(payload, dest));
    }
}
