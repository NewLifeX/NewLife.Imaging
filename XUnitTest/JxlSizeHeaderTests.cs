using System.ComponentModel;

using NewLife.Imaging.Codecs.Jxl;

using Xunit;

namespace XUnitTest;

/// <summary>JPEG XL 码流基础头测试</summary>
/// <remarks>
/// 参考字节由 libjxl（经 Magick.NET 写出）生成，按 libjxl <c>SizeHeader::VisitFields</c>
/// 的 LSB-first 布局逐位比对，保证写出端与参考实现完全一致。
/// </remarks>
public class JxlSizeHeaderTests
{
    // 每个样本：参考文件前 4 字节、期望宽高、尺寸头位数
    public static readonly (Byte[] Head, Int32 Width, Int32 Height, Int32 Bits)[] Samples =
    [
        ([0xFF, 0x0A, 0x00, 0x90], 1, 1, 15),
        ([0xFF, 0x0A, 0x41, 0x06], 8, 8, 9),
        ([0xFF, 0x0A, 0x43, 0x06], 16, 16, 9),
        ([0xFF, 0x0A, 0xC5, 0x06], 32, 24, 9),
        ([0xFF, 0x0A, 0x18, 0x93], 100, 100, 15),
        ([0xFF, 0x0A, 0x7F, 0x06], 256, 256, 9),
        ([0xFF, 0x0A, 0x31, 0x07], 300, 200, 9),
        ([0xFF, 0x0A, 0x20, 0xC0], 7, 5, 15),
    ];

    [Theory]
    [MemberData(nameof(GetSamples))]
    [DisplayName("解析 libjxl 尺寸头得到正确宽高")]
    public void ParsesReferenceSizeHeader(Byte[] head, Int32 width, Int32 height) 
    {
        Assert.True(JxlSizeHeader.CanDecode(head));

        var reader = new JxlBitReader(head, 16);
        Assert.True(JxlSizeHeader.TryRead(reader, out var x, out var y));
        Assert.Equal(width, x);
        Assert.Equal(height, y);
    }

    [Theory]
    [MemberData(nameof(GetSamples))]
    [DisplayName("写出的尺寸头与 libjxl 逐位一致")]
    public void WritesSameBitsAsReference(Byte[] head, Int32 width, Int32 height) =>
        AssertSameBits(head, width, height);

    [Theory]
    [MemberData(nameof(GetSamples))]
    [DisplayName("尺寸头位数与 libjxl 一致")]
    public void UsesSameBitCount(Byte[] head, Int32 width, Int32 height)
    {
        var expected = Samples.First(e => e.Width == width && e.Height == height).Bits;
        var writer = new JxlBitWriter();
        JxlSizeHeader.Write(writer, width, height);
        Assert.Equal(expected, writer.BitCount);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(9, 7)]
    [InlineData(255, 257)]
    [InlineData(1024, 768)]
    [InlineData(4096, 2160)]
    [InlineData(65535, 1)]
    public void RoundTrips(Int32 width, Int32 height)
    {
        var writer = new JxlBitWriter();
        JxlSizeHeader.Write(writer, width, height);

        var reader = new JxlBitReader(writer.ToArray());
        Assert.True(JxlSizeHeader.TryRead(reader, out var x, out var y));
        Assert.Equal(width, x);
        Assert.Equal(height, y);
        Assert.Equal(writer.BitCount, reader.Position);
    }

    [Fact]
    [DisplayName("畸形或截断的尺寸头不抛异常")]
    public void TruncatedDataIsSafe()
    {
        Assert.False(JxlSizeHeader.CanDecode([0xFF]));
        Assert.False(JxlSizeHeader.CanDecode([0x00, 0x00, 0x00, 0x0C, 0x4A]));

        var reader = new JxlBitReader([0x00, 0x00]);
        JxlSizeHeader.TryRead(reader, out var x, out var y);
        Assert.True(x >= 0 && y >= 0);
    }

    [Fact]
    [DisplayName("识别裸码流与容器两种码流形态")]
    public void DetectsCodestreamAndContainer()
    {
        Assert.True(JxlSizeHeader.CanDecode([0xFF, 0x0A]));
        Assert.True(JxlSizeHeader.CanDecode(
        [
            0x00, 0x00, 0x00, 0x0C, (Byte)'J', (Byte)'X', (Byte)'L', 0x20,
            0x0D, 0x0A, 0x87, 0x0A, 0xFF, 0x0A,
        ]));
        Assert.False(JxlSizeHeader.CanDecode(
        [
            0x00, 0x00, 0x00, 0x0C, (Byte)'J', (Byte)'X', (Byte)'L', 0x20,
            0x0D, 0x0A, 0x87, 0x0A, 0x00, 0x00,
        ]));
    }

    public static TheoryData<Byte[], Int32, Int32> GetSamples()
    {
        var data = new TheoryData<Byte[], Int32, Int32>();
        foreach (var (head, width, height, _) in Samples) data.Add(head, width, height);

        return data;
    }

    private static void AssertSameBits(Byte[] head, Int32 width, Int32 height)
    {
        var writer = new JxlBitWriter();
        JxlSizeHeader.Write(writer, width, height);
        var actual = writer.ToArray();
        var count = writer.BitCount;

        for (var i = 0; i < count; i++)
        {
            var expected = BitAt(head, 16 + i);
            var value = BitAt(actual, i);
            Assert.True(expected == value, $"第 {i} 位不一致：libjxl={expected}，本实现={value}（{width}x{height}）");
        }
    }

    private static Int32 BitAt(Byte[] data, Int32 bit)
    {
        var index = bit >> 3;

        return index < data.Length ? (data[index] >> (bit & 7)) & 1 : 0;
    }
}
