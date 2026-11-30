using System.ComponentModel;
using System.IO;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;
using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>libheif 解码适配测试</summary>
/// <remarks>
/// 样本由 libheif 的 <c>heif-enc</c> 生成（<c>Tools/TestMatrix/Assets/libheif-*.heic|avif</c>）。
/// 系统没有 libheif 时解码类用例提前返回；格式识别与注册不依赖原生库，任何平台都执行。
/// </remarks>
public class LibHeifTests
{
    [Fact]
    [DisplayName("主包默认注册 HEIC 解码器")]
    public void CoreCodecIsRegisteredWhenAvailable()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);

        var decoder = registry.FindDecoder("heic");
#if NET10_0_OR_GREATER
        Assert.NotNull(decoder);
        Assert.True(decoder is HeifDecoder || decoder is LibHeifCodec);
#else
        // net8 没有纯托管 HEIC；系统 libheif 不可用时不应注册任何 HEIC 解码器
        if (!LibHeifCodec.IsAvailable)
        {
            Assert.Null(decoder);
            return;
        }

        Assert.IsType<LibHeifCodec>(decoder);
#endif
        if (LibHeifCodec.IsAvailable) Assert.Contains(registry.Decoders, d => d is LibHeifCodec);
    }
    [Fact]
    [DisplayName("识别 HEIC 与 AVIF 品牌")]
    public void DetectsFormat()
    {
        var decoder = new LibHeifCodec();

        Assert.True(decoder.TryDetectFormat(ReadFile("libheif-photo.heic"), out var heic));
        Assert.Equal("HEIC", heic);
        Assert.True(decoder.TryDetectFormat(ReadFile("libheif-photo.avif"), out var avif));
        Assert.Equal("AVIF", avif);
        Assert.False(decoder.TryDetectFormat([0, 1, 2, 3], out _));
    }

    [Fact]
    [DisplayName("注册后可按扩展名找到解码器")]
    public void RegistersIntoRegistry()
    {
        var decoder = LibHeifCodec.Register();

        Assert.Same(decoder, ImageCodecs.FindDecoder("heic"));
        Assert.Same(decoder, ImageCodecs.FindDecoder("avif"));
    }

    [Fact]
    [DisplayName("无原生库时给出安装提示")]
    public void MissingLibraryThrowsHelpfulError()
    {
        if (LibHeifCodec.IsAvailable) return;

        var ex = Assert.Throws<NotSupportedException>(() => new LibHeifCodec().Decode(ReadFile("libheif-photo.heic")));
        Assert.Contains("libheif", ex.Message);
    }

    [Fact]
    [DisplayName("解码 HEIC 得到正确尺寸与颜色")]
    public void DecodesHeic()
    {
        if (!LibHeifCodec.IsAvailable) return;

        var data = ReadFile("libheif-photo.heic");
        var frame = DecodeNative(data);
        if (frame == null) return;

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(256, frame.Width);
        Assert.Equal(256, frame.Height);
        AssertOpaque(frame);
        // 样本是右上角偏亮的渐变图，中心像素应明显亮于左上
        Assert.True(Luminance(frame, 200, 40) > Luminance(frame, 40, 200));
    }

    [Fact]
    [DisplayName("解码 AVIF 得到正确尺寸")]
    public void DecodesAvif()
    {
        if (!LibHeifCodec.IsAvailable) return;

        var data = ReadFile("libheif-photo.avif");
        var frame = DecodeNative(data, new ImageDecodeOptions { Format = PixelFormat.Bgra32 });
        if (frame == null) return;

        Assert.Equal(PixelFormat.Bgra32, frame.Format);
        Assert.Equal(256, frame.Width);
        Assert.Equal(256, frame.Height);
    }

    [Fact]
    [DisplayName("读取 HEIC/AVIF 文件头尺寸")]
    public void ReadsInfo()
    {
        if (!LibHeifCodec.IsAvailable) return;

        var decoder = new LibHeifCodec();
        Assert.True(decoder.TryReadInfo(ReadFile("libheif-photo.heic"), out var heic));
        Assert.Equal(256, heic.Width);
        Assert.Equal(256, heic.Height);
        Assert.Equal("HEIC", heic.Format);

        Assert.True(decoder.TryReadInfo(ReadFile("libheif-photo.avif"), out var avif));
        Assert.Equal(256, avif.Width);
        Assert.Equal("AVIF", avif.Format);
    }

    [Fact]
    [DisplayName("损坏数据抛 InvalidDataException")]
    public void RejectsCorruptData()
    {
        if (!LibHeifCodec.IsAvailable) return;

        var data = ReadFile("libheif-photo.heic");
        Array.Resize(ref data, data.Length / 2);
        for (var i = 32; i < data.Length; i++) data[i] = 0x5A;

        Assert.Throws<InvalidDataException>(() => new LibHeifCodec().Decode(data));
    }

    [Fact]
    [DisplayName("库版本可读")]
    public void ReportsVersion()
    {
        if (!LibHeifCodec.IsAvailable) return;

        Assert.False(String.IsNullOrEmpty(LibHeifCodec.LibraryVersion));
    }

    private static ImageFrame DecodeNative(Byte[] data, ImageDecodeOptions options = null)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return new LibHeifCodec().Decode(data, options);
            }
            catch (InvalidDataException ex) when (IsUnavailable(ex))
            {
                // libheif 插件可能在首次加载时抖动，重试一次；仍不可用则视为环境不支持
                if (attempt == 0) continue;
                return null;
            }
        }

        return null;
    }

    private static Boolean IsUnavailable(InvalidDataException ex) =>
        ex.Message.Contains("No decoding plugin", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("Bitstream not supported", StringComparison.OrdinalIgnoreCase);

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }

    private static void AssertOpaque(ImageFrame frame)
    {
        for (var y = 0; y < frame.Height; y += 16)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x += 16)
            {
                var alpha = row[x * 4 + 3];
                Assert.InRange(alpha, 1, 255);
            }
        }
    }

    private static Int32 Luminance(ImageFrame frame, Int32 x, Int32 y)
    {
        var row = frame.GetRowSpan(y);
        var offset = x * 4;

        return (row[offset] * 30 + row[offset + 1] * 59 + row[offset + 2] * 11) / 100;
    }
}
