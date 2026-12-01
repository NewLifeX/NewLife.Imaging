namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 帧内块级语法所需的附加查表（对应规范「Conversion tables」与系数上下文表）</summary>
/// <remarks>表值照抄 AV1 规范，不做推导改写；索引语义写在每个成员上。</remarks>
internal static class Av1AdditionalTables
{
    /// <summary>最大变换深度，索引为块尺寸</summary>
    private static readonly Byte[] _maxTxDepth =
    [
        0, 1, 1, 1,
        2, 2, 2, 3,
        3, 3, 4, 4,
        4, 4, 4, 4,
        2, 2, 3, 3,
        4, 4,
    ];

    /// <summary>变换切分后的子变换尺寸，索引为变换尺寸</summary>
    private static readonly Av1TxSize[] _splitTxSize =
    [
        Av1TxSize.Tx4x4, Av1TxSize.Tx4x4, Av1TxSize.Tx8x8, Av1TxSize.Tx16x16, Av1TxSize.Tx32x32,
        Av1TxSize.Tx4x4, Av1TxSize.Tx4x4, Av1TxSize.Tx8x8, Av1TxSize.Tx8x8,
        Av1TxSize.Tx16x16, Av1TxSize.Tx16x16, Av1TxSize.Tx32x32, Av1TxSize.Tx32x32,
        Av1TxSize.Tx4x8, Av1TxSize.Tx8x4, Av1TxSize.Tx8x16, Av1TxSize.Tx16x8,
        Av1TxSize.Tx16x32, Av1TxSize.Tx32x16,
    ];

    /// <summary>色度残差块尺寸：索引为 [块尺寸][subX * 2 + subY]，-1 表示该组合不合法</summary>
    private static readonly SByte[] _subsampledSize =
    [
        // BLOCK_4X4
        0, 0, 0, 0,
        // BLOCK_4X8
        1, 0, -1, 0,
        // BLOCK_8X4
        2, -1, 0, 0,
        // BLOCK_8X8
        3, 2, 1, 0,
        // BLOCK_8X16
        4, 3, -1, 1,
        // BLOCK_16X8
        5, -1, 3, 2,
        // BLOCK_16X16
        6, 5, 4, 3,
        // BLOCK_16X32
        7, 6, -1, 4,
        // BLOCK_32X16
        8, -1, 6, 5,
        // BLOCK_32X32
        9, 8, 7, 6,
        // BLOCK_32X64
        10, 9, -1, 7,
        // BLOCK_64X32
        11, -1, 9, 8,
        // BLOCK_64X64
        12, 11, 10, 9,
        // BLOCK_64X128
        13, 12, -1, 10,
        // BLOCK_128X64
        14, -1, 12, 11,
        // BLOCK_128X128
        15, 14, 13, 12,
        // BLOCK_4X16
        16, 1, -1, 1,
        // BLOCK_16X4
        17, -1, 2, 2,
        // BLOCK_8X32
        18, 4, -1, 16,
        // BLOCK_32X8
        19, -1, 5, 5,
        // BLOCK_16X64
        20, 7, -1, 18,
        // BLOCK_64X16
        21, -1, 8, 8,
    ];

    /// <summary>帧内模式上下文映射，索引为帧内模式</summary>
    private static readonly Byte[] _intraModeContext = [0, 1, 2, 3, 4, 4, 4, 4, 3, 0, 1, 2, 0];

    /// <summary>色度帧内模式对应的变换类型，索引为色度帧内模式</summary>
    private static readonly Av1TxType[] _modeToTxfm =
    [
        Av1TxType.DctDct, Av1TxType.AdstDct, Av1TxType.DctAdst, Av1TxType.DctDct, Av1TxType.AdstAdst,
        Av1TxType.AdstDct, Av1TxType.DctAdst, Av1TxType.DctAdst, Av1TxType.AdstDct,
        Av1TxType.AdstAdst, Av1TxType.AdstDct, Av1TxType.DctAdst, Av1TxType.AdstAdst, Av1TxType.DctDct,
    ];

    /// <summary>帧内变换集合 1 的逆索引表</summary>
    private static readonly Av1TxType[] _txTypeIntraInvSet1 =
    [
        Av1TxType.Idtx, Av1TxType.DctDct, Av1TxType.VDct, Av1TxType.HDct,
        Av1TxType.AdstAdst, Av1TxType.AdstDct, Av1TxType.DctAdst,
    ];

