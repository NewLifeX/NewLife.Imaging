using System;
using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>BMP 32 位带 Alpha 编码测试</summary>
public class BmpAlphaTests
{
    [Fact]
    [DisplayName("Encode_保留Alpha_输出32位且可回读")]
    public void Encode_KeepAlpha_RoundTrips()
    {
        var source = TestImages.CreateSolid(6, 4, PixelFormat.Rgba32, 200, 100, 50, 128);
        var pixels = source.GetPixelSpan();
        // 右上角设为全透明，验证 Alpha 真的落盘
        pixels[5 * 4 + 3] = 0;

        var codec = new BmpCodec();
        var data = codec.Encode(source, true);

        Assert.Equal((Byte)'B', data[0]);
        Assert.Equal((Byte)'M', data[1]);
        Assert.Equal(32, data[28]);
        Assert.Equal(40, data[14]);

        var decoded = codec.Decode(data);
        Assert.Equal(PixelFormat.Rgba32, decoded.Format);
        var result = decoded.GetPixelSpan();
        Assert.Equal(200, result[0]);
        Assert.Equal(100, result[1]);
        Assert.Equal(50, result[2]);
        Assert.Equal(128, result[3]);
        Assert.Equal(0, result[5 * 4 + 3]);
    }

    [Fact]
    [DisplayName("Encode_默认24位_无Alpha通道")]
    public void Encode_Default_Is24Bit()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Rgba32, 10, 20, 30, 128);

        var data = new BmpCodec().Encode(source);

        Assert.Equal(24, data[28]);
    }

    [Fact]
    [DisplayName("Encode_32位_行按4字节对齐且文件头长度正确")]
    public void Encode_KeepAlpha_HeaderSizes()
    {
        var source = TestImages.CreateSolid(3, 2, PixelFormat.Rgba32, 1, 2, 3, 4);

        var data = new BmpCodec().Encode(source, true);

        var rowSize = 3 * 4;
        var expected = 54 + rowSize * 2;
        Assert.Equal(expected, data.Length);
        // 文件大小字段
        var fileSize = data[2] | data[3] << 8 | data[4] << 16 | data[5] << 24;
        Assert.Equal(expected, fileSize);
        // 像素数据大小字段
        var pixelSize = data[34] | data[35] << 8 | data[36] << 16 | data[37] << 24;
        Assert.Equal(rowSize * 2, pixelSize);
    }

    [Fact]
    [DisplayName("Encode_灰度图像保留Alpha_解码为RGBA")]
    public void Encode_GrayWithAlpha_KeepAlpha()
    {
        var source = TestImages.CreateSolid(4, 4, PixelFormat.Gray8, 77, 77, 77);

        var data = new BmpCodec().Encode(source, true);
        var decoded = new BmpCodec().Decode(data);

        var pixels = decoded.GetPixelSpan();
        Assert.Equal(77, pixels[0]);
        Assert.Equal(77, pixels[1]);
        Assert.Equal(77, pixels[2]);
        Assert.Equal(255, pixels[3]);
    }
}
