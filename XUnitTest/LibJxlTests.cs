using System.ComponentModel;
using System.IO;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>libjxl JPEG XL 解码适配测试</summary>
/// <remarks>
/// 样本由 <c>cjxl -q 90</c> 生成（<c>Tools/TestMatrix/Assets/libjxl-odd.jxl</c>）。
/// 系统没有 libjxl 时解码类用例提前返回；格式识别与注册不依赖原生库，任何平台都执行。
/// </remarks>
[Collection("NativeCodec")]
public class LibJxlTests
{
    [Fact]
    [DisplayName("识别 JXL 容器与裸码流")]
    public void DetectsFormat()
    {
        var decoder = new LibJxlDecoder();

        Assert.True(decoder.TryDetectFormat(ReadFile("libjxl-odd.jxl"), out var container));
        Assert.Equal("JXL", container);

        Byte[] codestream = [0xFF, 0x0A, 0x02, 0x00];
        Assert.True(decoder.TryDetectFormat(codestream, out var raw));
        Assert.Equal("JXL", raw);
        Assert.False(decoder.TryDetectFormat([0, 1, 2, 3], out _));
    }

    [Fact]
    [DisplayName("注册后可按扩展名找到解码器")]
    public void RegistersIntoRegistry()
    {
        var decoder = LibJxlDecoder.Register();

        Assert.Same(decoder, ImageCodecs.FindDecoder("jxl"));
    }

    [Fact]
    [DisplayName("无原生库时给出安装提示")]
    public void MissingLibraryThrowsHelpfulError()
    {
        if (LibJxlDecoder.IsAvailable) return;

        var ex = Assert.Throws<NotSupportedException>(() => new LibJxlDecoder().Decode(ReadFile("libjxl-odd.jxl")));
        Assert.Contains("libjxl", ex.Message);
    }

    [Fact]
    [DisplayName("解码 JXL 得到正确尺寸与像素")]
    public void DecodesJxl()
    {
        if (!LibJxlDecoder.IsAvailable) return;

        var frame = new LibJxlDecoder().Decode(ReadFile("libjxl-odd.jxl"));

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(17, frame.Width);
        Assert.Equal(9, frame.Height);
        Assert.True(Opaque(frame));
    }

    [Fact]
    [DisplayName("解码结果可转成指定像素格式")]
    public void ConvertsToRequestedFormat()
    {
        if (!LibJxlDecoder.IsAvailable) return;

        var frame = new LibJxlDecoder().Decode(ReadFile("libjxl-odd.jxl"), new ImageDecodeOptions { Format = PixelFormat.Bgra32 });

        Assert.Equal(PixelFormat.Bgra32, frame.Format);
        Assert.Equal(17, frame.Width);

        var rgba = new LibJxlDecoder().Decode(ReadFile("libjxl-odd.jxl"));
        var bgra = frame.GetRowSpan(0);
        var source = rgba.GetRowSpan(0);
        Assert.Equal(source[0], bgra[2]);
        Assert.Equal(source[2], bgra[0]);
    }

    [Fact]
    [DisplayName("读取 JXL 文件头尺寸")]
    public void ReadsInfo()
    {
        if (!LibJxlDecoder.IsAvailable) return;

        Assert.True(new LibJxlDecoder().TryReadInfo(ReadFile("libjxl-odd.jxl"), out var info));
        Assert.Equal(17, info.Width);
        Assert.Equal(9, info.Height);
        Assert.Equal("JXL", info.Format);
    }

    [Fact]
    [DisplayName("损坏数据抛 InvalidDataException")]
    public void RejectsCorruptData()
    {
        if (!LibJxlDecoder.IsAvailable) return;

        var data = ReadFile("libjxl-odd.jxl");
        Array.Resize(ref data, data.Length / 2);

        Assert.Throws<InvalidDataException>(() => new LibJxlDecoder().Decode(data));
    }

    [Fact]
    [DisplayName("库版本可读")]
    public void ReportsVersion()
    {
        if (!LibJxlDecoder.IsAvailable) return;

        Assert.False(String.IsNullOrEmpty(LibJxlDecoder.LibraryVersion));
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }

    private static Boolean Opaque(ImageFrame frame)
    {
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < frame.Width; x++)
            {
                if (row[x * 4 + 3] != 255) return false;
            }
        }

        return true;
    }
}
