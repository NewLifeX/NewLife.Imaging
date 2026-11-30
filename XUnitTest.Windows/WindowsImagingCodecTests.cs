using System;
using System.ComponentModel;
using System.IO;
using System.Linq;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>内置 Windows 系统图像管线（WIC）编解码器测试</summary>
/// <remarks>
/// 覆盖主包里的 <see cref="WindowsImagingCodec"/>：按格式实例化、魔术字节识别、编解码往返与注册表优先级。
/// HEIC/AVIF 依赖系统安装 HEIF/AV1 图像扩展，缺失时相关用例提前返回。
/// </remarks>
public class WindowsImagingCodecTests
{
    [Fact]
    [DisplayName("按格式创建编解码器并给出扩展名与能力")]
    public void CreatesPerFormatCodecs()
    {
        Assert.True(WindowsImagingCodec.IsSupported);

        foreach (var name in new[] { "jpeg", "png", "bmp", "gif", "tiff" })
        {
            var codec = WindowsImagingCodec.Create(name);
            Assert.NotNull(codec);
            Assert.True(codec.Capabilities.HasFlag(ImageCodecCapabilities.Decode));
            Assert.True(codec.Capabilities.HasFlag(ImageCodecCapabilities.Encode));
            Assert.True(codec.Capabilities.HasFlag(ImageCodecCapabilities.Info));
        }

        Assert.Contains(".jpg", WindowsImagingCodec.Create("jpg").Extensions);
        Assert.Contains(".tif", WindowsImagingCodec.Create("tif").Extensions);
        Assert.Equal(".heic", WindowsImagingCodec.Create("heic").Extensions[0]);

        // AVIF/ICO 系统只提供解码能力
        var avif = WindowsImagingCodec.Create("avif");
        Assert.NotNull(avif);
        Assert.False(avif.Capabilities.HasFlag(ImageCodecCapabilities.Encode));

        var ico = WindowsImagingCodec.Create("ico");
        Assert.NotNull(ico);
        Assert.False(ico.Capabilities.HasFlag(ImageCodecCapabilities.Encode));

        Assert.Null(WindowsImagingCodec.Create("unknown"));
    }

    [Fact]
    [DisplayName("按魔术字节识别格式")]
    public void DetectsMagicBytes()
    {
        Assert.True(WindowsImagingCodec.Create("png").TryDetectFormat([0x89, (Byte)'P', (Byte)'N', (Byte)'G'], out var png));
        Assert.Equal("PNG", png);

        Assert.True(WindowsImagingCodec.Create("jpeg").TryDetectFormat([0xFF, 0xD8, 0xFF, 0xE0], out var jpeg));
        Assert.Equal("JPEG", jpeg);

        Assert.True(WindowsImagingCodec.Create("gif").TryDetectFormat([(Byte)'G', (Byte)'I', (Byte)'F', (Byte)'8'], out _));
        Assert.True(WindowsImagingCodec.Create("bmp").TryDetectFormat([(Byte)'B', (Byte)'M', 0, 0], out _));
        Assert.True(WindowsImagingCodec.Create("tiff").TryDetectFormat([(Byte)'I', (Byte)'I', 42, 0], out _));

        // PNG 实例不认 JPEG 数据
        Assert.False(WindowsImagingCodec.Create("png").TryDetectFormat([0xFF, 0xD8, 0xFF, 0xE0], out _));
        Assert.False(WindowsImagingCodec.Create("png").TryDetectFormat([1, 2], out _));
    }

    [Fact]
    [DisplayName("无损格式编解码往返像素完全一致")]
    public void RoundTripsLosslessFormats()
    {
        var source = CreateFrame(37, 23);

        foreach (var name in new[] { "png", "bmp", "tiff" })
        {
            var codec = WindowsImagingCodec.Create(name);
            var data = codec.Encode(source, new ImageEncodeOptions { Quality = 90 });
            Assert.True(data.Length > 0);

            var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
            Assert.Equal(source.Width, decoded.Width);
            Assert.Equal(source.Height, decoded.Height);
            Assert.Equal(0, MeanDifference(source, decoded));
        }
    }

    [Fact]
    [DisplayName("JPEG/GIF 有损往返尺寸一致且偏差可控")]
    public void RoundTripsLossyFormats()
    {
        var source = CreateFrame(48, 32);

        foreach (var name in new[] { "jpeg", "gif" })
        {
            var codec = WindowsImagingCodec.Create(name);
            var data = codec.Encode(source, new ImageEncodeOptions { Quality = 95 });
            Assert.True(data.Length > 0);

            var decoded = codec.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Rgba32 });
            Assert.Equal(source.Width, decoded.Width);
            Assert.Equal(source.Height, decoded.Height);
            Assert.True(MeanDifference(source, decoded) <= 24, $"{name} 压缩偏差过大");
        }
    }

    [Fact]
    [DisplayName("读取编码结果的宽度、高度与格式")]
    public void ReadsInfoFromEncodedBytes()
    {
        var source = CreateFrame(29, 17);
        var codec = WindowsImagingCodec.Create("png");
        var data = codec.Encode(source);

        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.Equal(29, info.Width);
        Assert.Equal(17, info.Height);
        Assert.Equal("PNG", info.Format);
    }

    [Fact]
    [DisplayName("提高优先级后注册表优先选用系统实现，平级时托管实现优先")]
    public void RegistryHonorsPriority()
    {
        var registry = new ImageCodecRegistry(true);
        var png = WindowsImagingCodec.Create("png");
        var data = png.Encode(CreateFrame(8, 8));

        // 默认与托管实现同级：托管先注册，因此托管优先
        var first = registry.FindDecoder(data);
        Assert.NotNull(first);
        Assert.DoesNotContain("Windows Imaging", first.Name);

        // 上调优先级后系统实现胜出
        registry.Register(png, 10, true);
        var second = registry.FindDecoder(data);
        Assert.NotNull(second);
        Assert.Contains("Windows Imaging", second.Name);
    }

    [Fact]
    [DisplayName("缺失 HEIF/AV1 扩展时给出明确错误")]
    public void HeicDecodeReportsMissingExtension()
    {
        var codec = WindowsImagingCodec.Create("heic");
        var data = new Byte[64];
        "ftypheic"u8.ToArray().CopyTo(data, 0);

        var ex = Record.Exception(() => codec.Decode(data));
        Assert.NotNull(ex);
        Assert.True(ex is InvalidDataException or NotSupportedException, ex.GetType().Name);
    }

    private static ImageFrame CreateFrame(Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                row[x * 4] = (Byte)(x * 255 / Math.Max(1, width - 1));
                row[x * 4 + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                row[x * 4 + 2] = (Byte)((x + y) % 256);
                row[x * 4 + 3] = 255;
            }
        }

        return frame;
    }

    private static Double MeanDifference(ImageFrame left, ImageFrame right)
    {
        var a = left.Format == PixelFormat.Rgba32 ? left : ImageProcessor.Convert(left, PixelFormat.Rgba32);
        var b = right.Format == PixelFormat.Rgba32 ? right : ImageProcessor.Convert(right, PixelFormat.Rgba32);

        Int64 total = 0;
        var count = 0;
        for (var y = 0; y < a.Height; y++)
        {
            var ra = a.GetRowSpan(y);
            var rb = b.GetRowSpan(y);
            for (var i = 0; i < ra.Length; i++)
            {
                total += Math.Abs(ra[i] - rb[i]);
                count++;
            }
        }

        return count == 0 ? 0 : (Double)total / count;
    }
}
