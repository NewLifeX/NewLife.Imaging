using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 块尺寸（对应规范 BLOCK_SIZES 枚举顺序）</summary>
internal enum Av1BlockSize
{
    /// <summary>4×4</summary>
    Block4x4 = 0,
    /// <summary>4×8</summary>
    Block4x8 = 1,
    /// <summary>8×4</summary>
    Block8x4 = 2,
    /// <summary>8×8</summary>
    Block8x8 = 3,
    /// <summary>8×16</summary>
    Block8x16 = 4,
    /// <summary>16×8</summary>
    Block16x8 = 5,
    /// <summary>16×16</summary>
    Block16x16 = 6,
    /// <summary>16×32</summary>
    Block16x32 = 7,
    /// <summary>32×16</summary>
    Block32x16 = 8,
    /// <summary>32×32</summary>
    Block32x32 = 9,
    /// <summary>32×64</summary>
    Block32x64 = 10,
    /// <summary>64×32</summary>
    Block64x32 = 11,
    /// <summary>64×64</summary>
    Block64x64 = 12,
    /// <summary>64×128</summary>
    Block64x128 = 13,
    /// <summary>128×64</summary>
    Block128x64 = 14,
    /// <summary>128×128</summary>
    Block128x128 = 15,
    /// <summary>4×16</summary>
    Block4x16 = 16,
    /// <summary>16×4</summary>
    Block16x4 = 17,
    /// <summary>8×32</summary>
    Block8x32 = 18,
    /// <summary>32×8</summary>
    Block32x8 = 19,
    /// <summary>16×64</summary>
    Block16x64 = 20,
    /// <summary>64×16</summary>
    Block64x16 = 21,
}

/// <summary>AV1 变换尺寸（对应规范 TX_SIZES_ALL 枚举顺序）</summary>
internal enum Av1TxSize
{
    /// <summary>4×4</summary>
    Tx4x4 = 0,
    /// <summary>8×8</summary>
    Tx8x8 = 1,
    /// <summary>16×16</summary>
    Tx16x16 = 2,
    /// <summary>32×32</summary>
    Tx32x32 = 3,
    /// <summary>64×64</summary>
    Tx64x64 = 4,
    /// <summary>4×8</summary>
    Tx4x8 = 5,
    /// <summary>8×4</summary>
    Tx8x4 = 6,
    /// <summary>8×16</summary>
    Tx8x16 = 7,
    /// <summary>16×8</summary>
    Tx16x8 = 8,
    /// <summary>16×32</summary>
    Tx16x32 = 9,
    /// <summary>32×16</summary>
    Tx32x16 = 10,
    /// <summary>32×64</summary>
    Tx32x64 = 11,
    /// <summary>64×32</summary>
    Tx64x32 = 12,
    /// <summary>4×16</summary>
    Tx4x16 = 13,
    /// <summary>16×4</summary>
    Tx16x4 = 14,
    /// <summary>8×32</summary>
    Tx8x32 = 15,
    /// <summary>32×8</summary>
    Tx32x8 = 16,
    /// <summary>16×64</summary>
    Tx16x64 = 17,
    /// <summary>64×16</summary>
    Tx64x16 = 18,
}

/// <summary>AV1 分区类型（对应规范 PARTITION_TYPES 枚举顺序）</summary>
internal enum Av1PartitionType
{
    /// <summary>不分区</summary>
    None = 0,
    /// <summary>水平二分</summary>
    Horz = 1,
    /// <summary>垂直二分</summary>
    Vert = 2,
    /// <summary>四分</summary>
    Split = 3,
    /// <summary>水平不对称（上大）</summary>
    HorzA = 4,
    /// <summary>水平不对称（下大）</summary>
    HorzB = 5,
    /// <summary>垂直不对称（左大）</summary>
    VertA = 6,
    /// <summary>垂直不对称（右大）</summary>
    VertB = 7,
    /// <summary>水平四分</summary>
    Horz4 = 8,
    /// <summary>垂直四分</summary>
    Vert4 = 9,
}

