using NewLife.Imaging.Codecs.Avif;
using System.ComponentModel;
using Xunit;

namespace XUnitTest;

/// <summary>AV1 块/变换尺寸几何表测试</summary>
/// <remarks>
/// 校验规范「Conversion tables」中多张表之间的相互一致性（宽高与对数、样本数与 4 样本块数、最大变换尺寸与块尺寸），
/// 以及分区子块尺寸的规则，避免抄表出错。
/// </remarks>
public class Av1BlockGeometryTests
{
    [Fact]
    [DisplayName("块尺寸的宽高与 4 样本单位换算一致")]
    public void BlockDimensionsAreConsistent()
    {
        for (var i = 0; i < Av1BlockGeometry.BlockSizeCount; i++)
        {
            var size = (Av1BlockSize)i;
            Assert.Equal(1 << Av1BlockGeometry.MiWidthLog2(size), Av1BlockGeometry.Num4x4BlocksWide(size));
            Assert.Equal(1 << Av1BlockGeometry.MiHeightLog2(size), Av1BlockGeometry.Num4x4BlocksHigh(size));
            Assert.Equal(4 * Av1BlockGeometry.Num4x4BlocksWide(size), Av1BlockGeometry.BlockWidth(size));
            Assert.Equal(4 * Av1BlockGeometry.Num4x4BlocksHigh(size), Av1BlockGeometry.BlockHeight(size));
        }

        Assert.Equal(4, Av1BlockGeometry.BlockWidth(Av1BlockSize.Block4x16));
        Assert.Equal(16, Av1BlockGeometry.BlockHeight(Av1BlockSize.Block4x16));
        Assert.Equal(128, Av1BlockGeometry.BlockWidth(Av1BlockSize.Block128x128));
        Assert.Equal(64, Av1BlockGeometry.BlockWidth(Av1BlockSize.Block64x16));
        Assert.Equal(16, Av1BlockGeometry.BlockHeight(Av1BlockSize.Block64x16));
    }

    [Fact]
    [DisplayName("最大变换尺寸等于块尺寸与 64 的较小者")]
    public void MaxTxSizeMatchesBlock()
    {
        for (var i = 0; i < Av1BlockGeometry.BlockSizeCount; i++)
        {
            var size = (Av1BlockSize)i;
            var tx = Av1BlockGeometry.MaxTxSizeRect(size);

            Assert.Equal(Math.Min(Av1BlockGeometry.BlockWidth(size), 64), Av1BlockGeometry.TxWidth(tx));
            Assert.Equal(Math.Min(Av1BlockGeometry.BlockHeight(size), 64), Av1BlockGeometry.TxHeight(tx));
        }
    }

    [Fact]
    [DisplayName("分区子块尺寸符合分区规则")]
    public void PartitionSubsizeFollowsRules()
    {
        (Av1BlockSize Square, Av1BlockSize Half, Av1BlockSize? Quarter)[] cases =
        [
            (Av1BlockSize.Block8x8, Av1BlockSize.Block4x4, null),
            (Av1BlockSize.Block16x16, Av1BlockSize.Block8x8, Av1BlockSize.Block16x4),
            (Av1BlockSize.Block32x32, Av1BlockSize.Block16x16, Av1BlockSize.Block32x8),
            (Av1BlockSize.Block64x64, Av1BlockSize.Block32x32, Av1BlockSize.Block64x16),
        ];

        foreach (var (square, half, quarter) in cases)
        {
            Assert.Equal(square, Av1BlockGeometry.PartitionSubsize(Av1PartitionType.None, square));
            Assert.Equal(half, Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Split, square));

            // 水平分区：宽不变、高减半；垂直分区：高不变、宽减半
            var horz = Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Horz, square).Value;
            Assert.Equal(Av1BlockGeometry.BlockWidth(square), Av1BlockGeometry.BlockWidth(horz));
            Assert.Equal(Av1BlockGeometry.BlockHeight(square) / 2, Av1BlockGeometry.BlockHeight(horz));

