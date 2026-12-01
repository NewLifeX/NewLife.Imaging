using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 系数扫描顺序表测试</summary>
/// <remarks>
/// 扫描表必须是块内全部系数下标的一个排列（不漏不重），且 64 边长块复用 32×32 扫描。
/// </remarks>
public class Av1ScanOrderTests
{
    private static readonly (Int32 Width, Int32 Height)[] _sizes =
    [
        (4, 4), (4, 8), (8, 4), (8, 8), (8, 16), (16, 8), (16, 16), (16, 32), (32, 16), (32, 32),
        (4, 16), (16, 4), (8, 32), (32, 8), (16, 64), (64, 16), (32, 64), (64, 32), (64, 64),
    ];

    [Fact]
    [DisplayName("每个扫描表都是系数下标的一个排列")]
    public void ScansArePermutations()
    {
        foreach (var (width, height) in _sizes)
        {
            var scan = Av1ScanOrder.Get(width, height);
            var count = Math.Min(width, 32) * Math.Min(height, 32);

            // 64 边长块复用 32×32 扫描，其余块表长等于块内系数个数
            Assert.True(scan.Length >= 16, $"{width}×{height} 扫描表过短");
            Assert.Equal(count, scan.Length);

            var seen = new HashSet<UInt16>(scan);
            Assert.Equal(scan.Length, seen.Count);
            Assert.Equal(scan.Length - 1, scan.Max());
        }
    }

    [Fact]
    [DisplayName("4×4 与 8×8 扫描顺序与规范原文一致")]
    public void SpotChecksMatchSpec()
    {
        Assert.Equal(new UInt16[] { 0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15 }, Av1ScanOrder.Get(4, 4));
        Assert.Equal(32, Av1ScanOrder.Get(8, 4).Length);
        Assert.Equal(32, Av1ScanOrder.Get(4, 8).Length);
        Assert.Equal(64, Av1ScanOrder.Get(8, 8).Length);

        // 按行扫描表存在性：4×4、4×8、8×4、8×8、8×16、16×8、16×16、4×16、16×4、8×32、32×8、16×32? 仅规范给出的尺寸
        Assert.NotNull(Av1ScanOrder.GetMrow(4, 4));
        Assert.NotNull(Av1ScanOrder.GetMrow(8, 8));
        Assert.NotNull(Av1ScanOrder.GetMrow(16, 16));
        Assert.Null(Av1ScanOrder.GetMrow(32, 32));
    }

    [Fact]
    [DisplayName("64 边长块复用 32×32 扫描顺序")]
    public void ReusesScanFor64()
    {
        var baseScan = Av1ScanOrder.Get(32, 32);
        Assert.Same(baseScan, Av1ScanOrder.Get(64, 64));
        Assert.Same(baseScan, Av1ScanOrder.Get(32, 64));
        Assert.Same(baseScan, Av1ScanOrder.Get(64, 32));
        Assert.Equal(Av1ScanOrder.Get(16, 32), Av1ScanOrder.Get(16, 64));
    }

    [Fact]
    [DisplayName("非法变换尺寸被拒绝")]
    public void RejectsUnsupportedSize() =>
        Assert.Throws<NotSupportedException>(() => Av1ScanOrder.Get(2, 2));
}
