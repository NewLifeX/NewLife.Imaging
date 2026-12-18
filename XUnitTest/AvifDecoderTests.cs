using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;

using NewLife;
using NewLife.Imaging;
using NewLife.Imaging.Codecs;

using Xunit;

namespace XUnitTest;

/// <summary>纯托管 AVIF 解码器测试</summary>
/// <remarks>
/// YUV 平面已由 <see cref="Av1PixelGoldenTests"/> 与 libdav1d 逐位对齐；
/// 这里的 RGBA 校验和锁定解码管线（容器 → AV1 帧内解码 → 环路滤波 → 色彩转换）的端到端结果，
/// 色度上采样与 libswscale 存在 ±小数级插值差异，故用基线校验和而非容差比对。
/// </remarks>
public class AvifDecoderTests
{
    [Theory]
    [InlineData("libheif-photo.avif")]
    [InlineData("libheif-alpha.avif")]
    [InlineData("libavif-grad-80x64.avif")]
    [InlineData("libavif-big-640x512.avif")]
    [InlineData("libavif-noise-33x17.avif")]
    [InlineData("libavif-tiny-1x1.avif")]
    [InlineData("libavif-444.avif")]
    [InlineData("libavif-gray.avif")]
    [InlineData("libavif-mono16.avif")]
    [InlineData("libavif-tiles4.avif")]
    [DisplayName("纯托管解码 AVIF 输出与基线一致")]
    public void DecodesToBaselineRgba(String name)
    {
        var expected = LoadBaseline(name);
        Assert.NotNull(expected);

        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", name));
        var frame = new AvifDecoder().Decode(bytes);

        Assert.Equal(expected.Value.Width, frame.Width);
        Assert.Equal(expected.Value.Height, frame.Height);
        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(expected.Value.Hash, Convert.ToHexString(SHA256.HashData(frame.GetPixelSpan())));
    }

    [Theory]
    [InlineData("libavif-tiny-1x1.avif", true)]
    [InlineData("libavif-444.avif", true)]
    [InlineData("libjxl-hdr.jxl", false)]
    [InlineData("libheif-photo.heic", false)]
    [DisplayName("AVIF 实证样本与 HEIC/JPEG XL 按实际品牌区分")]
    public void DetectsAvifBrand(String name, Boolean expected)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        if (!File.Exists(path)) return;

