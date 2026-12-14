using System.Buffers;
using System.ComponentModel;

using NewLife.Imaging;
using NewLife.Imaging.Codecs;
using NewLife.Imaging.Codecs.Avif;

using Xunit;

namespace XUnitTest;

/// <summary>纯托管 AVIF 编码器往返测试</summary>
/// <remarks>
/// 用 <see cref="AvifEncoder"/> 编码后再由纯托管 <see cref="AvifDecoder"/> 解码，验证容器可解析、
/// 瓦片可完整解码且像素在量化容差内一致。
/// 注：编码端 AV1 算术编码器的收尾（尾部终止位 / ExitOk）与外部 libavif 的接受仍待补齐，
/// 已记入 Doc/模块清单.md 待修复项。
/// </remarks>
public class AvifEncoderTests
{
    private static ImageFrame CreateGradient(Int32 width, Int32 height)
    {
        var frame = new ImageFrame(width, height, PixelFormat.Rgba32);
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 4;
                row[offset] = (Byte)(x * 255 / Math.Max(1, width - 1));
                row[offset + 1] = (Byte)(y * 255 / Math.Max(1, height - 1));
                row[offset + 2] = (Byte)((x + y) * 255 / Math.Max(1, width + height - 2));
                row[offset + 3] = 255;
            }
        }

        return frame;
    }

    private static Double MeanAbsError(ImageFrame expected, ImageFrame actual)
    {
        var a = TestImages.ToRgba32(expected);
        var b = TestImages.ToRgba32(actual);
        var total = 0L;
        for (var i = 0; i < a.Length; i++) total += Math.Abs(a[i] - b[i]);

        return (Double)total / a.Length;
    }

    [Fact]
    [DisplayName("编码产物可被纯托管解码器完整解码")]
    public void ContainerParsesAndDecodes()
    {
        var source = CreateGradient(16, 16);
        var data = new AvifEncoder().Encode(source, new ImageEncodeOptions { Quality = 90 });

        Assert.True(AvifDecoder.CanDecode(data));
        var info = AvifReader.Read(data);
        Assert.Equal(16, info.Width);
        Assert.Equal(16, info.Height);
        Assert.NotNull(info.PrimaryPayload);

        var decoded = new AvifDecoder().Decode(data);
        Assert.Equal(16, decoded.Width);
        Assert.Equal(16, decoded.Height);
        Assert.True(MeanAbsError(source, decoded) < 40, $"平均像素误差 {MeanAbsError(source, decoded):F1} 过大");
    }

    [Theory]
    [DisplayName("不同质量档编码往返误差受控")]
    [InlineData(100)]
    [InlineData(90)]
    [InlineData(70)]
    public void RoundTripsAtQuality(Int32 quality)
    {
        var source = CreateGradient(16, 16);
        var data = new AvifEncoder().Encode(source, new ImageEncodeOptions { Quality = quality });

        var decoded = new AvifDecoder().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
        Assert.True(MeanAbsError(source, decoded) < 60, $"质量 {quality} 平均像素误差 {MeanAbsError(source, decoded):F1} 过大");
    }

    [Fact]
    [DisplayName("编码产物瓦片尾部填充通过规范校验 (ExitOk)")]
    public void TileExitOk()
    {
        var source = CreateGradient(16, 16);
        var data = new AvifEncoder().Encode(source, new ImageEncodeOptions { Quality = 90 });
        var info = AvifReader.Read(data);

        Av1SequenceInfo sequence = null;
        Av1FrameInfo frame = null;
        foreach (var obu in AvifReader.EnumerateObus(info.PrimaryPayload, 0, info.PrimaryPayload.Length))
        {
            if (obu.Type == Av1ObuType.SequenceHeader) sequence = Av1FrameParser.ParseSequence(info.PrimaryPayload, obu);
            else if (obu.Type == Av1ObuType.Frame) frame = Av1FrameParser.ParseFrame(info.PrimaryPayload, sequence, obu);
        }

        Assert.NotNull(frame);
        var decoder = new Av1TileDecoder(info.PrimaryPayload, sequence, frame);
        for (var tile = 0; tile < frame.Tiles.Count; tile++) decoder.DecodeTile(tile);
        Assert.True(decoder.ExitOk, "瓦片尾部填充校验失败。");
    }

    [Fact]
    [DisplayName("编码产物可被外部解码器 libavif(Magick.NET) 读回且像素合理")]
    public void ExternalDecoderReadsOutput()
    {
        var source = CreateGradient(16, 16);
        var data = new AvifEncoder().Encode(source, new ImageEncodeOptions { Quality = 95 });

        using var image = new ImageMagick.MagickImage(data);
        Assert.Equal(16u, image.Width);
        Assert.Equal(16u, image.Height);

        // 外部解码为 RGBA 后与源图粗比对（YUV 4:2:0 + 有损量化下允许较大偏差）
        using var pixels = image.GetPixels();
        var src = TestImages.ToRgba32(source);
        var total = 0L;
        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                var p = pixels.GetPixel(x, y);
                var i = (y * 16 + x) * 4;
                total += Math.Abs(p[0] - src[i]) + Math.Abs(p[1] - src[i + 1]) + Math.Abs(p[2] - src[i + 2]);
            }
        }

        var mean = (Double)total / (16 * 16 * 3);
        Assert.True(mean < 30, $"外部解码平均像素误差 {mean:F1} 过大");
    }

    [Theory]
    [DisplayName("更大/非方形尺寸编码往返误差受控")]
    [InlineData(32, 32)]
    [InlineData(40, 24)]
    [InlineData(24, 40)]
    public void RoundTripsLargerSizes(Int32 width, Int32 height)
    {
        var source = CreateGradient(width, height);
        var data = new AvifEncoder().Encode(source, new ImageEncodeOptions { Quality = 90 });
        Assert.True(AvifDecoder.CanDecode(data));

        var decoded = new AvifDecoder().Decode(data);
        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.True(MeanAbsError(source, decoded) < 60, $"{width}x{height} 平均像素误差 {MeanAbsError(source, decoded):F1} 过大");
    }

    [Fact]
    [DisplayName("ImageCompressor 按目标体积压缩 AVIF")]
    public void CompressorTargetsBytes()
    {
        var source = CreateGradient(32, 32);
        var maxBytes = 4000;
        var data = ImageCompressor.Compress(source, "avif", maxBytes);
        Assert.NotNull(data);
        Assert.True(data.Length <= maxBytes, $"压缩后 {data.Length} 超过目标 {maxBytes}");

        var decoded = new AvifDecoder().Decode(data);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.Height, decoded.Height);
    }

    [Fact]
    [DisplayName("编码器拒绝空帧与空写入器")]
    public void RejectsInvalidArguments()
    {
        var encoder = new AvifEncoder();
        Assert.Throws<ArgumentNullException>(() => encoder.Encode(null, new ArrayBufferWriter<Byte>()));
        Assert.Throws<ArgumentNullException>(() => encoder.Encode(CreateGradient(8, 8), (IBufferWriter<Byte>)null));
    }

    [Fact]
    [DisplayName("编码器按扩展名可被注册表查找")]
    public void EncoderIsRegistered()
    {
        var encoder = new ImageCodecRegistry(registerDefaults: true).FindEncoder("avif");
        Assert.NotNull(encoder);
    }
}