/// <summary>AV1 块/变换尺寸的几何换算表（对应规范「Conversion tables」）</summary>
/// <remarks>表值全部照抄 AV1 规范，不做推导改写；索引使用本类型的块尺寸与变换尺寸枚举。</remarks>
internal static class Av1BlockGeometry
{
    /// <summary>块尺寸个数</summary>
    public const Int32 BlockSizeCount = 22;

    /// <summary>变换尺寸个数</summary>
    public const Int32 TxSizeCount = 19;

    /// <summary>分区类型个数</summary>
    public const Int32 PartitionTypeCount = 10;

    private static readonly Byte[] _miWidthLog2 =
    [
        0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 5, 0, 2, 1, 3, 2, 4,
    ];

    private static readonly Byte[] _miHeightLog2 =
    [
        0, 1, 0, 1, 2, 1, 2, 3, 2, 3, 4, 3, 4, 5, 4, 5, 2, 0, 3, 1, 4, 2,
    ];

    private static readonly Byte[] _num4x4Wide =
    [
        1, 1, 2, 2, 2, 4, 4, 4, 8, 8, 8, 16, 16, 16, 32, 32, 1, 4, 2, 8, 4, 16,
    ];

    private static readonly Byte[] _num4x4High =
    [
        1, 2, 1, 2, 4, 2, 4, 8, 4, 8, 16, 8, 16, 32, 16, 32, 4, 1, 8, 2, 16, 4,
    ];

    private static readonly Byte[] _sizeGroup =
    [
        0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 0, 0, 1, 1, 2, 2,
    ];

    private static readonly Av1TxSize[] _maxTxSizeRect =
    [
        Av1TxSize.Tx4x4, Av1TxSize.Tx4x8, Av1TxSize.Tx8x4, Av1TxSize.Tx8x8,
        Av1TxSize.Tx8x16, Av1TxSize.Tx16x8, Av1TxSize.Tx16x16, Av1TxSize.Tx16x32,
        Av1TxSize.Tx32x16, Av1TxSize.Tx32x32, Av1TxSize.Tx32x64, Av1TxSize.Tx64x32,
        Av1TxSize.Tx64x64, Av1TxSize.Tx64x64, Av1TxSize.Tx64x64, Av1TxSize.Tx64x64,
        Av1TxSize.Tx4x16, Av1TxSize.Tx16x4, Av1TxSize.Tx8x32, Av1TxSize.Tx32x8,
        Av1TxSize.Tx16x64, Av1TxSize.Tx64x16,
    ];

    private static readonly Byte[] _partitionSubsize =
    [
        // PARTITION_NONE
        0, 255, 255, 3, 255, 255, 6, 255, 255, 9, 255, 255, 12, 255, 255, 15, 255, 255, 255, 255, 255, 255,
        // PARTITION_HORZ
        255, 255, 255, 2, 255, 255, 5, 255, 255, 8, 255, 255, 11, 255, 255, 14, 255, 255, 255, 255, 255, 255,
        // PARTITION_VERT
        255, 255, 255, 1, 255, 255, 4, 255, 255, 7, 255, 255, 10, 255, 255, 13, 255, 255, 255, 255, 255, 255,
        // PARTITION_SPLIT
        255, 255, 255, 0, 255, 255, 3, 255, 255, 6, 255, 255, 9, 255, 255, 12, 255, 255, 255, 255, 255, 255,
        // PARTITION_HORZ_A
        255, 255, 255, 2, 255, 255, 5, 255, 255, 8, 255, 255, 11, 255, 255, 14, 255, 255, 255, 255, 255, 255,
        // PARTITION_HORZ_B
        255, 255, 255, 2, 255, 255, 5, 255, 255, 8, 255, 255, 11, 255, 255, 14, 255, 255, 255, 255, 255, 255,
        // PARTITION_VERT_A
        255, 255, 255, 1, 255, 255, 4, 255, 255, 7, 255, 255, 10, 255, 255, 13, 255, 255, 255, 255, 255, 255,
        // PARTITION_VERT_B
        255, 255, 255, 1, 255, 255, 4, 255, 255, 7, 255, 255, 10, 255, 255, 13, 255, 255, 255, 255, 255, 255,
        // PARTITION_HORZ_4
        255, 255, 255, 255, 255, 255, 17, 255, 255, 19, 255, 255, 21, 255, 255, 255, 255, 255, 255, 255, 255, 255,
        // PARTITION_VERT_4
        255, 255, 255, 255, 255, 255, 16, 255, 255, 18, 255, 255, 20, 255, 255, 255, 255, 255, 255, 255, 255, 255,
    ];

