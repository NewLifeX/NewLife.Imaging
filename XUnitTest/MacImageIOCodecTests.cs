using System;
using System.ComponentModel;
using System.Text;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;

using Xunit;

namespace XUnitTest;

/// <summary>macOS ImageIO 编解码器测试</summary>
/// <remarks>
/// 仓库没有 macOS 构建机，这里只覆盖跨平台确定的行为：格式识别、非 macOS 平台不可用时的错误提示。
/// 真机解码验证待 macOS 环境补充。
/// </remarks>
public class MacImageIOCodecTests
{
    [Fact]
    [DisplayName("识别主容器格式")]
    public void DetectsFormat()
    {
        var codec = new MacImageIOCodec();

        Assert.True(codec.TryDetectFormat(IsoBmff("heic"), out var heic));
        Assert.Equal("HEIC", heic);
        Assert.True(codec.TryDetectFormat(IsoBmff("avif"), out var avif));
        Assert.Equal("AVIF", avif);

        Assert.True(codec.TryDetectFormat(Header(0xFF, 0xD8, 0xFF, 0xE0), out var jpeg));
        Assert.Equal("JPEG", jpeg);
        Assert.True(codec.TryDetectFormat(Header(0x89, (Byte)'P', (Byte)'N', (Byte)'G'), out var png));
        Assert.Equal("PNG", png);

        Assert.False(codec.TryDetectFormat(Header(1, 2, 3, 4), out _));
    }

    [Fact]
    [DisplayName("非 macOS 平台不可用且给出明确错误")]
    public void NotAvailableOffMac()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.True(MacImageIOCodec.IsAvailable);
            return;
        }

        Assert.False(MacImageIOCodec.IsAvailable);

        var ex = Assert.Throws<NotSupportedException>(() => new MacImageIOCodec().Decode(IsoBmff("heic")));
        Assert.Contains("macOS", ex.Message);
    }

    [Fact]
    [DisplayName("非 macOS 平台读取文件头安全返回 false")]
    public void ReadInfoReturnsFalseOffMac()
    {
        if (OperatingSystem.IsMacOS()) return;

        Assert.False(new MacImageIOCodec().TryReadInfo(IsoBmff("heic"), out _));
    }

    private static Byte[] IsoBmff(String brand)
    {
        var data = new Byte[12];
        data[3] = 0x18;
        "ftyp"u8.ToArray().CopyTo(data, 4);
        Encoding.ASCII.GetBytes(brand).CopyTo(data, 8);

        return data;
    }

    private static Byte[] Header(params Byte[] head)
    {
        var data = new Byte[12];
        head.CopyTo(data, 0);

        return data;
    }
}