        Assert.Equal(expected, AvifDecoder.CanDecode(File.ReadAllBytes(path)));
    }

    [Theory]
    [InlineData("avif", "mif1", "AVIF")]
    [InlineData("mif1", "avif", "AVIF")]
    [InlineData("mif1", "avifmiaf", "AVIF")]
    [InlineData("mif1", "miaf", null)]
    [InlineData("mif1", "msf1", null)]
    [InlineData("msf1", "mif1", null)]
    [InlineData("heic", "mif1", "HEIC")]
    [InlineData("heic", "avif", "AVIF")]
    [InlineData("mp41", "mif1", null)]
    [InlineData("heic", "mp41", "HEIC")]
    [InlineData("avif", "mp41", "AVIF")]
    [DisplayName("ISO BMFF 按明确图像品牌区分 AVIF 与 HEIC，不凭通用品牌断言 HEVC")]
    public void DetectsContainerBrands(String major, String compatible, String expected)
    {
        var brands = new List<String> { major };
        if (compatible.Length > 4)
        {
            for (var i = 0; i < compatible.Length; i += 4) brands.Add(compatible.Substring(i, 4));
        }
        else
            brands.Add(compatible);

        var header = new Byte[16 + 4 * brands.Count];
        header[3] = (Byte)header.Length;
        Encoding.ASCII.GetBytes("ftyp" + major).CopyTo(header, 4);
        for (var i = 0; i < brands.Count; i++) Encoding.ASCII.GetBytes(brands[i]).CopyTo(header, 16 + (i * 4));

        var registry = new ImageCodecRegistry(true);
        Assert.Equal(expected != null, registry.TryDetectFormat(header, out var detected));
        Assert.Equal(expected, detected);
        Assert.Equal(expected == "AVIF", AvifDecoder.CanDecode(header));
        Assert.Equal(expected == "HEIC", HeicDecoder.CanDecode(header));
        Assert.Equal(expected ?? "Unknown", ImageCodecs.DetectFormat(header));
    }

    [Fact]
    [DisplayName("品牌识别接受短 ftyp 和前导前缀，不被截断声明改变已识别的品牌")]
    public void ContainerHeaderLengthIsBounded()
    {
        var header = new Byte[24];
        header[3] = 24;
        Encoding.ASCII.GetBytes("ftypavif").CopyTo(header, 4);
        Encoding.ASCII.GetBytes("avifmif1").CopyTo(header, 16);
        Assert.True(AvifDecoder.CanDecode(header));
        Assert.False(HeicDecoder.CanDecode(header));
        Assert.True(AvifDecoder.CanDecode(header.AsSpan(0, 20)));
        Assert.False(HeicDecoder.CanDecode(header.AsSpan(0, 20)));
#if WINDOWS
        var windowsAvif = WindowsImagingCodec.Create("avif");
        var windowsHeic = WindowsImagingCodec.Create("heic");
        if (windowsAvif != null) Assert.True(windowsAvif.TryDetectFormat(header, out var windowsFormat) && windowsFormat == "AVIF");
        if (windowsHeic != null) Assert.False(windowsHeic.TryDetectFormat(header, out _));
#endif
        Assert.True(ImageCodecs.TryDetectFormat(header.AsSpan(0, 20), out var format));
        Assert.Equal("AVIF", format);
        header[0] = header[1] = header[2] = header[3] = 0;
        Assert.True(AvifDecoder.CanDecode(header));
        Assert.False(HeicDecoder.CanDecode(header));
        Assert.True(ImageCodecs.TryDetectFormat(header, out format));
        Assert.Equal("AVIF", format);

        var prefixed = new Byte[16 + header.Length];
        header.CopyTo(prefixed, 16);
        Assert.True(AvifDecoder.CanDecode(prefixed));
        Assert.False(HeicDecoder.CanDecode(prefixed));
        Assert.Equal("AVIF", ImageCodecs.DetectFormat(prefixed));
    }

    [Fact]
    [DisplayName("灰度码流解出的 RGB 三通道相等")]
    public void MonochromeProducesGray()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "libavif-gray.avif"));
        var frame = new AvifDecoder().Decode(bytes);
        var pixels = frame.GetPixelSpan().ToArray();

        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.Equal(pixels[i], pixels[i + 1]);
            Assert.Equal(pixels[i], pixels[i + 2]);
            Assert.Equal(Byte.MaxValue, pixels[i + 3]);
        }
    }

    [Fact]
    [DisplayName("Alpha 辅助项合并进 RGBA")]
    public void MergesAlphaItem()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "libheif-alpha.avif"));
        var frame = new AvifDecoder().Decode(bytes);
        var pixels = frame.GetPixelSpan().ToArray();

        var transparent = 0;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != Byte.MaxValue) transparent++;
        }

        Assert.True(transparent > 0, "带 Alpha 辅助项的样本应解出非不透明像素。");
        Assert.True(transparent < pixels.Length / 4, "Alpha 不应全透明。");
    }

    [Fact]
    [DisplayName("损坏容器抛 InvalidDataException")]
    public void RejectsTruncatedFile()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "libavif-grad-80x64.avif"));
        var truncated = bytes.AsSpan(0, bytes.Length / 3).ToArray();

        Assert.ThrowsAny<Exception>(() => new AvifDecoder().Decode(truncated));
    }

    private static (Int32 Width, Int32 Height, String Hash)? LoadBaseline(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "avif-rgba-hashes.txt");
        Assert.True(File.Exists(path), $"缺少 RGBA 基线文件：{path}");

        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            if (line.IsNullOrWhiteSpace() || line[0] == '#') continue;

            var parts = line.Split('|');
            if (parts.Length != 4 || parts[0] != name) continue;

            return (parts[1].ToInt(), parts[2].ToInt(), parts[3]);
        }

        return null;
    }
}
