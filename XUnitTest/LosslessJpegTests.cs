using System.ComponentModel;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>无损 JPEG（SOF3）测试</summary>
public class LosslessJpegTests
{
    [Fact]
    [DisplayName("无损JPEG_单像素DC预测解码成功")]
    public void DecodesSinglePixel()
    {
        var data = BuildSinglePixelLosslessJpeg();

        var frame = new JpegCodec().Decode(data);

        Assert.Equal(1, frame.Width);
        Assert.Equal(1, frame.Height);
        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(128, frame.Data.Span[0]);
    }

    private static Byte[] BuildSinglePixelLosslessJpeg()
    {
        var data = new List<Byte>
        {
            0xFF, 0xD8,

            0xFF, 0xC3, 0x00, 0x0B,
            8,
            0x00, 0x01,
            0x00, 0x01,
            1,
            1, 0x11, 0,

            0xFF, 0xC4, 0x00, 0x14,
            0x00,
            1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0,

            0xFF, 0xDA, 0x00, 0x08,
            1,
            1, 0x00,
            1, 0, 0,

            0x7F,
            0xFF, 0xD9,
        };

        return data.ToArray();
    }
}
