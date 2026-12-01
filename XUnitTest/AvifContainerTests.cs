using System.ComponentModel;

using NewLife.Imaging.Codecs.Avif;

using Xunit;

namespace XUnitTest;

/// <summary>AVIF 容器与 AV1 序列头解析测试</summary>
/// <remarks>样本为 libheif 生成的静态 AVIF（含 Alpha 辅助项），结构解析结果与 box 内容逐项核对。</remarks>
public class AvifContainerTests
{
    [Theory]
    [InlineData("libheif-photo.avif", 256, 256)]
    [InlineData("libheif-alpha.avif", 128, 128)]
    [DisplayName("解析 AVIF 主图尺寸与编码参数")]
    public void ReadsPrimaryImageInfo(String name, Int32 width, Int32 height)
    {
        var info = AvifReader.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", name)));

        Assert.Equal(width, info.Width);
        Assert.Equal(height, info.Height);
        Assert.Equal(width, info.Sequence.MaxFrameWidth);
        Assert.Equal(height, info.Sequence.MaxFrameHeight);
        Assert.Equal(8, info.BitDepth);
        Assert.False(info.Monochrome);
        Assert.Equal(1, info.SubsamplingX);
        Assert.Equal(1, info.SubsamplingY);
        Assert.Equal(0, info.SeqProfile);
        Assert.True(info.ColorRange);
        Assert.Equal(1, info.ColorPrimaries);
        Assert.Equal(13, info.TransferCharacteristics);
        Assert.Equal(6, info.MatrixCoefficients);
    }

    [Theory]
    [InlineData("libheif-photo.avif")]
    [InlineData("libheif-alpha.avif")]
    [DisplayName("解析 AVIF 条目、Alpha 辅助项与 OBU 序列")]
    public void ReadsItemsAndObus(String name)
    {
        var info = AvifReader.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", name)));

        Assert.Equal(2, info.ItemCount);
        Assert.True(info.HasAlpha);
        Assert.Equal([Av1ObuType.SequenceHeader, Av1ObuType.Frame], info.Obus.Select(p => p.Type));
        Assert.All(info.Obus, p => Assert.True(p.Length > 0));
    }

    [Fact]
    [DisplayName("非 AVIF 数据被明确拒绝")]
    public void RejectsForeignData()
    {
        Assert.Throws<InvalidDataException>(() => AvifReader.Read([0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8]));
    }
}
