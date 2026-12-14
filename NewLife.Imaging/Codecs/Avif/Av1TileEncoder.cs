using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 帧内瓦片编码器（对应规范 5.11.4 解码语法的逆过程）</summary>
/// <remarks>
/// 面向最小合法码流：reduced_still_picture_header、单瓦片、无分段、无 CDEF/增量 Q、DC 预测、DCT_DCT。
/// 按解码顺序把每个超级块的分区、模式、变换、系数符号串成 <see cref="Av1SymbolEncoder"/> 的输入，
/// 与 <see cref="Av1TileDecoder"/> 的上下文推导保持对称。覆盖率受限于该最小配置，供纯托管 AVIF 编码闭环。
/// </remarks>
internal sealed partial class Av1TileEncoder
{
    #region 常量
    private const Int32 MiSizeSamples = 4;
    private const Int32 MaxAngleDelta = 3;
    private const Int32 SigCoefContexts = 42;
    private const Int32 NumBaseLevels = 2;
    private const Int32 CoeffBaseRange = 12;
    private const Int32 BrCdfSize = 4;
    private const Int32 PlaneCount = 3;
    #endregion

    #region CDF 编号
    /// <summary>CDF 数组编号，与 <see cref="Av1TileDecoder"/> 一致</summary>
    private enum CdfId
    {
        PartitionW8,
        PartitionW16,
        PartitionW32,
        PartitionW64,
        PartitionW128,
        Skip,
        IntraYMode,
        UvModeCflAllowed,
        UvModeCflNotAllowed,
        AngleDelta,
        CflSign,
        CflAlpha,
        FilterIntra,
        FilterIntraMode,
        TxfmSplit,
        Tx8x8,
        Tx16x16,
        Tx32x32,
        Tx64x64,
        IntraTxTypeSet1,
        IntraTxTypeSet2,
        DeltaQ,
        DeltaLf,
        SegmentId,
        UseWiener,
        UseSgrproj,
        RestorationType,
        TxbSkip,
        EobPt16,
        EobPt32,
        EobPt64,
        EobPt128,
        EobPt256,
        EobPt512,
        EobPt1024,
        EobExtra,
        DcSign,
        CoeffBase,
        CoeffBaseEob,
        CoeffBr,
    }

    private const Int32 CdfCount = (Int32)CdfId.CoeffBr + 1;

    private static readonly Int32[] _widths =
    [
        5, 11, 11, 11, 9,
        3, 14, 15, 14, 8, 9, 17, 3, 6, 3, 3, 4, 4, 4, 8, 6,
        5, 5, 9, 3, 3, 4,
        3, 6, 7, 8, 9, 10, 11, 12, 3, 3, 5, 4, 5,
    ];

