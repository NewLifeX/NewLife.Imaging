using System.ComponentModel;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

namespace XUnitTest;

/// <summary>JBIG2 解码测试</summary>
public class Jbig2CodecTests
{
    [Fact]
    [DisplayName("JBIG2 文件签名识别、信息读取与解码")]
    public void Decode_StandaloneFile()
    {
        var data = ReadFixture();
        var codec = new Jbig2Codec();

        Assert.True(codec.TryDetectFormat(data, out var format));
        Assert.Equal("JBIG2", format);
        Assert.True(codec.TryReadInfo(data, out var info));
        Assert.True(info.Width > 0);
        Assert.True(info.Height > 0);

        var frame = codec.Decode(data);
        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.Equal(info.Width, frame.Width);
        Assert.Equal(info.Height, frame.Height);
        Assert.Contains(frame.GetPixelSpan().ToArray(), b => b is 0 or 255);

        var viaFacade = ImageCodecs.Decode(data, new ImageDecodeOptions { Format = PixelFormat.Gray8 });
        Assert.Equal(frame.Width, viaFacade.Width);
        Assert.Equal(frame.Height, viaFacade.Height);
        Assert.Equal(frame.GetPixelSpan().ToArray(), viaFacade.GetPixelSpan().ToArray());
    }

    [Fact]
    [DisplayName("JBIG2 算术编码通用区域解码")]
    public void Decode_ArithmeticGenericRegion()
    {
        var data = ReadAsset("jbig2-arithmetic.jb2");
        var frame = new Jbig2Codec().Decode(data);

        Assert.Equal(64, frame.Width);
        Assert.Equal(56, frame.Height);
        Assert.Equal(1736, frame.GetPixelSpan().ToArray().Count(b => b == 0));
    }

    [Fact]
    [DisplayName("默认注册表包含主包 JBIG2 解码器")]
    public void RegistryContainsJbig2Codec()
    {
        var registry = new ImageCodecRegistry(registerDefaults: true);

        Assert.IsType<Jbig2Codec>(registry.FindDecoder("jbig2"));
        Assert.IsType<Jbig2Codec>(registry.FindDecoder(".jb2"));
    }

    [Fact]
    [DisplayName("JBIG2 多页读取器返回至少一帧")]
    public void OpenFrames_ReturnsPages()
    {
        var data = ReadFixture();
        using var reader = new Jbig2Codec().OpenFrames(data);

        Assert.True(reader.FrameCount >= 1);
        Assert.Equal(reader.FrameCount, reader.Info.FrameCount);
        var frame = reader.DecodeFrame(0);
        Assert.Equal(PixelFormat.Gray8, frame.Format);
        Assert.True(reader.ReadRows(new Byte[frame.Width], 1) is 0 or 1);
    }

    [Fact]
    [DisplayName("非 JBIG2 数据被识别器拒绝")]
    public void TryDetectFormat_RejectsOtherData()
    {
        var codec = new Jbig2Codec();
        Assert.False(codec.TryDetectFormat([1, 2, 3, 4], out var format));
        Assert.Null(format);
        Assert.Throws<InvalidDataException>(() => { _ = codec.OpenFrames(new Byte[] { 1, 2, 3, 4 }); });
    }

    private static Byte[] ReadFixture() => ReadAsset("jbig2-s.jb2");

    private static Byte[] ReadAsset(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"Missing fixture: {path}");

        return File.ReadAllBytes(path);
    }
}
