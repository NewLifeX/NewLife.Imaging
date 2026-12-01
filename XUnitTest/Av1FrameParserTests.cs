using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 帧头与瓦片结构解析测试</summary>
/// <remarks>
/// 用 libavif（AOM）编码的静态图验证结构解析：帧尺寸与 <c>ispe</c> 一致，
/// 瓦片网格覆盖整帧，瓦片载荷之和与瓦片组段长度精确对齐（含每块的尺寸字段）。
/// </remarks>
public class Av1FrameParserTests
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
    [InlineData("libavif-tiles4.avif")]
    [DisplayName("AV1 帧头解析出的尺寸与瓦片划分自洽")]
    public void ParsesFrameStructure(String name)
    {
        var bytes = ReadFile(name);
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
        Assert.True(sequence.ReducedStillPictureHeader && sequence.StillPicture);

        // 尺寸与容器 ispe 一致
        Assert.Equal(info.Width, frame.FrameWidth);
        Assert.Equal(info.Height, frame.FrameHeight);
        Assert.Equal(2 * ((frame.FrameWidth + 7) >> 3), frame.MiCols);
        Assert.Equal(2 * ((frame.FrameHeight + 7) >> 3), frame.MiRows);

        // 瓦片网格恰好覆盖整帧
        Assert.Equal(frame.MiCols, frame.MiColStarts[^1]);
        Assert.Equal(frame.MiRows, frame.MiRowStarts[^1]);
        Assert.Equal(frame.TileCols, frame.MiColStarts.Length - 1);
        Assert.Equal(frame.TileRows, frame.MiRowStarts.Length - 1);
        for (var i = 1; i < frame.MiColStarts.Length; i++) Assert.True(frame.MiColStarts[i] > frame.MiColStarts[i - 1]);
        for (var i = 1; i < frame.MiRowStarts.Length; i++) Assert.True(frame.MiRowStarts[i] > frame.MiRowStarts[i - 1]);

        // 帧头 + 瓦片尺寸字段 + 瓦片载荷恰好铺满整个帧 OBU，无剩余、无重叠
        Assert.Equal(frame.TileCols * frame.TileRows, frame.Tiles.Count);
        var payload = frame.Tiles.Sum(e => e.Length);
        Assert.Equal(frame.PayloadLength, frame.HeaderBytes + payload + (frame.Tiles.Count - 1) * frame.TileSizeBytes);
        Assert.All(frame.Tiles, e => Assert.True(e.Length > 0));
        for (var i = 1; i < frame.Tiles.Count; i++)
        {
            var previous = frame.Tiles[i - 1];
            var gap = frame.Tiles[i].Offset - (previous.Offset + previous.Length);

            // 末块之前无尺寸字段，其余每块载荷前有一个 TileSizeBytes 长度的尺寸字段
            Assert.Equal(i == frame.Tiles.Count - 1 ? 0 : frame.TileSizeBytes, gap);
        }
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
}
