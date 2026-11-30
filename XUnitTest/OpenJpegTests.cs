using System.ComponentModel;
using System.IO;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>OpenJPEG JPEG 2000 解码适配测试</summary>
/// <remarks>
/// 样本由 <c>opj_compress -n 1</c> 生成（<c>Tools/TestMatrix/Assets/openjpeg-odd.jp2</c>）。
/// 系统没有 OpenJPEG 时解码类用例提前返回；格式识别与注册不依赖原生库，任何平台都执行。
/// </remarks>
[Collection("NativeCodec")]
public class OpenJpegTests
{
    [Fact]
    [DisplayName("识别 JP2 容器与 J2K 裸码流")]
    public void DetectsFormat()
    {
        var decoder = new OpenJpegDecoder();

        Assert.True(decoder.TryDetectFormat(ReadFile("openjpeg-odd.jp2"), out var jp2));
        Assert.Equal("JP2", jp2);

        Byte[] codestream = [0xFF, 0x4F, 0xFF, 0x51];
        Assert.True(decoder.TryDetectFormat(codestream, out var j2k));
        Assert.Equal("J2K", j2k);
        Assert.False(decoder.TryDetectFormat([0, 1, 2, 3], out _));
    }

    [Fact]
    [DisplayName("注册后可按扩展名找到解码器")]
    public void RegistersIntoRegistry()
    {
        var decoder = OpenJpegDecoder.Register();

        Assert.Same(decoder, ImageCodecs.FindDecoder("jp2"));
        Assert.Same(decoder, ImageCodecs.FindDecoder("j2k"));
    }

    [Fact]
    [DisplayName("无原生库时给出安装提示")]
    public void MissingLibraryThrowsHelpfulError()
    {
        if (OpenJpegDecoder.IsAvailable) return;

        var ex = Assert.Throws<NotSupportedException>(() => new OpenJpegDecoder().Decode(ReadFile("openjpeg-odd.jp2")));
        Assert.Contains("OpenJPEG", ex.Message);
    }

    [Fact]
    [DisplayName("解码 JP2 得到正确尺寸与不透明像素")]
    public void DecodesJp2()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        var frame = new OpenJpegDecoder().Decode(ReadFile("openjpeg-odd.jp2"));

        Assert.Equal(PixelFormat.Rgba32, frame.Format);
        Assert.Equal(17, frame.Width);
        Assert.Equal(9, frame.Height);
        Assert.True(Opaque(frame));
    }

    [Fact]
    [DisplayName("解码裸 J2K 码流与 JP2 结果一致")]
    public void DecodesJ2k()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        var decoder = new OpenJpegDecoder();
        var j2k = decoder.Decode(ReadFile("openjpeg-odd.j2k"));
        Assert.Equal(17, j2k.Width);
        Assert.Equal(9, j2k.Height);

        var jp2 = decoder.Decode(ReadFile("openjpeg-odd.jp2"), new ImageDecodeOptions { Format = j2k.Format });
        Assert.Equal(jp2.Data.ToArray(), j2k.Data.ToArray());
    }

    [Fact]
    [DisplayName("解码结果可转成指定像素格式")]
    public void ConvertsToRequestedFormat()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        var frame = new OpenJpegDecoder().Decode(ReadFile("openjpeg-odd.jp2"), new ImageDecodeOptions { Format = PixelFormat.Bgr24 });

        Assert.Equal(PixelFormat.Bgr24, frame.Format);
        Assert.Equal(17, frame.Width);
        Assert.Equal(9, frame.Height);
    }

    [Fact]
    [DisplayName("读取 JP2 文件头尺寸")]
    public void ReadsInfo()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        Assert.True(new OpenJpegDecoder().TryReadInfo(ReadFile("openjpeg-odd.jp2"), out var info));
        Assert.Equal(17, info.Width);
        Assert.Equal(9, info.Height);
        Assert.Equal("JP2", info.Format);
    }

    [Fact]
    [DisplayName("损坏数据抛异常")]
    public void RejectsCorruptData()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        var data = ReadFile("openjpeg-odd.jp2");
        for (var i = 64; i < data.Length; i++) data[i] = 0x5A;

        Assert.ThrowsAny<Exception>(() => new OpenJpegDecoder().Decode(data));
    }

    [Fact]
    [DisplayName("16 位灰度 JP2 归一化到 8 位输出")]
    public void Decodes16BitGray()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        var frame = new OpenJpegDecoder().Decode(ReadFile("openjpeg-16bit.jp2"));

        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(2, frame.Width);
        Assert.Equal(1, frame.Height);

        var row = frame.GetRowSpan(0);
        Assert.Equal(0, row[0]);
        Assert.Equal(255, row[1]);
    }

    [Fact]
    [DisplayName("只有 JP2 签名时给出明确异常")]
    public void RejectsSignatureOnly()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        Byte[] header = [0, 0, 0, 0x0C, (Byte)'j', (Byte)'P', (Byte)' ', (Byte)' ', 0x0D, 0x0A, 0x87, 0x0A];

        Assert.ThrowsAny<Exception>(() => new OpenJpegDecoder().Decode(header));
    }

    [Fact]
    [DisplayName("库版本可读")]
    public void ReportsVersion()
    {
        if (!OpenJpegDecoder.IsAvailable) return;

        Assert.False(String.IsNullOrEmpty(OpenJpegDecoder.LibraryVersion));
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
