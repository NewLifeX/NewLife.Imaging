using System;
using System.ComponentModel;
using System.IO;
using System.Text;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Processing;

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

    [Fact]
    [DisplayName("macOS 真机解码系统格式")]
    public void DecodesSystemFormatsOnMacOS()
    {
        if (!OperatingSystem.IsMacOS()) return;

        Assert.True(MacImageIOCodec.IsAvailable, Diagnostic());

        var codec = new MacImageIOCodec();
        var cases = new List<(String File, String Format)>
        {
            ("imagesharp-photo.png", "PNG"),
            ("imagesharp-photo.jpg", "JPEG"),
        };
#if NET10_0_OR_GREATER
        cases.Add(("libheif-photo.heic", "HEIC"));
        cases.Add(("libheif-photo.avif", "AVIF"));
#endif

        foreach (var (file, format) in cases)
        {
            var data = ReadFile(file);
            Assert.True(codec.TryReadInfo(data, out var info), $"{file} {Diagnostic()}");
            Assert.Equal(format, info.Format);
            Assert.True(info.Width > 0, file);
            Assert.True(info.Height > 0, file);

            var frame = codec.Decode(data);
            Assert.Equal(PixelFormat.Rgba32, frame.Format);
            Assert.Equal(info.Width, frame.Width);
            Assert.Equal(info.Height, frame.Height);
            Assert.Equal(frame.Stride * frame.Height, frame.Data.Length);

            Assert.True(HasColorVariation(frame), $"{file} decoded to a uniform image: {Diagnostic()}");

            var managed = DecodeManaged(data, format);
            if (managed == null) continue;

            var expected = ImageProcessor.Convert(managed, PixelFormat.Rgba32);
            Assert.Equal(expected.Width, frame.Width);
            Assert.Equal(expected.Height, frame.Height);
            var tolerance = format is "HEIC" or "AVIF" ? 32 : 8;
            Assert.InRange(MeanAbsDiff(expected, frame), 0, tolerance);
        }
    }

    private static String Diagnostic()
    {
        try
        {
            var probe = new MacImageIOCodec().Decode(ReadFile("imagesharp-photo.png"));
            return $"probe={probe.Width}x{probe.Height} fmt={probe.Format} len={probe.Data.Length} first={(probe.Data.Length > 8 ? BitConverter.ToString(probe.Data, 0, 8) : "-")} variation={HasColorVariation(probe)}";
        }
        catch (Exception ex)
        {
            return $"probe-throw={ex.GetType().Name}: {ex.Message}";
        }
    }

    [Fact]
    [DisplayName("macOS 真机解码保留直通 Alpha")]
    public void PreservesStraightAlphaOnMacOS()
    {
        if (!OperatingSystem.IsMacOS()) return;

        var frame = new MacImageIOCodec().Decode(ReadFile("imagesharp-alpha.png"));
        var pixels = frame.GetPixelSpan();
        var hasSemiTransparent = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] is > 0 and < 255)
            {
                hasSemiTransparent = true;
                break;
            }
        }

        Assert.True(hasSemiTransparent, "Alpha sample should contain semi-transparent pixels");
    }

    private static ImageFrame DecodeManaged(Byte[] data, String format) => format switch
    {
        "PNG" => new PngCodec().Decode(data),
        "JPEG" => new JpegCodec().Decode(data),
        "HEIC" or "AVIF" => DecodeWithLibHeif(data),
        _ => throw new NotSupportedException(format),
    };

    private static ImageFrame DecodeWithLibHeif(Byte[] data)
    {
        if (!LibHeifCodec.IsAvailable) return null;

        try
        {
            return new LibHeifCodec().Decode(data);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static Double MeanAbsDiff(ImageFrame expected, ImageFrame actual)
    {
        var left = expected.GetPixelSpan();
        var right = actual.GetPixelSpan();
        Assert.Equal(left.Length, right.Length);

        Int64 sum = 0;
        for (var i = 0; i < left.Length; i++) sum += Math.Abs(left[i] - right[i]);
        return (Double)sum / left.Length;
    }

    private static Boolean HasColorVariation(ImageFrame frame)
    {
        var pixels = frame.GetPixelSpan();
        for (var i = 4; i < pixels.Length; i += 4)
        {
            if (pixels[i] != pixels[0] || pixels[i + 1] != pixels[1] || pixels[i + 2] != pixels[2])
                return true;
        }

        return false;
    }

    private static Byte[] ReadFile(String name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", name));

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
