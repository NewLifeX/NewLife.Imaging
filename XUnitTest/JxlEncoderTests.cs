using System.ComponentModel;

using ImageMagick;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>JPEG XL 纯托管编码器测试</summary>
/// <remarks>
/// 本编码器只输出模块化无损码流，验证方式是让系统 libjxl 回读（Magick.NET 内嵌或原生库），
/// 逐像素与源帧比对；16 位精度必须走 <see cref="LibJxlDecoder"/>，Q8 版 Magick 会把精度降到 8 位。
/// </remarks>
public class JxlEncoderTests
{
    #region 码流结构
    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(17, 9)]
    public void EncodeWritesRawCodestream(Int32 width, Int32 height)
    {
        var frame = TestImages.CreateGradient(width, height);
        var data = new JxlEncoder().Encode(frame);

        // 裸码流签名 FF 0A；容器格式才会有 0x00 0x00 0x00 0x0C 'JXL ' 盒
        Assert.Equal(0xFF, data[0]);
        Assert.Equal(0x0A, data[1]);
        Assert.True(data.Length >= 20);
    }
    #endregion

    #region 8 位像素格式
    [Theory]
    [InlineData(PixelFormat.Gray8)]
    [InlineData(PixelFormat.Rgb24)]
    [InlineData(PixelFormat.Bgr24)]
    [InlineData(PixelFormat.Rgba32)]
    [InlineData(PixelFormat.Bgra32)]
    [DisplayName("8 位像素格式编码后可被 libjxl 逐像素还原")]
    public void EncodeRoundTripsThroughLibJxl(PixelFormat format)
    {
        var frame = TestImages.CreateGradient(23, 17, format, 3);
        var data = new JxlEncoder().Encode(frame);

        var decoded = DecodeRgba(data);
        Assert.Equal(23, decoded.Width);
        Assert.Equal(17, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), decoded.Pixels);
    }

    [Fact]
    [DisplayName("Alpha 通道作为附加通道无损保留")]
    public void EncodeKeepsAlphaChannel()
    {
        var frame = ImageFrame.Create(19, 11, PixelFormat.Rgba32);
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++)
            {
                row[x * 4] = (Byte)(x * 13);
                row[x * 4 + 1] = (Byte)(y * 21);
                row[x * 4 + 2] = (Byte)((x + y) * 7);
                row[x * 4 + 3] = (Byte)(x < 10 ? 255 : 96);
            }
        }

        var decoded = DecodeRgba(new JxlEncoder().Encode(frame));

        Assert.Equal(TestImages.ToRgba32(frame), decoded.Pixels);
    }
    #endregion

    #region 边界与分组
    [Fact]
    [DisplayName("单像素图像编码后可无损还原")]
    public void EncodeSinglePixel()
    {
        var frame = ImageFrame.Create(1, 1, PixelFormat.Rgb24);
        var row = frame.GetRowSpan(0);
        row[0] = 12; row[1] = 200; row[2] = 77;

        var decoded = DecodeRgba(new JxlEncoder().Encode(frame));

        Assert.Equal(1, decoded.Width);
        Assert.Equal(1, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), decoded.Pixels);
    }

    [Fact]
    [DisplayName("跨多个组的大图编码后可无损还原")]
    public void EncodeMultipleGroups()
    {
        // 组边长为 256，300×200 会被拆成两个组，覆盖「DC 组 + AC 组」段落排布
        var frame = TestImages.CreateGradient(300, 200, PixelFormat.Rgb24, 7);
        var data = new JxlEncoder().Encode(frame);

        var decoded = DecodeRgba(data);
        Assert.Equal(300, decoded.Width);
        Assert.Equal(200, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), decoded.Pixels);
    }

    [Fact]
    [DisplayName("全零图像编码后仍然合法且可还原")]
    public void EncodeAllZeroImage()
    {
        var frame = ImageFrame.Create(8, 8, PixelFormat.Gray8);

        var decoded = DecodeRgba(new JxlEncoder().Encode(frame));

        Assert.Equal(TestImages.ToRgba32(frame), decoded.Pixels);
    }
    #endregion

    #region 16 位精度
    [Theory]
    [InlineData(PixelFormat.Gray16)]
    [InlineData(PixelFormat.Rgb48)]
    [InlineData(PixelFormat.Rgba64)]
    [DisplayName("16 位像素格式编解码后保持原始精度")]
    public void EncodeKeeps16BitPrecision(PixelFormat format)
    {
        // Q8 版 Magick 会把 16 位降到 8 位，这里必须用原生 libjxl 解码器
        if (!LibJxlDecoder.IsAvailable) return;

        var frame = ImageFrame.Create(31, 13, format);
        var span = frame.GetPixelSpan();
        for (var i = 0; i < span.Length; i++) span[i] = (Byte)((i * 37 + 11) & 0xFF);

        var data = new JxlEncoder().Encode(frame);
        var decoded = new LibJxlDecoder().Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
        Assert.Equal(frame.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }
    #endregion

    #region 注册
    [Fact]
    [DisplayName("编码器注册表按扩展名找到纯托管 JPEG XL 编码器")]
    public void EncoderIsRegisteredForJxl()
    {
        var encoder = new ImageCodecRegistry(registerDefaults: true).FindEncoder("jxl");

        Assert.IsType<JxlEncoder>(encoder);

        using var writer = new CodecBufferWriter();
        encoder.Encode(TestImages.CreateGradient(6, 5), writer);
        Assert.Equal(0xFF, writer.ToArray()[0]);
    }
    #endregion

    #region 参数校验
    [Fact]
    [DisplayName("编码器拒绝空图像帧与空写入器")]
    public void EncodeRejectsInvalidArguments()
    {
        var encoder = new JxlEncoder();
        var frame = TestImages.CreateGradient(4, 4);

        Assert.Throws<ArgumentNullException>(() => encoder.Encode(null));
        Assert.Throws<ArgumentNullException>(() => encoder.Encode(frame, null));
    }

    [Fact]
    [DisplayName("浮点与 CMYK 像素格式暂不支持时明确报错")]
    public void EncodeRejectsUnsupportedPixelFormat()
    {
        var frame = ImageFrame.Create(4, 4, PixelFormat.RgbFloat32);

        var ex = Assert.Throws<NotSupportedException>(() => new JxlEncoder().Encode(frame));
        Assert.Contains("RgbFloat32", ex.Message);
    }
    #endregion

    #region 辅助
    private sealed record DecodedImage(Int32 Width, Int32 Height, Byte[] Pixels);

    private static DecodedImage DecodeRgba(Byte[] data)
    {
        using var image = new MagickImage(data);
        image.Format = MagickFormat.Rgba;

        return new DecodedImage((Int32)image.Width, (Int32)image.Height, image.ToByteArray());
    }
    #endregion
}