    private static readonly Byte[] _txWidth =
    [
        4, 8, 16, 32, 64, 4, 8, 8, 16, 16, 32, 32, 64, 4, 16, 8, 32, 16, 64,
    ];

    private static readonly Byte[] _txHeight =
    [
        4, 8, 16, 32, 64, 8, 4, 16, 8, 32, 16, 64, 32, 16, 4, 32, 8, 64, 16,
    ];

    private static readonly Av1TxSize[] _txSizeSqr =
    [
        Av1TxSize.Tx4x4, Av1TxSize.Tx8x8, Av1TxSize.Tx16x16, Av1TxSize.Tx32x32, Av1TxSize.Tx64x64,
        Av1TxSize.Tx4x4, Av1TxSize.Tx4x4, Av1TxSize.Tx8x8, Av1TxSize.Tx8x8,
        Av1TxSize.Tx16x16, Av1TxSize.Tx16x16, Av1TxSize.Tx32x32, Av1TxSize.Tx32x32,
        Av1TxSize.Tx4x4, Av1TxSize.Tx4x4, Av1TxSize.Tx8x8, Av1TxSize.Tx8x8,
        Av1TxSize.Tx16x16, Av1TxSize.Tx16x16,
    ];

    private static readonly Av1TxSize[] _txSizeSqrUp =
    [
        Av1TxSize.Tx4x4, Av1TxSize.Tx8x8, Av1TxSize.Tx16x16, Av1TxSize.Tx32x32, Av1TxSize.Tx64x64,
        Av1TxSize.Tx8x8, Av1TxSize.Tx8x8, Av1TxSize.Tx16x16, Av1TxSize.Tx16x16,
        Av1TxSize.Tx32x32, Av1TxSize.Tx32x32, Av1TxSize.Tx64x64, Av1TxSize.Tx64x64,
        Av1TxSize.Tx16x16, Av1TxSize.Tx16x16, Av1TxSize.Tx32x32, Av1TxSize.Tx32x32,
        Av1TxSize.Tx64x64, Av1TxSize.Tx64x64,
    ];

    private static readonly Av1TxSize[] _adjustedTxSize =
    [
        Av1TxSize.Tx4x4, Av1TxSize.Tx8x8, Av1TxSize.Tx16x16, Av1TxSize.Tx32x32, Av1TxSize.Tx32x32,
        Av1TxSize.Tx4x8, Av1TxSize.Tx8x4, Av1TxSize.Tx8x16, Av1TxSize.Tx16x8,
        Av1TxSize.Tx16x32, Av1TxSize.Tx32x16, Av1TxSize.Tx32x32, Av1TxSize.Tx32x32,
        Av1TxSize.Tx4x16, Av1TxSize.Tx16x4, Av1TxSize.Tx8x32, Av1TxSize.Tx32x8,
        Av1TxSize.Tx16x32, Av1TxSize.Tx32x16,
    ];

