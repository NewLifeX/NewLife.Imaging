using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Jxl;
using System.ComponentModel;
using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>JPEG XL 纯托管解码器与 libjxl 的交叉兼容测试</summary>
/// <remarks>
/// 样本由 libjxl（cjxl，经 pillow-jxl 生成）以无损模式编码，覆盖 LZ77、加权预测器、调色板、
/// RCT、Squeeze、多组图像与局部 MA 树、前缀码树，以及 8/16 位灰度/RGB/RGBA/灰度 + Alpha。
/// 同名的 PNG 为原始像素，用作逐样本对照；直接调用 <see cref="JxlDecoderCore"/> 以避开系统库回退。
/// </remarks>
public class JxlCrossCompatibilityTests
{
    [Theory]
    [InlineData("libjxl-lossless-gray.jxl", PixelFormat.Gray8)]
    [InlineData("libjxl-lossless-gray16.jxl", PixelFormat.Gray16)]
    [InlineData("libjxl-lossless-rgb.jxl", PixelFormat.Rgb24)]
    [InlineData("libjxl-lossless-rgba.jxl", PixelFormat.Rgba32)]
    [InlineData("libjxl-lossless-palette.jxl", PixelFormat.Rgb24)]
    [InlineData("libjxl-lossless-palette-rct.jxl", PixelFormat.Rgb24)]
    [InlineData("libjxl-lossless-prefix-code.jxl", PixelFormat.Rgb24)]
    [InlineData("libjxl-lossless-groups.jxl", PixelFormat.Rgb24)]
    [InlineData("libjxl-lossless-local-tree.jxl", PixelFormat.Rgb24)]
    [InlineData("libjxl-lossless-squeeze.jxl", PixelFormat.Rgb24)]
    [InlineData("libjxl-lossless-alpha.jxl", PixelFormat.Rgba32)]
    [InlineData("libjxl-lossless-gray-alpha.jxl", PixelFormat.Rgba32)]
    [DisplayName("纯托管解码器可逐像素还原 libjxl 无损样本")]
    public void DecodesLibJxlLosslessSamples(String name, PixelFormat format)
    {
        var decoded = JxlDecoderCore.Decode(ReadFile(name));
        var expected = DecodeSource(Path.ChangeExtension(name, ".png"), format);

        Assert.Equal(expected.Width, decoded.Width);
        Assert.Equal(expected.Height, decoded.Height);
        Assert.Equal(expected.Format, decoded.Format);
        Assert.Equal(expected.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("JXL 容器（jxlc 盒）中的模块化码流同样可解码")]
    public void DecodesContainerWrappedStream()
    {
        var decoded = JxlDecoderCore.Decode(ReadFile("libjxl-container.jxl"));

        Assert.Equal(32, decoded.Width);
        Assert.Equal(24, decoded.Height);
        Assert.Equal(PixelFormat.Rgb24, decoded.Format);

        var raw = JxlDecoderCore.Decode(ReadFile("libjxl-lossless-rgb.jxl"));
        Assert.Equal(raw.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("纯托管编码器输出的 JPEG XL 可被纯托管解码器逐像素还原")]
    public void EncodedStreamRoundTrips()
    {
        var frame = TestImages.CreateGradient(37, 23, PixelFormat.Rgba32);
        var span = frame.GetPixelSpan();
        for (var i = 3; i < span.Length; i += 4) span[i] = (Byte)(i / 4 % 251);

        var data = new JxlEncoder().Encode(frame);
        var decoded = JxlDecoderCore.Decode(data);

        Assert.Equal(frame.Width, decoded.Width);
        Assert.Equal(frame.Height, decoded.Height);
        Assert.Equal(frame.Format, decoded.Format);
        Assert.Equal(frame.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }

    private static ImageFrame DecodeSource(String name, PixelFormat format) =>
        new PngCodec().Decode(ReadFile(name), new ImageDecodeOptions { Format = format });

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
}