    /// <summary>帧内变换集合 2 的逆索引表</summary>
    private static readonly Av1TxType[] _txTypeIntraInvSet2 =
    [
        Av1TxType.Idtx, Av1TxType.DctDct, Av1TxType.AdstAdst, Av1TxType.AdstDct, Av1TxType.DctAdst,
    ];

    /// <summary>帧内变换集合允许的变换类型位图：[集合][变换类型]，集合 0/1/2 对应 DCTONLY/INTRA_1/INTRA_2</summary>
    private static readonly Boolean[] _txTypeInSetIntra =
    [
        true, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false,
        true, true, true, true, false, false, false, false, false, true, true, true, false, false, false, false,
        true, true, true, true, false, false, false, false, false, true, false, false, false, false, false, false,
    ];

    /// <summary>滤波帧内模式对应的帧内方向，索引为滤波帧内模式</summary>
    private static readonly Byte[] _filterIntraModeToIntraDir = [0, 1, 2, 6, 0];

    /// <summary>coeff_base 的行列上下文偏移：索引 [变换尺寸][Min(row,4)][Min(col,4)]，按 25 个一行存放</summary>
    private static readonly Byte[] _coeffBaseCtxOffset =
    [
        0, 1, 6, 6, 0, 1, 6, 6, 21, 0, 6, 6, 21, 21, 0, 6, 21, 21, 21, 0, 0, 0, 0, 0, 0,
        0, 1, 6, 6, 21, 1, 6, 6, 21, 21, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 1, 6, 6, 21, 1, 6, 6, 21, 21, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 1, 6, 6, 21, 1, 6, 6, 21, 21, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 1, 6, 6, 21, 1, 6, 6, 21, 21, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 11, 11, 11, 0, 11, 11, 11, 11, 0, 6, 6, 21, 21, 0, 6, 21, 21, 21, 0, 21, 21, 21, 21, 0,
        0, 16, 6, 6, 21, 16, 16, 6, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21, 0, 0, 0, 0, 0,
        0, 11, 11, 11, 11, 11, 11, 11, 11, 11, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 16, 6, 6, 21, 16, 16, 6, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21,
        0, 11, 11, 11, 11, 11, 11, 11, 11, 11, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 16, 6, 6, 21, 16, 16, 6, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21,
        0, 11, 11, 11, 11, 11, 11, 11, 11, 11, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 16, 6, 6, 21, 16, 16, 6, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21,
        0, 11, 11, 11, 0, 11, 11, 11, 11, 0, 6, 6, 21, 21, 0, 6, 21, 21, 21, 0, 21, 21, 21, 21, 0,
        0, 16, 6, 6, 21, 16, 16, 6, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21, 0, 0, 0, 0, 0,
        0, 11, 11, 11, 11, 11, 11, 11, 11, 11, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 16, 6, 6, 21, 16, 16, 6, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21,
        0, 11, 11, 11, 11, 11, 11, 11, 11, 11, 6, 6, 21, 21, 21, 6, 21, 21, 21, 21, 21, 21, 21, 21, 21,
        0, 16, 6, 6, 21, 16, 16, 6, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21, 16, 16, 21, 21, 21,
    ];

    /// <summary>一维变换的 coeff_base 上下文偏移，索引为 Min(位置,2)</summary>
    private static readonly Byte[] _coeffBasePosCtxOffset = [26, 31, 36];

    /// <summary>coeff_base 的邻域偏移：索引 [变换类][邻域序号][行/列]</summary>
    private static readonly SByte[] _sigRefDiffOffset =
    [
        0, 1, 1, 0, 1, 1, 0, 2, 2, 0,
        0, 1, 1, 0, 0, 2, 0, 3, 0, 4,
        0, 1, 1, 0, 2, 0, 3, 0, 4, 0,
    ];

    /// <summary>coeff_br 的邻域偏移：索引 [变换类][邻域序号][行/列]</summary>
    private static readonly SByte[] _magRefOffset =
    [
        0, 1, 1, 0, 1, 1,
        0, 1, 1, 0, 0, 2,
        0, 1, 1, 0, 2, 0,
    ];