    private static readonly UInt16[] _drIntraDerivative =
    [
        0, 0, 0, 1023, 0, 0, 547, 0, 0, 372, 0, 0, 0, 0, 273, 0, 0, 215, 0, 0, 178, 0, 0, 151,
        0, 0, 132, 0, 0, 116, 0, 0, 102, 0, 0, 0, 90, 0, 0, 80, 0, 0, 71, 0, 0, 64, 0, 0,
        57, 0, 0, 51, 0, 0, 45, 0, 0, 0, 40, 0, 0, 35, 0, 0, 31, 0, 0, 27, 0, 0, 23, 0,
        0, 19, 0, 0, 15, 0, 0, 0, 0, 11, 0, 0, 7, 0, 0, 3, 0, 0,
    ];

    private static readonly SByte[] _intraFilterTaps =
    [
        -6, 10, 0, 0, 0, 12, 0,
        -5, 2, 10, 0, 0, 9, 0,
        -3, 1, 1, 10, 0, 7, 0,
        -3, 1, 1, 2, 10, 5, 0,
        -4, 6, 0, 0, 0, 2, 12,
        -3, 2, 6, 0, 0, 2, 9,
        -3, 2, 2, 6, 0, 2, 7,
        -3, 1, 2, 2, 6, 3, 5,

        -10, 16, 0, 0, 0, 10, 0,
        -6, 0, 16, 0, 0, 6, 0,
        -4, 0, 0, 16, 0, 4, 0,
        -2, 0, 0, 0, 16, 2, 0,
        -10, 16, 0, 0, 0, 0, 10,
        -6, 0, 16, 0, 0, 0, 6,
        -4, 0, 0, 16, 0, 0, 4,
        -2, 0, 0, 0, 16, 0, 2,

        -8, 8, 0, 0, 0, 16, 0,
        -8, 0, 8, 0, 0, 16, 0,
        -8, 0, 0, 8, 0, 16, 0,
        -8, 0, 0, 0, 8, 16, 0,
        -4, 4, 0, 0, 0, 0, 16,
        -4, 0, 4, 0, 0, 0, 16,
        -4, 0, 0, 4, 0, 0, 16,
        -4, 0, 0, 0, 4, 0, 16,

        -2, 8, 0, 0, 0, 10, 0,
        -1, 3, 8, 0, 0, 6, 0,
        -1, 2, 3, 8, 0, 4, 0,
        0, 1, 2, 3, 8, 2, 0,
        -1, 4, 0, 0, 0, 3, 10,
        -1, 3, 4, 0, 0, 4, 6,
        -1, 2, 3, 4, 0, 4, 4,
        -1, 2, 2, 3, 4, 3, 3,

        -12, 14, 0, 0, 0, 14, 0,
        -10, 0, 14, 0, 0, 12, 0,
        -9, 0, 0, 14, 0, 11, 0,
        -8, 0, 0, 0, 14, 10, 0,
        -10, 12, 0, 0, 0, 0, 14,
        -9, 1, 12, 0, 0, 0, 12,
        -8, 0, 0, 12, 0, 1, 11,
        -7, 0, 0, 1, 12, 1, 9,
    ];

    /// <summary>块宽在 4 样本单位下的以 2 为底对数</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>对数值</returns>
    public static Int32 MiWidthLog2(Av1BlockSize size) => _miWidthLog2[(Int32)size];

    /// <summary>块高在 4 样本单位下的以 2 为底对数</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>对数值</returns>
    public static Int32 MiHeightLog2(Av1BlockSize size) => _miHeightLog2[(Int32)size];

    /// <summary>块宽（4 样本单位）</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>4 样本块个数</returns>
    public static Int32 Num4x4BlocksWide(Av1BlockSize size) => _num4x4Wide[(Int32)size];

    /// <summary>块高（4 样本单位）</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>4 样本块个数</returns>
    public static Int32 Num4x4BlocksHigh(Av1BlockSize size) => _num4x4High[(Int32)size];

    /// <summary>块宽（样本单位）</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>宽度</returns>
    public static Int32 BlockWidth(Av1BlockSize size) => 4 * _num4x4Wide[(Int32)size];

    /// <summary>块高（样本单位）</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>高度</returns>
    public static Int32 BlockHeight(Av1BlockSize size) => 4 * _num4x4High[(Int32)size];