            var vert = Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Vert, square).Value;
            Assert.Equal(Av1BlockGeometry.BlockWidth(square) / 2, Av1BlockGeometry.BlockWidth(vert));
            Assert.Equal(Av1BlockGeometry.BlockHeight(square), Av1BlockGeometry.BlockHeight(vert));

            // 8×8 不支持四分，16×16 起可用：水平四分把高切成四份（子块宽不变），垂直四分把宽切成四份
            var horz4 = Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Horz4, square);
            var vert4 = Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Vert4, square);
            if (quarter == null)
            {
                Assert.Null(horz4);
                Assert.Null(vert4);
                continue;
            }

            Assert.NotNull(horz4);
            Assert.NotNull(vert4);
            Assert.Equal(Av1BlockGeometry.BlockWidth(square), Av1BlockGeometry.BlockWidth(horz4.Value));
            Assert.Equal(Av1BlockGeometry.BlockHeight(square) / 4, Av1BlockGeometry.BlockHeight(horz4.Value));
            Assert.Equal(Av1BlockGeometry.BlockWidth(square) / 4, Av1BlockGeometry.BlockWidth(vert4.Value));
            Assert.Equal(Av1BlockGeometry.BlockHeight(square), Av1BlockGeometry.BlockHeight(vert4.Value));
        }

        // 非方块与 128 边长块不支持四分
        Assert.Null(Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Horz4, Av1BlockSize.Block128x128));
        Assert.Null(Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Split, Av1BlockSize.Block8x4));
    }

    [Fact]
    [DisplayName("变换尺寸宽高与名称一致且调整表把边长限制到 32")]
    public void TxSizeTablesAreConsistent()
    {
        for (var i = 0; i < Av1BlockGeometry.TxSizeCount; i++)
        {
            var size = (Av1TxSize)i;
            var w = Av1BlockGeometry.TxWidth(size);
            var h = Av1BlockGeometry.TxHeight(size);
            Assert.Equal(1 << Av1BlockGeometry.TxWidthLog2(size), w);
            Assert.Equal(1 << Av1BlockGeometry.TxHeightLog2(size), h);

            var sqr = Av1BlockGeometry.TxSizeSqr(size);
            Assert.Equal(Math.Min(w, h), Av1BlockGeometry.TxWidth(sqr));
            Assert.Equal(Math.Min(w, h), Av1BlockGeometry.TxHeight(sqr));

            var sqrUp = Av1BlockGeometry.TxSizeSqrUp(size);
            Assert.Equal(Math.Max(w, h), Av1BlockGeometry.TxWidth(sqrUp));

            var adjusted = Av1BlockGeometry.AdjustedTxSize(size);
            Assert.Equal(Math.Min(w, 32), Av1BlockGeometry.TxWidth(adjusted));
            Assert.Equal(Math.Min(h, 32), Av1BlockGeometry.TxHeight(adjusted));
        }
    }

    [Fact]
    [DisplayName("块尺寸分组与规范抽样一致")]
    public void SizeGroupSpotChecks()
    {
        Assert.Equal(0, Av1BlockGeometry.SizeGroup(Av1BlockSize.Block4x4));
        Assert.Equal(1, Av1BlockGeometry.SizeGroup(Av1BlockSize.Block8x8));
        Assert.Equal(2, Av1BlockGeometry.SizeGroup(Av1BlockSize.Block16x16));
        Assert.Equal(3, Av1BlockGeometry.SizeGroup(Av1BlockSize.Block32x32));
        Assert.Equal(3, Av1BlockGeometry.SizeGroup(Av1BlockSize.Block128x128));
        Assert.Equal(0, Av1BlockGeometry.SizeGroup(Av1BlockSize.Block4x16));
        Assert.Equal(2, Av1BlockGeometry.SizeGroup(Av1BlockSize.Block16x64));
    }

    [Fact]
    [DisplayName("方向帧内预测导数表与滤波抽头表抽样一致")]
    public void PredictionTablesSpotChecks()
    {
        Assert.Equal(90, Av1BlockGeometry.DrIntraDerivativeCount);
        Assert.Equal(0, Av1BlockGeometry.DrIntraDerivative(0));
        Assert.Equal(1023, Av1BlockGeometry.DrIntraDerivative(3));
        Assert.Equal(547, Av1BlockGeometry.DrIntraDerivative(6));
        Assert.Equal(3, Av1BlockGeometry.DrIntraDerivative(87));
        Assert.Throws<ArgumentOutOfRangeException>(() => Av1BlockGeometry.DrIntraDerivative(90));

        Assert.Equal(-6, Av1BlockGeometry.IntraFilterTap(0, 0, 0));
        Assert.Equal(10, Av1BlockGeometry.IntraFilterTap(0, 0, 1));
        Assert.Equal(12, Av1BlockGeometry.IntraFilterTap(0, 0, 5));
        Assert.Equal(-12, Av1BlockGeometry.IntraFilterTap(4, 0, 0));
        Assert.Equal(9, Av1BlockGeometry.IntraFilterTap(4, 7, 6));
    }
}