    /// <summary>取最大变换深度</summary>
    /// <param name="size">块尺寸</param>
    /// <returns>深度</returns>
    public static Int32 MaxTxDepth(Av1BlockSize size) => _maxTxDepth[(Int32)size];

    /// <summary>取变换切分后的子尺寸</summary>
    /// <param name="size">变换尺寸</param>
    /// <returns>子变换尺寸</returns>
    public static Av1TxSize SplitTxSize(Av1TxSize size) => _splitTxSize[(Int32)size];

    /// <summary>取平面残差块尺寸</summary>
    /// <param name="size">块尺寸</param>
    /// <param name="subX">水平子采样</param>
    /// <param name="subY">垂直子采样</param>
    /// <returns>残差块尺寸</returns>
    public static Av1BlockSize PlaneResidualSize(Av1BlockSize size, Int32 subX, Int32 subY)
    {
        var value = _subsampledSize[(Int32)size * 4 + subX * 2 + subY];
        if (value < 0) throw new InvalidDataException("AV1 色度残差块尺寸组合不合法。");

        return (Av1BlockSize)value;
    }

    /// <summary>帧内模式上下文</summary>
    /// <param name="mode">帧内模式</param>
    /// <returns>0~4</returns>
    public static Int32 IntraModeContext(Int32 mode) => _intraModeContext[mode];

    /// <summary>色度帧内模式对应的变换类型</summary>
    /// <param name="mode">色度帧内模式</param>
    /// <returns>变换类型</returns>
    public static Av1TxType ModeToTxfm(Int32 mode) => _modeToTxfm[mode];

    /// <summary>帧内变换集合的逆索引表</summary>
    /// <param name="set">变换集合：1 或 2</param>
    /// <param name="index">码流索引</param>
    /// <returns>变换类型</returns>
    public static Av1TxType IntraTxTypeFromInvSet(Int32 set, Int32 index) => set == 1 ? _txTypeIntraInvSet1[index] : _txTypeIntraInvSet2[index];

    /// <summary>判断变换类型是否属于帧内变换集合</summary>
    /// <param name="set">变换集合 0/1/2</param>
    /// <param name="txType">变换类型</param>
    /// <returns>属于时返回 true</returns>
    public static Boolean IsTxTypeInIntraSet(Int32 set, Av1TxType txType) => _txTypeInSetIntra[set * 16 + (Int32)txType];

    /// <summary>滤波帧内模式对应的帧内方向</summary>
    /// <param name="mode">滤波帧内模式</param>
    /// <returns>帧内模式</returns>
    public static Int32 FilterIntraModeToIntraDir(Int32 mode) => _filterIntraModeToIntraDir[mode];

    /// <summary>coeff_base 的行列上下文偏移</summary>
    /// <param name="txSize">变换尺寸</param>
    /// <param name="row">行，已截断到 4</param>
    /// <param name="col">列，已截断到 4</param>
    /// <returns>上下文偏移</returns>
    public static Int32 CoeffBaseCtxOffset(Av1TxSize txSize, Int32 row, Int32 col) => _coeffBaseCtxOffset[(Int32)txSize * 25 + row * 5 + col];

    /// <summary>一维变换的 coeff_base 上下文偏移</summary>
    /// <param name="index">位置索引，已截断到 2</param>
    /// <returns>上下文偏移</returns>
    public static Int32 CoeffBasePosCtxOffset(Int32 index) => _coeffBasePosCtxOffset[index];

    /// <summary>coeff_base 邻域偏移</summary>
    /// <param name="txClass">变换类</param>
    /// <param name="index">邻域序号</param>
    /// <param name="component">0 行、1 列</param>
    /// <returns>偏移量</returns>
    public static Int32 SigRefDiffOffset(Int32 txClass, Int32 index, Int32 component) => _sigRefDiffOffset[(txClass * 5 + index) * 2 + component];

    /// <summary>coeff_br 邻域偏移</summary>
    /// <param name="txClass">变换类</param>
    /// <param name="index">邻域序号</param>
    /// <param name="component">0 行、1 列</param>
    /// <returns>偏移量</returns>
    public static Int32 MagRefOffset(Int32 txClass, Int32 index, Int32 component) => _magRefOffset[(txClass * 3 + index) * 2 + component];
}
