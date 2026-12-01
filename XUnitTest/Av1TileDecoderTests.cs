using System.ComponentModel;

using NewLife.Imaging.Codecs.Avif;

using Xunit;

namespace XUnitTest;

/// <summary>AV1 帧内瓦片语法解码测试</summary>
/// <remarks>
/// 语法是否完全对齐由规范 8.2.4 的尾部填充校验判定：只有分区、模式、变换、系数全部按规范读完，
/// 尾部标记位才恰好落在码流规定位置。样本由 libavif（AOM）与 libheif 编码。
/// </remarks>
public class Av1TileDecoderTests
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
    [DisplayName("瓦片语法解码后尾部填充与规范一致")]
    public void DecodesTileSyntaxAndExitsCleanly(String name)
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

        Assert.NotNull(frame);

        var decoder = new Av1TileDecoder(bytes, sequence, frame);
        for (var tile = 0; tile < frame.Tiles.Count; tile++)
        {
            decoder.DecodeTile(tile);
            Assert.True(decoder.ExitOk, $"{name} 第 {tile} 块瓦片语法未对齐（尾部填充校验失败）。");
            Assert.True(decoder.SymbolCount > 0);
        }
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
}
