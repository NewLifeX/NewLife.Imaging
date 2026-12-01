using System.ComponentModel;

using NewLife.Imaging.Codecs.Jxl;

using Xunit;

namespace XUnitTest;

/// <summary>JPEG XL 图像元数据基础字段测试</summary>
/// <remarks>
/// 样本由 libjxl（经 Magick.NET）写出：8 位灰度、无附加通道。
/// 除字段断言外，还按读出的字段重新写出并逐位比对，保证字段顺序与位宽与参考实现一致。
/// </remarks>
public class JxlImageMetadataTests
{
    // 8×8 灰度，量化质量 100，元数据显式写出
    private static readonly Byte[] Explicit = [0xFF, 0x0A, 0x41, 0x40, 0x24, 0x08, 0x00, 0x01, 0x00, 0x3C, 0x00, 0x4B, 0x18, 0x8B, 0x15, 0x80, 0x5D, 0xD6, 0xFF, 0x00, 0x28, 0x52, 0x9E, 0x9A, 0x00, 0x00];

    // 8×8 灰度，元数据整段默认
    private static readonly Byte[] DefaultMetadata = [0xFF, 0x0A, 0x41, 0x06, 0x00, 0x13, 0x88, 0x02, 0x00, 0x58, 0x00, 0xB5, 0x9F, 0xE0, 0x25, 0x8C, 0xCD, 0xF6, 0xC2, 0x20, 0x21, 0xE1, 0xAC, 0x61];

    [Fact]
    [DisplayName("解析显式元数据得到 8 位灰度基础信息")]
    public void ParsesExplicitMetadata()
    {
        Assert.True(JxlImageMetadata.TryRead(Explicit, out var metadata));
        Assert.Equal(8, metadata.Width);
        Assert.Equal(8, metadata.Height);
        Assert.False(metadata.AllDefault);
        Assert.False(metadata.FloatingPoint);
        Assert.Equal(8, metadata.BitsPerSample);
        Assert.Equal(0, metadata.ExponentBitsPerSample);
        Assert.True(metadata.Modular16BitSufficient);
        Assert.Equal(1, metadata.Orientation);
        Assert.False(metadata.HavePreview);
        Assert.False(metadata.HaveAnimation);
        Assert.False(metadata.HaveIntrinsicSize);
        Assert.Equal(0, metadata.NumExtraChannels);

        // Magick 的 JXL 写出端把灰度图按默认（sRGB）色彩编码落盘
        Assert.True(metadata.ColorEncoding.AllDefault);
    }

    [Fact]
    [DisplayName("元数据整段默认时取出默认基础值")]
    public void ParsesDefaultMetadata()
    {
        Assert.True(JxlImageMetadata.TryRead(DefaultMetadata, out var metadata));
        Assert.Equal(8, metadata.Width);
        Assert.Equal(8, metadata.Height);
        Assert.True(metadata.AllDefault);
        Assert.Equal(8, metadata.BitsPerSample);
        Assert.Equal(1, metadata.Orientation);
        Assert.Equal(0, metadata.NumExtraChannels);
    }

    [Fact]
    [DisplayName("显式元数据的字段重新写出后与 libjxl 逐位一致")]
    public void ReEmitsExplicitMetadata()
    {
        Assert.True(JxlImageMetadata.TryRead(Explicit, out var metadata));

        var writer = new JxlBitWriter();
        JxlSizeHeader.Write(writer, metadata.Width, metadata.Height);
        JxlImageMetadata.Write(writer, metadata);

        for (var i = 0; i < writer.BitCount; i++)
        {
            var expected = BitAt(Explicit, 16 + i);
            var actual = BitAt(writer.ToArray(), i);
            Assert.True(expected == actual, $"第 {i} 位不一致：libjxl={expected}，本实现={actual}");
        }
    }

    [Fact]
    [DisplayName("非 JPEG XL 数据不误判")]
    public void RejectsOtherData()
    {
        Assert.False(JxlImageMetadata.TryRead([0x89, 0x50, 0x4E, 0x47], out _));
        Assert.False(JxlImageMetadata.TryRead([0xFF, 0x0A], out _));
    }

    private static Int32 BitAt(Byte[] data, Int32 bit)
    {
        var index = bit >> 3;

        return index < data.Length ? (data[index] >> (bit & 7)) & 1 : 0;
    }
}
