using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>AVIF 容器写出（重新封装）测试</summary>
/// <remarks>
/// 从现成 AVIF 取出 AV1 条目，用 <see cref="AvifWriter"/> 重新封装，再读回校验结构一致、条目字节不变。
/// 覆盖单图与带 Alpha 辅助项（auxC + iref）两条路径。
/// </remarks>
public class AvifWriterTests
{
    [Theory]
    [InlineData("libheif-photo.avif")]
    [InlineData("libheif-alpha.avif")]
    [InlineData("libavif-tiny-1x1.avif")]
    [InlineData("libavif-noise-33x17.avif")]
    [InlineData("libavif-grad-80x64.avif")]
    [InlineData("libavif-444.avif")]
    [InlineData("libavif-gray.avif")]
    [InlineData("libavif-tiles4.avif")]
    [InlineData("libavif-big-640x512.avif")]
    [DisplayName("AVIF 重新封装后结构与条目字节保持一致")]
    public void RemuxKeepsStructure(String name)
    {
        var source = ReadFile(name);
        var info = AvifReader.Read(source);
        Assert.NotNull(info.PrimaryPayload);

        var options = new AvifWriteOptions
        {
            Width = info.Width,
            Height = info.Height,
            BitDepth = info.Sequence?.BitDepth ?? info.BitDepth,
            Monochrome = info.Sequence?.Monochrome ?? info.Monochrome,
            SubsamplingX = info.Sequence?.SubsamplingX ?? info.SubsamplingX,
            SubsamplingY = info.Sequence?.SubsamplingY ?? info.SubsamplingY,
            SeqProfile = info.SeqProfile,
            ColorPrimaries = info.ColorPrimaries,
            TransferCharacteristics = info.TransferCharacteristics,
            MatrixCoefficients = info.MatrixCoefficients,
            ColorRange = info.ColorRange,
            AlphaAv1 = info.AlphaPayload,
            AlphaBitDepth = info.BitDepth,
            AlphaWidth = info.Width,
            AlphaHeight = info.Height,
        };

        var output = AvifWriter.Write(info.PrimaryPayload, options);
        var round = AvifReader.Read(output);

        Assert.Equal(info.Width, round.Width);
        Assert.Equal(info.Height, round.Height);
        Assert.Equal(info.SeqProfile, round.SeqProfile);
        Assert.Equal(info.BitDepth, round.BitDepth);
        Assert.Equal(info.SubsamplingX, round.SubsamplingX);
        Assert.Equal(info.SubsamplingY, round.SubsamplingY);
        Assert.Equal(info.Monochrome, round.Monochrome);
        Assert.Equal(info.HasAlpha, round.HasAlpha);
        Assert.Equal(info.Sequence?.BitDepth, round.Sequence?.BitDepth);
        Assert.Equal(info.PrimaryPayload, round.PrimaryPayload);
        Assert.Equal(info.AlphaPayload, round.AlphaPayload);
    }

    private static Byte[] ReadFile(String name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        Assert.True(File.Exists(path), $"缺少样本文件：{path}");

        return File.ReadAllBytes(path);
    }
}
