using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 序列头与编码参数一致性测试</summary>
/// <remarks>
/// 用 Pillow（libavif/AOM）按指定参数编码样本，再校验纯托管解析出的色度采样、单色标志与瓦片网格，
/// 从而让解析结果和「编码时明确设定的参数」对得上，而不是只看自洽。
/// </remarks>
public class Av1SequenceHeaderTests
{
    [Theory]
    [InlineData("libavif-444.avif", 0, 0, false)]
    [InlineData("libavif-gray.avif", 1, 1, true)]
    [InlineData("libheif-photo.avif", 1, 1, false)]
    [DisplayName("色度采样与单色标志与编码参数一致")]
    public void ChromaConfigurationMatchesEncoder(String name, Int32 subsamplingX, Int32 subsamplingY, Boolean monochrome)
    {
        var (sequence, _) = Parse(name);

        Assert.Equal(subsamplingX, sequence.SubsamplingX);
        Assert.Equal(subsamplingY, sequence.SubsamplingY);
        Assert.Equal(monochrome, sequence.Monochrome);
        Assert.Equal(8, sequence.BitDepth);
        Assert.True(sequence.StillPicture);
        Assert.True(sequence.ReducedStillPictureHeader);
    }

    [Fact]
    [DisplayName("多瓦片样本解析出的瓦片网格与载荷对得上")]
    public void MultiTileSampleIsParsed()
    {
        // 编码时请求 2×2 瓦片，AOM 按 128 样本的最小瓦片宽把 512×512 提升成 4×4 网格
        var (sequence, frame) = Parse("libavif-tiles4.avif");

        Assert.Equal(512, frame.FrameWidth);
        Assert.Equal(512, frame.FrameHeight);
        Assert.Equal(4, frame.TileCols);
        Assert.Equal(4, frame.TileRows);
        Assert.Equal(2, frame.TileSizeBytes);
        Assert.Equal(16, frame.Tiles.Count);

        // 15 块非末瓦片各带一个 2 字节尺寸字段
        Assert.Equal(frame.PayloadLength, frame.HeaderBytes + frame.Tiles.Sum(e => e.Length) + 15 * frame.TileSizeBytes);
    }

    private static (Av1SequenceInfo Sequence, Av1FrameInfo Frame) Parse(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        var bytes = File.ReadAllBytes(path);
        var info = AvifReader.Read(bytes);
        Av1SequenceInfo sequence = null;
        Av1FrameInfo frame = null;
        foreach (var obu in info.Obus)
        {
            if (obu.Type == Av1ObuType.SequenceHeader) sequence = Av1FrameParser.ParseSequence(bytes, obu);
            else if (obu.Type == Av1ObuType.Frame) frame = Av1FrameParser.ParseFrame(bytes, sequence, obu);
        }

        Assert.NotNull(sequence);
        Assert.NotNull(frame);

        return (sequence, frame);
    }
}