    /// <summary>帧内语法使用的块尺寸分组</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>分组 0~3</returns>
    public static Int32 SizeGroup(Av1BlockSize size) => _sizeGroup[(Int32)size];

    /// <summary>该块可用的最大变换尺寸（矩形）</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>变换尺寸</returns>
    public static Av1TxSize MaxTxSizeRect(Av1BlockSize size) => _maxTxSizeRect[(Int32)size];

    /// <summary>分区产生的子块尺寸（不同尺寸时取较大者）</summary>
    /// <param name="partition">分区类型</param>
    /// <param name="size">方块的块尺寸</param>
    /// <returns>子块尺寸；该组合非法时返回 <c>null</c></returns>
    public static Av1BlockSize? PartitionSubsize(Av1PartitionType partition, Av1BlockSize size)
    {
        var value = _partitionSubsize[(Int32)partition * BlockSizeCount + (Int32)size];

        return value == 255 ? null : (Av1BlockSize)value;
    }

    /// <summary>变换块宽</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>宽度</returns>
    public static Int32 TxWidth(Av1TxSize size) => _txWidth[(Int32)size];

    /// <summary>变换块高</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>高度</returns>
    public static Int32 TxHeight(Av1TxSize size) => _txHeight[(Int32)size];

    /// <summary>变换块宽的对数</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>以 2 为底的对数</returns>
    public static Int32 TxWidthLog2(Av1TxSize size) => FloorLog2(_txWidth[(Int32)size]);

    /// <summary>变换块高的对数</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>以 2 为底的对数</returns>
    public static Int32 TxHeightLog2(Av1TxSize size) => FloorLog2(_txHeight[(Int32)size]);

    /// <summary>变换尺寸对应的最小外接正方形变换尺寸</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>正方形变换尺寸</returns>
    public static Av1TxSize TxSizeSqr(Av1TxSize size) => _txSizeSqr[(Int32)size];

    /// <summary>变换尺寸对应的最小上界正方形变换尺寸</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>正方形变换尺寸</returns>
    public static Av1TxSize TxSizeSqrUp(Av1TxSize size) => _txSizeSqrUp[(Int32)size];

    /// <summary>系数解码用的调整后变换尺寸（边长上限 32）</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>调整后的变换尺寸</returns>
    public static Av1TxSize AdjustedTxSize(Av1TxSize size) => _adjustedTxSize[(Int32)size];

    /// <summary>方向帧内预测的导数缩放表（角度 0~89）</summary>
    /// <param name="angle">角度</param>
    /// <returns>导数缩放值</returns>
    public static Int32 DrIntraDerivative(Int32 angle)
    {
        if (angle < 0 || angle >= _drIntraDerivative.Length) throw new ArgumentOutOfRangeException(nameof(angle));

        return _drIntraDerivative[angle];
    }

    /// <summary>方向帧内预测导数表长度</summary>
    public static Int32 DrIntraDerivativeCount => _drIntraDerivative.Length;

    /// <summary>滤波帧内预测的 7 抽头系数</summary>
    /// <param name="mode">滤波帧内模式 0~4</param>
    /// <param name="filter">滤波编号 0~7</param>
    /// <param name="tap">抽头 0~6</param>
    /// <returns>系数</returns>
    public static Int32 IntraFilterTap(Int32 mode, Int32 filter, Int32 tap)
    {
        if (mode < 0 || mode >= 5) throw new ArgumentOutOfRangeException(nameof(mode));
        if (filter < 0 || filter >= 8) throw new ArgumentOutOfRangeException(nameof(filter));
        if (tap < 0 || tap >= 7) throw new ArgumentOutOfRangeException(nameof(tap));

        return _intraFilterTaps[(mode * 8 + filter) * 7 + tap];
    }

    private static Int32 FloorLog2(Int32 value)
    {
        var result = 0;
        while (value >= 2)
        {
            value >>= 1;
            result++;
        }

        return result;
    }
}
