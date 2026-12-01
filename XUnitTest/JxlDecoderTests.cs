using System.ComponentModel;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using Xunit;

using PixelFormat = NewLife.Imaging.PixelFormat;

namespace XUnitTest;

/// <summary>JPEG XL 纯托管解码器测试</summary>
/// <remarks>
/// 受测码流由本仓库编码器生成（模块化无损），因此解码必须与源帧逐样本一致；
/// 不支持组合（VarDCT 等）在系统 libjxl 缺失时抛 <see cref="NotSupportedException"/>。
/// </remarks>
public class JxlDecoderTests
{
    #region 往返
    [Theory]
    [InlineData(PixelFormat.Gray8, 1, 1)]
    [InlineData(PixelFormat.Gray8, 23, 17)]
    [InlineData(PixelFormat.Rgb24, 8, 8)]
    [InlineData(PixelFormat.Rgb24, 300, 200)]
    [InlineData(PixelFormat.Rgba32, 19, 11)]
    [InlineData(PixelFormat.Bgr24, 12, 9)]
    [InlineData(PixelFormat.Bgra32, 12, 9)]
    [DisplayName("纯托管编码的 8 位码流可由纯托管解码器还原")]
    public void DecodesOwnStream(PixelFormat format, Int32 width, Int32 height)
    {
        var frame = TestImages.CreateGradient(width, height, format, 3);
        var data = new JxlEncoder().Encode(frame);

        var decoded = new JxlDecoder().Decode(data);

        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(TestImages.ToRgba32(frame), TestImages.ToRgba32(decoded));
    }

    [Theory]
    [InlineData(PixelFormat.Gray16, 16, 8)]
    [InlineData(PixelFormat.Rgb48, 9, 5)]
    [InlineData(PixelFormat.Rgba64, 9, 5)]
    [DisplayName("纯托管编码的 16 位码流解码后保持精度")]
    public void Decodes16BitOwnStream(PixelFormat format, Int32 width, Int32 height)
    {
        var frame = ImageFrame.Create(width, height, format);
        var span = frame.GetPixelSpan();
        for (var i = 0; i < span.Length; i++) span[i] = (Byte)((i * 53 + 7) & 0xFF);

        var decoded = new JxlDecoder().Decode(new JxlEncoder().Encode(frame));

        Assert.Equal(frame.GetPixelSpan().ToArray(), decoded.GetPixelSpan().ToArray());
    }
    #endregion

    #region 拒绝与回退
    [Fact]
    [DisplayName("非 JPEG XL 数据被明确拒绝")]
    public void RejectsForeignData()
    {
        var decoder = new JxlDecoder();

        Assert.False(decoder.TryDetectFormat([1, 2, 3, 4], out _));
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new Byte[] { 1, 2, 3, 4 }));
    }

    [Fact]
    [DisplayName("VarDCT 码流在缺少系统 libjxl 时抛出可读原因")]
    public void ReportsUnsupportedVarDct()
    {
        // 借用测试样本里的 cjxl 输出（VarDCT），无系统 libjxl 时应当带原因失败
        if (LibJxlDecoder.IsAvailable) return;

        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "libjxl-odd.jxl");
        if (!File.Exists(path)) return;

        var ex = Assert.Throws<NotSupportedException>(() => new JxlDecoder().Decode(File.ReadAllBytes(path)));
        Assert.Contains("JPEG XL", ex.Message);
    }
    #endregion

    #region 注册
    [Fact]
    [DisplayName("解码器注册表按扩展名找到纯托管 JPEG XL 解码器")]
    public void DecoderIsRegisteredForJxl()
    {
        // 全局注册表可能被其它用例追加了系统解码器，这里用独立注册表验证默认注册顺序
        var registry = new ImageCodecRegistry(registerDefaults: true);

        var decoder = registry.FindDecoder("jxl");

        Assert.IsType<JxlDecoder>(decoder);

        var data = new JxlEncoder().Encode(TestImages.CreateGradient(5, 4, PixelFormat.Gray8));
        Assert.Equal(5, decoder.Decode(data).Width);
    }
    #endregion
}