    private static readonly Int32[] _rowsPerQContext =
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        65, 4, 4, 4, 4, 4, 2, 2, 90, 6, 420, 40, 210,
    ];

    private static readonly UInt16[][] _defaults = BuildDefaults();
    #endregion

    #region 字段
    private readonly Int32 _width;
    private readonly Int32 _height;
    private readonly Int32 _bitDepth;
    private readonly Int32 _baseQIndex;
    private readonly Av1SequenceInfo _sequence;
    private readonly Av1FrameInfo _frame;

    // 输入平面（源像素，尺寸对齐到模式信息的样本网格）
    private readonly Int32[][] _source;

    // 重建平面（预测 + 残差，供后续块预测引用）
    private readonly Int32[][] _recon;
    private readonly Int32[] _planeWidths = new Int32[PlaneCount];
    private readonly Int32[] _planeHeights = new Int32[PlaneCount];

    private readonly List<(UInt16[] Cdf, Int32 Offset, Int32 Width, Int32 Symbol, Boolean Adapt)> _symbols = [];
    private readonly UInt16[][] _cdf;

    // 块级上下文（与解码器同构）
    private readonly Int32[] _miSizes;
    private readonly Int32[] _yModes;
    private readonly Int32[] _uvModes;
    private readonly Boolean[] _skips;
    private readonly Av1TxSize[] _interTxSizes;
    private readonly Boolean[][] _blockDecoded;

    private readonly Int32[][] _aboveLevel = new Int32[PlaneCount][];
    private readonly Int32[][] _leftLevel = new Int32[PlaneCount][];
    private readonly Int32[][] _aboveDc = new Int32[PlaneCount][];
    private readonly Int32[][] _leftDc = new Int32[PlaneCount][];

    private Int32 _miRowStart;
    private Int32 _miRowEnd;
    private Int32 _miColStart;
    private Int32 _miColEnd;

    private Int32 _miRow;
    private Int32 _miCol;
    private Av1BlockSize _miSize;
    private Boolean _hasChroma;
    private Boolean _availU;
    private Boolean _availL;
    private Boolean _availUChroma;
    private Boolean _availLChroma;
    private Boolean _skip;
    private Boolean _readDeltas;
    private Av1TxSize _txSize;
    private Int32 _uvMode;
    private Int32 _selectedYMode = Av1IntraMode.DcPred;
    private Int32 _segmentId;
    private Int32 _planeTxType;
    private Int32[] _quant;

    private Boolean _exitOk;
    #endregion

    #region 构造
    /// <summary>创建瓦片编码器</summary>
    /// <param name="sequence">序列参数</param>
    /// <param name="frame">帧参数</param>
    /// <param name="source">源平面（每平面按行紧密排列）</param>
    /// <param name="planeWidths">各平面宽度</param>
    /// <param name="planeHeights">各平面高度</param>
    /// <param name="baseQIndex">基础量化索引</param>
    public Av1TileEncoder(Av1SequenceInfo sequence, Av1FrameInfo frame, Int32[][] source, Int32[] planeWidths, Int32[] planeHeights, Int32 baseQIndex)
    {
        _sequence = sequence ?? throw new ArgumentNullException(nameof(sequence));
        _frame = frame ?? throw new ArgumentNullException(nameof(frame));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _planeWidths = planeWidths;
        _planeHeights = planeHeights;
        _baseQIndex = baseQIndex;
        _bitDepth = sequence.BitDepth;
        _width = frame.FrameWidth;
        _height = frame.FrameHeight;

        var miCols = frame.MiCols;
        var miRows = frame.MiRows;
        _miSizes = new Int32[miCols * miRows];
        _yModes = new Int32[miCols * miRows];
        _uvModes = new Int32[miCols * miRows];
        _skips = new Boolean[miCols * miRows];
        _interTxSizes = new Av1TxSize[miCols * miRows];

        _recon = new Int32[PlaneCount][];
        for (var p = 0; p < PlaneCount; p++) _recon[p] = new Int32[Math.Max(1, planeWidths[p] * planeHeights[p])];

        var planes = source.Length;
        for (var p = 0; p < PlaneCount; p++)
        {
            _aboveLevel[p] = new Int32[miCols];
            _leftLevel[p] = new Int32[miRows];
            _aboveDc[p] = new Int32[miCols];
            _leftDc[p] = new Int32[miRows];
        }

        _blockDecoded = new Boolean[PlaneCount][];
        for (var p = 0; p < PlaneCount; p++) _blockDecoded[p] = new Boolean[miCols * miRows];

        _cdf = BuildCdfs(QContext(baseQIndex));
        _quant = new Int32[64 * 64];
    }
    #endregion

    /// <summary>退出码：瓦片符号流是否完整结束</summary>
    public Boolean ExitOk => _exitOk;

    #region 编码入口
    /// <summary>编码整帧（单瓦片）</summary>
    /// <returns>瓦片载荷字节</returns>
    public Byte[] EncodeTile()
    {
        _miRowStart = 0;
        _miRowEnd = _frame.MiRows;
        _miColStart = 0;
        _miColEnd = _frame.MiCols;

        var sbSize = _sequence.Use128SuperBlock ? Av1BlockSize.Block128x128 : Av1BlockSize.Block64x64;
        var sbSize4 = Av1BlockGeometry.Num4x4BlocksWide(sbSize);

        for (var i = 0; i < _miSizes.Length; i++)
        {
            _miSizes[i] = (Int32)Av1BlockSize.Block4x4;
            _interTxSizes[i] = Av1TxSize.Tx4x4;
        }

        for (var r = 0; r < _frame.MiRows; r += sbSize4)
        {
            ClearLeftContext();
            for (var c = 0; c < _frame.MiCols; c += sbSize4)
            {
                _readDeltas = false;
                EncodePartition(r, c, sbSize);
            }
        }

        var encoder = new Av1SymbolEncoder { DisableCdfUpdate = false };
        var length = encoder.WriteSymbols(_symbols);
        _exitOk = length > 0;

        return encoder.GetBytes(length).ToArray();
    }
    #endregion

    #region 分区与块
    private void EncodePartition(Int32 r, Int32 c, Av1BlockSize bSize)
    {
        if (r >= _frame.MiRows || c >= _frame.MiCols) return;

        var availU = IsInside(r - 1, c);
        var availL = IsInside(r, c - 1);
        var num4x4 = Av1BlockGeometry.Num4x4BlocksWide(bSize);
        var halfBlock4x4 = num4x4 >> 1;
        var hasRows = r + halfBlock4x4 < _frame.MiRows;
        var hasCols = c + halfBlock4x4 < _frame.MiCols;

        Av1PartitionType partition;
        if (bSize < Av1BlockSize.Block8x8)
            partition = Av1PartitionType.None;
        else if (hasRows && hasCols)
            partition = ChoosePartition(bSize, r, c);
        else if (hasCols)
            partition = Av1PartitionType.Split;
        else if (hasRows)
            partition = Av1PartitionType.Split;
        else
            partition = Av1PartitionType.Split;

        // 写出分区符号
        if (bSize >= Av1BlockSize.Block8x8 && hasRows && hasCols)
        {
            var ctx = PartitionContext(bSize, r, c, availU, availL);
            WritePartition(PartitionCdfId(bSize), ctx, (Int32)partition);
        }
        else if (hasCols && !hasRows && bSize >= Av1BlockSize.Block16x16)
        {
            // split_or_horz 二值：选 SPLIT，使块尺寸保持在 16x16 以内
            WriteSplitOrPartition(bSize, r, c, availU, availL, true, true);
        }
        else if (hasRows && !hasCols && bSize >= Av1BlockSize.Block16x16)
        {
            WriteSplitOrPartition(bSize, r, c, availU, availL, false, true);
        }

        var subSize = Av1BlockGeometry.PartitionSubsize(partition, bSize) ?? Av1BlockSize.Block4x4;
        switch (partition)
        {
            case Av1PartitionType.None:
                EncodeBlock(r, c, subSize);
                break;
            case Av1PartitionType.Horz:
                EncodeBlock(r, c, subSize);
                if (hasRows) EncodeBlock(r + halfBlock4x4, c, subSize);
                break;
            case Av1PartitionType.Vert:
                EncodeBlock(r, c, subSize);
                if (hasCols) EncodeBlock(r, c + halfBlock4x4, subSize);
                break;
            case Av1PartitionType.Split:
                EncodePartition(r, c, subSize);
                EncodePartition(r, c + halfBlock4x4, subSize);
                EncodePartition(r + halfBlock4x4, c, subSize);
                EncodePartition(r + halfBlock4x4, c + halfBlock4x4, subSize);
                break;
        }
    }

    private Av1PartitionType ChoosePartition(Av1BlockSize bSize, Int32 r, Int32 c)
    {
        // 限制块不超过 16x16：保证变换尺寸 ≤ Tx16x16（正向变换算子求逆成本可控），并统一走已验证的语法路径
        if (bSize > Av1BlockSize.Block16x16) return Av1PartitionType.Split;

        var num4x4 = Av1BlockGeometry.Num4x4BlocksWide(bSize);
        if (r + num4x4 <= _frame.MiRows && c + num4x4 <= _frame.MiCols) return Av1PartitionType.None;

        return Av1PartitionType.Split;
    }

    private Int32 PartitionContext(Av1BlockSize bSize, Int32 r, Int32 c, Boolean availU, Boolean availL)
    {
        var bsl = Av1BlockGeometry.MiWidthLog2(bSize);
        var miCols = _frame.MiCols;
        var above = availU && Av1BlockGeometry.MiWidthLog2((Av1BlockSize)_miSizes[(r - 1) * miCols + c]) < bsl;
        var left = availL && Av1BlockGeometry.MiHeightLog2((Av1BlockSize)_miSizes[r * miCols + c - 1]) < bsl;

        return (left ? 2 : 0) + (above ? 1 : 0);
    }

    private static CdfId PartitionCdfId(Av1BlockSize bSize) => Av1BlockGeometry.MiWidthLog2(bSize) switch
    {
        1 => CdfId.PartitionW8,
        2 => CdfId.PartitionW16,
        3 => CdfId.PartitionW32,
        4 => CdfId.PartitionW64,
        _ => CdfId.PartitionW128,
    };

    private void EncodeBlock(Int32 r, Int32 c, Av1BlockSize subSize)
    {
        _miRow = r;
        _miCol = c;
        _miSize = subSize;
        var bw4 = Av1BlockGeometry.Num4x4BlocksWide(subSize);
        var bh4 = Av1BlockGeometry.Num4x4BlocksHigh(subSize);

        if (bh4 == 1 && _sequence.SubsamplingY == 1 && (r & 1) == 0)
            _hasChroma = false;
        else if (bw4 == 1 && _sequence.SubsamplingX == 1 && (c & 1) == 0)
            _hasChroma = false;
        else
            _hasChroma = !_sequence.Monochrome;

        _availU = IsInside(r - 1, c);
        _availL = IsInside(r, c - 1);
        _availUChroma = _availU;
        _availLChroma = _availL;
        if (_hasChroma)
        {
            if (_sequence.SubsamplingY == 1 && bh4 == 1) _availUChroma = IsInside(r - 2, c);
            if (_sequence.SubsamplingX == 1 && bw4 == 1) _availLChroma = IsInside(r, c - 2);
        }
        else
        {
            _availUChroma = false;
            _availLChroma = false;
        }

        WriteModeInfo();
        WriteBlockTxSize();

        var miCols = _frame.MiCols;
        for (var y = 0; y < bh4; y++)
        {
            for (var x = 0; x < bw4; x++)
            {
                if (r + y >= _frame.MiRows || c + x >= miCols) continue;

                var index = (r + y) * miCols + c + x;
                _yModes[index] = _selectedYMode;
                if (_uvMode >= 0) _uvModes[index] = _uvMode;
                _skips[index] = false;
                _miSizes[index] = (Int32)subSize;
                _interTxSizes[index] = _txSize;
            }
        }

        WriteResidual();
    }
    #endregion
}
