namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 帧内瓦片语法解码器（对应规范 5.11.4「Decode tile syntax」）</summary>
/// <remarks>
/// 只解析语法、重建块级上下文，不做像素预测与反变换：解码完一个瓦片后按规范 8.2.4 校验尾部填充，
/// 只有整条「分区 → 模式 → 变换 → 系数」语法完全对齐，尾部填充才可能通过，因此可作为语法实现的正确性判据。
/// 帧内 still picture 以外的语法（屏幕内容调色板、帧内块复制、帧间）尚未实现，遇到时抛
/// <see cref="NotSupportedException"/>，由上层回退到系统解码器。
/// </remarks>
internal sealed partial class Av1TileDecoder
{
    #region 常量
    private const Int32 MiSizeLog2 = 2;
    private const Int32 MiSizeSamples = 4;
    private const Int32 MaxAngleDelta = 3;
    private const Int32 SigCoefContexts = 42;
    private const Int32 SigCoefContexts2D = 26;
    private const Int32 NumBaseLevels = 2;
    private const Int32 CoeffBaseRange = 12;
    private const Int32 BrCdfSize = 4;
    private const Int32 MaxVarTxDepth = 2;
    private const Int32 DeltaQSmall = 3;
    private const Int32 DeltaLfSmall = 3;
    private const Int32 MaxLoopFilter = 63;
    private const Int32 MaxSegments = 8;

    /// <summary>系数 CDF 使用的量化档位数</summary>
    private const Int32 CoeffCdfQContexts = 4;

    private const Int32 PlaneCount = 3;
    #endregion

    #region CDF 编号
    /// <summary>本解码器用到的 CDF 数组编号，顺序与 <see cref="_widths"/>、<see cref="_defaults"/> 一致</summary>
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

    /// <summary>各 CDF 的项数（含末尾计数位），顺序同 <see cref="CdfId"/></summary>
    private static readonly Int32[] _widths =
    [
        5, 11, 11, 11, 9,
        3, 14, 15, 14, 8, 9, 17, 3, 6, 3, 3, 4, 4, 4, 8, 6,
        5, 5, 9, 3, 3, 4,
        3, 6, 7, 8, 9, 10, 11, 12, 3, 3, 5, 4, 5,
    ];

    /// <summary>系数类 CDF 每个量化档位的行数，0 表示该表不带量化档位维度</summary>
    /// <remarks>顺序同 <see cref="CdfId"/>：前 27 项为非系数表，其后为 TxbSkip/EobPt16~1024/EobExtra/DcSign/CoeffBase/CoeffBaseEob/CoeffBr。</remarks>
    private static readonly Int32[] _rowsPerQContext =
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        65, 4, 4, 4, 4, 4, 2, 2, 90, 6, 420, 40, 210,
    ];

    private static readonly UInt16[][] _defaults = BuildDefaults();
    #endregion

    #region 字段
    private readonly Byte[] _data;
    private readonly Av1SequenceInfo _sequence;
    private readonly Av1FrameInfo _frame;

    private Av1SymbolDecoder _symbols;
    private UInt16[][] _cdf;

    // 当前瓦片范围
    private Int32 _miRowStart;
    private Int32 _miRowEnd;
    private Int32 _miColStart;
    private Int32 _miColEnd;

    // 当前块
    private Int32 _miRow;
    private Int32 _miCol;
    private Av1BlockSize _miSize;
    private Boolean _hasChroma;
    private Boolean _availU;
    private Boolean _availL;
    private Boolean _availUChroma;
    private Boolean _availLChroma;
    private Boolean _skip;
    private Boolean _lossless;
    private Boolean _readDeltas;
    private Int32 _segmentId;
    private Int32 _currentQIndex;
    private Int32 _yMode;
    private Int32 _uvMode;
    private Int32 _angleDeltaY;
    private Int32 _angleDeltaUv;
    private Int32 _cflAlphaU;
    private Int32 _cflAlphaV;
    private Boolean _useFilterIntra;
    private Int32 _filterIntraMode;
    private Av1TxSize _txSize;
    private Int32 _paletteSizeY;
    private Int32[] _deltaLf = new Int32[4];
    private UInt16[][] _deltaLfMulti;

    // 帧级网格（按 4×4 单位，索引 row * MiCols + col）
    private readonly Int32[] _yModes;
    private readonly Int32[] _uvModes;
    private readonly Int32[] _miSizes;
    private readonly Boolean[] _skips;
    private readonly Av1TxSize[] _interTxSizes;
    private readonly Int32[] _txTypes;
    private readonly Int32[] _segmentIds;
    private readonly Int32[] _cdefIndices;

    // 上下文
    private readonly Int32[][] _aboveLevel;
    private readonly Int32[][] _leftLevel;
    private readonly Int32[][] _aboveDc;
    private readonly Int32[][] _leftDc;

    private readonly Int32[] _quant = new Int32[1024];
    #endregion

    #region 属性
    /// <summary>解码消耗的符号数</summary>
    public Int32 SymbolCount => _symbols?.SymbolCount ?? 0;

    /// <summary>瓦片尾部填充是否符合规范</summary>
    public Boolean ExitOk { get; private set; }
    #endregion

    #region 构造
    /// <summary>创建瓦片解码器</summary>
    /// <param name="data">完整码流</param>
    /// <param name="sequence">序列头</param>
    /// <param name="frame">帧头</param>
    public Av1TileDecoder(Byte[] data, Av1SequenceInfo sequence, Av1FrameInfo frame)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _sequence = sequence ?? throw new ArgumentNullException(nameof(sequence));
        _frame = frame ?? throw new ArgumentNullException(nameof(frame));

        var cols = frame.MiCols;
        var rows = frame.MiRows;
        _yModes = new Int32[cols * rows];
        _uvModes = new Int32[cols * rows];
        _miSizes = new Int32[cols * rows];
        _skips = new Boolean[cols * rows];
        _interTxSizes = new Av1TxSize[cols * rows];
        _txTypes = new Int32[cols * rows];
        _segmentIds = new Int32[cols * rows];
        _cdefIndices = new Int32[cols * rows];
        for (var i = 0; i < _cdefIndices.Length; i++) _cdefIndices[i] = -1;

        _aboveLevel = [new Int32[cols], new Int32[cols], new Int32[cols]];
        _leftLevel = [new Int32[rows], new Int32[rows], new Int32[rows]];
        _aboveDc = [new Int32[cols], new Int32[cols], new Int32[cols]];
        _leftDc = [new Int32[rows], new Int32[rows], new Int32[rows]];

        _lfDeltaGrid = new Byte[cols * rows * 4];
        SetupLoopFilter();
        SetupPlanes();
    }
    #endregion

    #region 瓦片入口
    /// <summary>解码一个瓦片</summary>
    /// <param name="tileIndex">瓦片序号（按行优先）</param>
    public void DecodeTile(Int32 tileIndex)
    {
        var (offset, length) = _frame.Tiles[tileIndex];
        var tileRow = tileIndex / _frame.TileCols;
        var tileCol = tileIndex % _frame.TileCols;
        _miRowStart = _frame.MiRowStarts[tileRow];
        _miRowEnd = _frame.MiRowStarts[tileRow + 1];
        _miColStart = _frame.MiColStarts[tileCol];
        _miColEnd = _frame.MiColStarts[tileCol + 1];

        _symbols = new Av1SymbolDecoder(_data, offset, length) { DisableCdfUpdate = _frame.DisableCdfUpdate };
        _cdf = BuildCdfs(QContext(_frame.BaseQIndex));
        _deltaLfMulti = null;
        if (_frame.DeltaLfMulti)
        {
            _deltaLfMulti = new UInt16[4][];
            for (var i = 0; i < 4; i++) _deltaLfMulti[i] = (UInt16[])Av1DefaultCdf.DeltaLf.Clone();
        }
        _currentQIndex = _frame.BaseQIndex;
        for (var i = 0; i < _deltaLf.Length; i++) _deltaLf[i] = 0;

        // 未解码区域按最小块尺寸填充，避免分区上下文读到无意义的值
        for (var row = _miRowStart; row < _miRowEnd; row++)
        {
            for (var col = _miColStart; col < _miColEnd; col++)
            {
                _miSizes[row * _frame.MiCols + col] = (Int32)Av1BlockSize.Block4x4;
                _interTxSizes[row * _frame.MiCols + col] = Av1TxSize.Tx4x4;
            }
        }

        ClearAboveContext();

        var sbSize = _sequence.Use128SuperBlock ? Av1BlockSize.Block128x128 : Av1BlockSize.Block64x64;
        var sbSize4 = Av1BlockGeometry.Num4x4BlocksWide(sbSize);
        for (var r = _miRowStart; r < _miRowEnd; r += sbSize4)
        {
            ClearLeftContext();
            for (var c = _miColStart; c < _miColEnd; c += sbSize4)
            {
                _readDeltas = _frame.DeltaQPresent;
                ClearCdef(r, c);
                ClearBlockDecoded(r, c, sbSize4);
                DecodePartition(r, c, sbSize);
            }
        }

        ExitOk = _symbols.ExitSymbol();
    }
    #endregion

    #region 分区与块
    private void DecodePartition(Int32 r, Int32 c, Av1BlockSize bSize)
    {
        if (r >= _frame.MiRows || c >= _frame.MiCols) return;

        var availU = IsInside(r - 1, c);
        var availL = IsInside(r, c - 1);
        var num4x4 = Av1BlockGeometry.Num4x4BlocksWide(bSize);
        var halfBlock4x4 = num4x4 >> 1;
        var quarterBlock4x4 = halfBlock4x4 >> 1;
        var hasRows = r + halfBlock4x4 < _frame.MiRows;
        var hasCols = c + halfBlock4x4 < _frame.MiCols;

        Av1PartitionType partition;
        if (bSize < Av1BlockSize.Block8x8)
            partition = Av1PartitionType.None;
        else if (hasRows && hasCols)
        {
            partition = (Av1PartitionType)ReadPartitionSymbol(bSize, r, c, availU, availL);
        }
        else if (hasCols)
        {
            partition = ReadSplitOrHorz(bSize, r, c, availU, availL) ? Av1PartitionType.Split : Av1PartitionType.Horz;
        }
        else if (hasRows)
        {
            partition = ReadSplitOrVert(bSize, r, c, availU, availL) ? Av1PartitionType.Split : Av1PartitionType.Vert;
        }
        else
        {
            partition = Av1PartitionType.Split;
        }

        var subSize = Av1BlockGeometry.PartitionSubsize(partition, bSize);
        if (subSize == null) throw new InvalidDataException("AV1 分区结果与块尺寸不匹配。");

        var splitSize = Av1BlockGeometry.PartitionSubsize(Av1PartitionType.Split, bSize);
        switch (partition)
        {
            case Av1PartitionType.None:
                DecodeBlock(r, c, subSize.Value);
                break;
            case Av1PartitionType.Horz:
                DecodeBlock(r, c, subSize.Value);
                if (hasRows) DecodeBlock(r + halfBlock4x4, c, subSize.Value);
                break;
            case Av1PartitionType.Vert:
                DecodeBlock(r, c, subSize.Value);
                if (hasCols) DecodeBlock(r, c + halfBlock4x4, subSize.Value);
                break;
            case Av1PartitionType.Split:
                DecodePartition(r, c, subSize.Value);
                DecodePartition(r, c + halfBlock4x4, subSize.Value);
                DecodePartition(r + halfBlock4x4, c, subSize.Value);
                DecodePartition(r + halfBlock4x4, c + halfBlock4x4, subSize.Value);
                break;
            case Av1PartitionType.HorzA:
                DecodeBlock(r, c, splitSize ?? throw new InvalidDataException("AV1 分区尺寸缺失。"));
                DecodeBlock(r, c + halfBlock4x4, splitSize.Value);
                DecodeBlock(r + halfBlock4x4, c, subSize.Value);
                break;
            case Av1PartitionType.HorzB:
                DecodeBlock(r, c, subSize.Value);
                DecodeBlock(r + halfBlock4x4, c, splitSize ?? throw new InvalidDataException("AV1 分区尺寸缺失。"));
                DecodeBlock(r + halfBlock4x4, c + halfBlock4x4, splitSize.Value);
                break;
            case Av1PartitionType.VertA:
                DecodeBlock(r, c, splitSize ?? throw new InvalidDataException("AV1 分区尺寸缺失。"));
                DecodeBlock(r + halfBlock4x4, c, splitSize.Value);
                DecodeBlock(r, c + halfBlock4x4, subSize.Value);
                break;
            case Av1PartitionType.VertB:
                DecodeBlock(r, c, subSize.Value);
                DecodeBlock(r, c + halfBlock4x4, splitSize ?? throw new InvalidDataException("AV1 分区尺寸缺失。"));
                DecodeBlock(r + halfBlock4x4, c + halfBlock4x4, splitSize.Value);
                break;
            case Av1PartitionType.Horz4:
                DecodeBlock(r + quarterBlock4x4 * 0, c, subSize.Value);
                DecodeBlock(r + quarterBlock4x4 * 1, c, subSize.Value);
                DecodeBlock(r + quarterBlock4x4 * 2, c, subSize.Value);
                if (r + quarterBlock4x4 * 3 < _frame.MiRows) DecodeBlock(r + quarterBlock4x4 * 3, c, subSize.Value);
                break;
            case Av1PartitionType.Vert4:
                DecodeBlock(r, c + quarterBlock4x4 * 0, subSize.Value);
                DecodeBlock(r, c + quarterBlock4x4 * 1, subSize.Value);
                DecodeBlock(r, c + quarterBlock4x4 * 2, subSize.Value);
                if (c + quarterBlock4x4 * 3 < _frame.MiCols) DecodeBlock(r, c + quarterBlock4x4 * 3, subSize.Value);
                break;
            default:
                throw new InvalidDataException("AV1 未知分区类型。");
        }
    }

    private Int32 ReadPartitionSymbol(Av1BlockSize bSize, Int32 r, Int32 c, Boolean availU, Boolean availL)
    {
        var bsl = Av1BlockGeometry.MiWidthLog2(bSize);
        var miCols = _frame.MiCols;
        var above = availU && Av1BlockGeometry.MiWidthLog2((Av1BlockSize)_miSizes[(r - 1) * miCols + c]) < bsl;
        var left = availL && Av1BlockGeometry.MiHeightLog2((Av1BlockSize)_miSizes[r * miCols + c - 1]) < bsl;
        var ctx = (left ? 2 : 0) + (above ? 1 : 0);

        var id = bsl switch
        {
            1 => CdfId.PartitionW8,
            2 => CdfId.PartitionW16,
            3 => CdfId.PartitionW32,
            4 => CdfId.PartitionW64,
            _ => CdfId.PartitionW128,
        };

        return Read(id, ctx);
    }

    private Boolean ReadSplitOrHorz(Av1BlockSize bSize, Int32 r, Int32 c, Boolean availU, Boolean availL)
    {
        var cdf = BuildSplitOrPartition(bSize, r, c, availU, availL, true);

        return _symbols.ReadSymbol(cdf, 0, 3) == 1;
    }

    private Boolean ReadSplitOrVert(Av1BlockSize bSize, Int32 r, Int32 c, Boolean availU, Boolean availL)
    {
        var cdf = BuildSplitOrPartition(bSize, r, c, availU, availL, false);

        return _symbols.ReadSymbol(cdf, 0, 3) == 1;
    }

    /// <summary>按规范从分区 CDF 推导 split_or_horz / split_or_vert 的二值 CDF</summary>
    private UInt16[] BuildSplitOrPartition(Av1BlockSize bSize, Int32 r, Int32 c, Boolean availU, Boolean availL, Boolean horizontal)
    {
        var bsl = Av1BlockGeometry.MiWidthLog2(bSize);
        var miCols = _frame.MiCols;
        var above = availU && Av1BlockGeometry.MiWidthLog2((Av1BlockSize)_miSizes[(r - 1) * miCols + c]) < bsl;
        var left = availL && Av1BlockGeometry.MiHeightLog2((Av1BlockSize)_miSizes[r * miCols + c - 1]) < bsl;
        var ctx = (left ? 2 : 0) + (above ? 1 : 0);

        var id = bsl switch
        {
            2 => CdfId.PartitionW16,
            3 => CdfId.PartitionW32,
            4 => CdfId.PartitionW64,
            _ => CdfId.PartitionW128,
        };

        var width = _widths[(Int32)id];
        var offset = ctx * width;
        var table = _cdf[(Int32)id];

        // partitionCdf[-1] 视为 0；符号索引见 Av1PartitionType
        Int32 Delta(Int32 index) => table[offset + index] - (index == 0 ? 0 : table[offset + index - 1]);

        var psum = 0;
        if (horizontal)
        {
            psum += Delta((Int32)Av1PartitionType.Vert)
                + Delta((Int32)Av1PartitionType.Split)
                + Delta((Int32)Av1PartitionType.HorzA)
                + Delta((Int32)Av1PartitionType.VertA)
                + Delta((Int32)Av1PartitionType.VertB);
            if (bSize != Av1BlockSize.Block128x128) psum += Delta((Int32)Av1PartitionType.Vert4);
        }
        else
        {
            psum += Delta((Int32)Av1PartitionType.Horz)
                + Delta((Int32)Av1PartitionType.Split)
                + Delta((Int32)Av1PartitionType.HorzA)
                + Delta((Int32)Av1PartitionType.HorzB)
                + Delta((Int32)Av1PartitionType.VertA);
            if (bSize != Av1BlockSize.Block128x128) psum += Delta((Int32)Av1PartitionType.Horz4);
        }

        return [(UInt16)(32768 - psum), 32768, 0];
    }

    private void DecodeBlock(Int32 r, Int32 c, Av1BlockSize subSize)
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

        ReadModeInfo();
        ReadPaletteTokens();
        ReadBlockTxSize();
        if (_skip) ResetBlockContext(bw4, bh4);

        var miCols = _frame.MiCols;
        for (var y = 0; y < bh4; y++)
        {
            for (var x = 0; x < bw4; x++)
            {
                if (r + y >= _frame.MiRows || c + x >= miCols) continue;

                var index = (r + y) * miCols + c + x;
                _yModes[index] = _yMode;
                if (_uvMode >= 0) _uvModes[index] = _uvMode;
                _skips[index] = _skip;
                _segmentIds[index] = _segmentId;
                SaveDeltaLf(index);
            }
        }

        ReadResidual();

        for (var y = 0; y < bh4; y++)
        {
            for (var x = 0; x < bw4; x++)
            {
                if (r + y >= _frame.MiRows || c + x >= miCols) continue;

                var index = (r + y) * miCols + c + x;
                _miSizes[index] = (Int32)subSize;
                _interTxSizes[index] = _txSize;
            }
        }
    }
    #endregion

    #region 模式信息
    private void ReadModeInfo()
    {
        _skip = false;
        _uvMode = -1;
        _yMode = Av1IntraMode.DcPred;
        _angleDeltaY = 0;
        _angleDeltaUv = 0;
        _cflAlphaU = 0;
        _cflAlphaV = 0;
        _useFilterIntra = false;
        _filterIntraMode = 0;
        _paletteSizeY = 0;

        if (_frame.SegIdPreSkip) ReadIntraSegmentId();
        ReadSkip();
        if (!_frame.SegIdPreSkip) ReadIntraSegmentId();
        _lossless = _frame.LosslessBySegment != null && _frame.LosslessBySegment[_segmentId];
        ReadCdef();
        ReadDeltaQIndex();
        ReadDeltaLf();

        _readDeltas = false;

        if (_frame.AllowIntrabc) throw new NotSupportedException("AV1 帧内块复制语法尚未支持。");

        var miCols = _frame.MiCols;
        var aboveMode = _availU ? _yModes[(_miRow - 1) * miCols + _miCol] : Av1IntraMode.DcPred;
        var leftMode = _availL ? _yModes[_miRow * miCols + _miCol - 1] : Av1IntraMode.DcPred;
        var ctx = Av1AdditionalTables.IntraModeContext(aboveMode) * 5 + Av1AdditionalTables.IntraModeContext(leftMode);
        _yMode = Read(CdfId.IntraYMode, ctx);

        ReadAngleInfoY();

        if (_hasChroma)
        {
            var residual = Av1AdditionalTables.PlaneResidualSize(_miSize, 1, 1);
            var cflAllowed = _lossless && residual == Av1BlockSize.Block4x4
                || !_lossless && Math.Max(Av1BlockGeometry.BlockWidth(_miSize), Av1BlockGeometry.BlockHeight(_miSize)) <= 32;
            _uvMode = Read(cflAllowed ? CdfId.UvModeCflAllowed : CdfId.UvModeCflNotAllowed, _yMode);
            if (_uvMode == Av1IntraMode.UvCflPred) ReadCflAlphas();
            ReadAngleInfoUv();
        }

        if (_frame.AllowScreenContentTools && _miSize >= Av1BlockSize.Block8x8
            && Av1BlockGeometry.BlockWidth(_miSize) <= 64 && Av1BlockGeometry.BlockHeight(_miSize) <= 64)
            throw new NotSupportedException("AV1 调色板模式语法尚未支持。");

        ReadFilterIntraModeInfo();
    }

    private void ReadSkip()
    {
        // 分段开启 SEG_LVL_SKIP 时 skip 由分段特征决定，码流不写该符号
        if (_frame.SegIdPreSkip && SegFeatureActive(6))
        {
            _skip = true;

            return;
        }

        var ctx = (_availU ? (_skips[(_miRow - 1) * _frame.MiCols + _miCol] ? 1 : 0) : 0)
            + (_availL ? (_skips[_miRow * _frame.MiCols + _miCol - 1] ? 1 : 0) : 0);
        _skip = Read(CdfId.Skip, ctx) != 0;
    }

    /// <summary>当前分段是否启用指定特征</summary>
    private Boolean SegFeatureActive(Int32 feature) =>
        _frame.SegmentationEnabled && _frame.SegmentFeatures != null && _frame.SegmentFeatures[_segmentId][feature] != 0;

    private void ReadIntraSegmentId()
    {
        if (!_frame.SegmentationEnabled)
        {
            _segmentId = 0;

            return;
        }

        _segmentId = ReadSegmentIdCore();
    }

    private Int32 ReadSegmentIdCore()
    {
        var miCols = _frame.MiCols;
        var prevUL = _availU && _availL ? _segmentIds[(_miRow - 1) * miCols + _miCol - 1] : -1;
        var prevU = _availU ? _segmentIds[(_miRow - 1) * miCols + _miCol] : -1;
        var prevL = _availL ? _segmentIds[_miRow * miCols + _miCol - 1] : -1;

        Int32 pred;
        if (prevU == -1)
            pred = prevL == -1 ? 0 : prevL;
        else if (prevL == -1)
            pred = prevU;
        else
            pred = prevUL == prevU ? prevU : prevL;

        if (_skip) return pred;

        var ctx = prevUL < 0 ? 0
            : prevUL == prevU && prevUL == prevL ? 2
            : prevUL == prevU || prevUL == prevL || prevU == prevL ? 1 : 0;
        var value = Read(CdfId.SegmentId, ctx);

        return NegDeinterleave(value, pred, _frame.LastActiveSegId + 1);
    }

    private static Int32 NegDeinterleave(Int32 diff, Int32 reference, Int32 max)
    {
        if (reference == 0) return diff;
        if (reference >= max - 1) return max - diff - 1;
        if (2 * reference < max)
        {
            if (diff <= 2 * reference) return (diff & 1) != 0 ? reference + ((diff + 1) >> 1) : reference - (diff >> 1);

            return diff;
        }

        if (diff <= 2 * (max - reference - 1)) return (diff & 1) != 0 ? reference + ((diff + 1) >> 1) : reference - (diff >> 1);

        return max - (diff + 1);
    }

    private void ReadCdef()
    {
        if (_skip || _frame.CodedLossless || !_sequence.EnableCdef) return;

        const Int32 CdefSize4 = 16;
        var rr = _miRow & ~(CdefSize4 - 1);
        var cc = _miCol & ~(CdefSize4 - 1);
        var index = rr * _frame.MiCols + cc;
        if (_cdefIndices[index] != -1) return;

        var value = _frame.CdefBits > 0 ? _symbols.ReadLiteral(_frame.CdefBits) : 0;
        _cdefIndices[index] = value;

        var w4 = Av1BlockGeometry.Num4x4BlocksWide(_miSize);
        var h4 = Av1BlockGeometry.Num4x4BlocksHigh(_miSize);
        for (var i = rr; i < rr + h4; i += CdefSize4)
        {
            for (var j = cc; j < cc + w4; j += CdefSize4)
            {
                if (i >= _frame.MiRows || j >= _frame.MiCols) continue;

                _cdefIndices[i * _frame.MiCols + j] = value;
            }
        }
    }

    private void ReadDeltaQIndex()
    {
        var sbSize = _sequence.Use128SuperBlock ? Av1BlockSize.Block128x128 : Av1BlockSize.Block64x64;
        if (_miSize == sbSize && _skip) return;
        if (!_readDeltas) return;

        var deltaQAbs = Read(CdfId.DeltaQ, 0);
        if (deltaQAbs == DeltaQSmall)
        {
            var remBits = _symbols.ReadLiteral(3) + 1;
            var absBits = _symbols.ReadLiteral(remBits);
            deltaQAbs = absBits + (1 << remBits) + 1;
        }

        if (deltaQAbs == 0) return;

        var sign = _symbols.ReadLiteral(1);
        var reduced = sign != 0 ? -deltaQAbs : deltaQAbs;
        _currentQIndex = Clip3(1, 255, _currentQIndex + (reduced << _frame.DeltaQRes));
    }

    private void ReadDeltaLf()
    {
        var sbSize = _sequence.Use128SuperBlock ? Av1BlockSize.Block128x128 : Av1BlockSize.Block64x64;
        if (_miSize == sbSize && _skip) return;
        if (!_readDeltas || !_frame.DeltaLfPresent) return;

        var count = _frame.DeltaLfMulti ? (_sequence.Monochrome ? 2 : 4) : 1;
        for (var i = 0; i < count; i++)
        {
            // 分平面时每个平面各自一份 CDF，默认表与不分平面相同
            var cdf = _frame.DeltaLfMulti ? _deltaLfMulti[i] : _cdf[(Int32)CdfId.DeltaLf];
            var deltaLfAbs = _symbols.ReadSymbol(cdf, 0, _widths[(Int32)CdfId.DeltaLf]);
            var value = deltaLfAbs;
            if (deltaLfAbs == DeltaLfSmall)
            {
                var remBits = _symbols.ReadLiteral(3) + 1;
                var absBits = _symbols.ReadLiteral(remBits);
                value = absBits + (1 << remBits) + 1;
            }

            if (value == 0) continue;

            var sign = _symbols.ReadLiteral(1);
            var reduced = sign != 0 ? -value : value;
            _deltaLf[i] = Clip3(-MaxLoopFilter, MaxLoopFilter, _deltaLf[i] + (reduced << _frame.DeltaLfRes));
        }
    }

    private void ReadAngleInfoY()
    {
        if (_miSize < Av1BlockSize.Block8x8 || !Av1IntraMode.IsDirectional(_yMode)) return;

        _angleDeltaY = Read(CdfId.AngleDelta, _yMode - Av1IntraMode.VPred) - MaxAngleDelta;
    }

    private void ReadAngleInfoUv()
    {
        if (_miSize < Av1BlockSize.Block8x8 || !Av1IntraMode.IsDirectional(_uvMode)) return;

        _angleDeltaUv = Read(CdfId.AngleDelta, _uvMode - Av1IntraMode.VPred) - MaxAngleDelta;
    }

    /// <summary>cfl_alpha_u 的上下文表，-1 表示该组合不读取该符号</summary>
    private static readonly Int32[] _cflAlphaUCtx = [-1, -1, 0, 1, 2, 3, 4, 5];

    /// <summary>cfl_alpha_v 的上下文表，-1 表示该组合不读取该符号</summary>
    private static readonly Int32[] _cflAlphaVCtx = [0, 3, -1, 1, 4, -1, 2, 5];

    private void ReadCflAlphas()
    {
        var signs = Read(CdfId.CflSign, 0);
        var signU = (signs + 1) / 3;
        var signV = (signs + 1) % 3;

        var ctxU = _cflAlphaUCtx[signs];
        if (signU != 0 && ctxU >= 0)
        {
            _cflAlphaU = 1 + Read(CdfId.CflAlpha, ctxU);
            if (signU == 1) _cflAlphaU = -_cflAlphaU;
        }

        var ctxV = _cflAlphaVCtx[signs];
        if (signV != 0 && ctxV >= 0)
        {
            _cflAlphaV = 1 + Read(CdfId.CflAlpha, ctxV);
            if (signV == 1) _cflAlphaV = -_cflAlphaV;
        }
    }

    private void ReadFilterIntraModeInfo()
    {
        if (!_sequence.EnableFilterIntra || _yMode != Av1IntraMode.DcPred || _paletteSizeY != 0) return;
        if (Math.Max(Av1BlockGeometry.BlockWidth(_miSize), Av1BlockGeometry.BlockHeight(_miSize)) > 32) return;

        _useFilterIntra = Read(CdfId.FilterIntra, (Int32)_miSize) != 0;
        if (_useFilterIntra) _filterIntraMode = Read(CdfId.FilterIntraMode, 0);
    }

    private void ReadPaletteTokens()
    {
        // 调色板模式在 ReadModeInfo 中已拒绝，这里只保证块尺寸使用的调色板大小为 0
        _paletteSizeY = 0;
    }
    #endregion

    #region 变换尺寸
    private void ReadBlockTxSize()
    {
        var bw4 = Av1BlockGeometry.Num4x4BlocksWide(_miSize);
        var bh4 = Av1BlockGeometry.Num4x4BlocksHigh(_miSize);
        ReadTxSize(true);

        for (var row = _miRow; row < _miRow + bh4; row++)
        {
            for (var col = _miCol; col < _miCol + bw4; col++)
            {
                if (row >= _frame.MiRows || col >= _frame.MiCols) continue;

                _interTxSizes[row * _frame.MiCols + col] = _txSize;
            }
        }
    }

    private void ReadTxSize(Boolean allowSelect)
    {
        if (_lossless)
        {
            _txSize = Av1TxSize.Tx4x4;

            return;
        }

        var maxRectTxSize = Av1BlockGeometry.MaxTxSizeRect(_miSize);
        var maxTxDepth = Av1AdditionalTables.MaxTxDepth(_miSize);
        _txSize = maxRectTxSize;
        if (_miSize <= Av1BlockSize.Block4x4 || !allowSelect || _frame.TxMode != 1) return;

        var maxTxWidth = Av1BlockGeometry.TxWidth(maxRectTxSize);
        var maxTxHeight = Av1BlockGeometry.TxHeight(maxRectTxSize);

        // 纯帧内码流里 IsInters 恒为 0，上面的块只可能走 get_above_tx_width 分支
        var aboveW = _availU ? GetAboveTxWidth(_miRow, _miCol) : 0;
        var leftH = _availL ? GetLeftTxHeight(_miRow, _miCol) : 0;

        var ctx = (aboveW >= maxTxWidth ? 1 : 0) + (leftH >= maxTxHeight ? 1 : 0);
        var id = maxTxDepth switch
        {
            4 => CdfId.Tx64x64,
            3 => CdfId.Tx32x32,
            2 => CdfId.Tx16x16,
            _ => CdfId.Tx8x8,
        };

        var depth = Read(id, ctx);
        for (var i = 0; i < depth; i++) _txSize = Av1AdditionalTables.SplitTxSize(_txSize);
    }

    private Int32 GetAboveTxWidth(Int32 row, Int32 col)
    {
        if (row == _miRow && !_availU) return 64;

        return Av1BlockGeometry.TxWidth(_interTxSizes[(row - 1) * _frame.MiCols + col]);
    }

    private Int32 GetLeftTxHeight(Int32 row, Int32 col)
    {
        if (col == _miCol && !_availL) return 64;

        return Av1BlockGeometry.TxHeight(_interTxSizes[row * _frame.MiCols + col - 1]);
    }
    #endregion

    #region 残差
    private void ReadResidual()
    {
        var sbMask = _sequence.Use128SuperBlock ? 31 : 15;
        var widthChunks = Math.Max(1, Av1BlockGeometry.BlockWidth(_miSize) >> 6);
        var heightChunks = Math.Max(1, Av1BlockGeometry.BlockHeight(_miSize) >> 6);
        var planes = 1 + (_hasChroma ? 2 : 0);

        for (var chunkY = 0; chunkY < heightChunks; chunkY++)
        {
            for (var chunkX = 0; chunkX < widthChunks; chunkX++)
            {
                var miRowChunk = _miRow + (chunkY << 4);
                var miColChunk = _miCol + (chunkX << 4);
                _ = miRowChunk & sbMask;
                _ = miColChunk & sbMask;

                for (var plane = 0; plane < planes; plane++)
                {
                    var txSz = _lossless ? Av1TxSize.Tx4x4 : GetTxSize(plane, _txSize);
                    var stepX = Av1BlockGeometry.TxWidth(txSz) >> 2;
                    var stepY = Av1BlockGeometry.TxHeight(txSz) >> 2;
                    var subX = plane > 0 ? _sequence.SubsamplingX : 0;
                    var subY = plane > 0 ? _sequence.SubsamplingY : 0;

                    var baseXBlock = (_miCol >> subX) * MiSizeSamples;
                    var baseYBlock = (_miRow >> subY) * MiSizeSamples;
                    var planeSize = Av1AdditionalTables.PlaneResidualSize(_miSize, subX, subY);
                    var num4x4W = Av1BlockGeometry.Num4x4BlocksWide(planeSize);
                    var num4x4H = Av1BlockGeometry.Num4x4BlocksHigh(planeSize);

                    for (var y = 0; y < num4x4H; y += stepY)
                    {
                        for (var x = 0; x < num4x4W; x += stepX)
                            DecodeTransformBlock(plane, baseXBlock, baseYBlock, txSz, x + ((chunkX << 4) >> subX), y + ((chunkY << 4) >> subY));
                    }
                }
            }
        }
    }

    private Av1TxSize GetTxSize(Int32 plane, Av1TxSize txSz)
    {
        if (plane == 0) return txSz;

        var subX = _sequence.SubsamplingX;
        var subY = _sequence.SubsamplingY;
        var uvTx = Av1BlockGeometry.MaxTxSizeRect(Av1AdditionalTables.PlaneResidualSize(_miSize, subX, subY));
        if (Av1BlockGeometry.TxWidth(uvTx) == 64 || Av1BlockGeometry.TxHeight(uvTx) == 64)
        {
            if (Av1BlockGeometry.TxWidth(uvTx) == 16) return Av1TxSize.Tx16x32;
            if (Av1BlockGeometry.TxHeight(uvTx) == 16) return Av1TxSize.Tx32x16;

            return Av1TxSize.Tx32x32;
        }

        return uvTx;
    }

    private void DecodeTransformBlock(Int32 plane, Int32 baseX, Int32 baseY, Av1TxSize txSz, Int32 x, Int32 y)
    {
        var startX = baseX + 4 * x;
        var startY = baseY + 4 * y;
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;

        var maxX = (_frame.MiCols * MiSizeSamples) >> subX;
        var maxY = (_frame.MiRows * MiSizeSamples) >> subY;
        if (startX >= maxX || startY >= maxY) return;

        var stepX = Av1BlockGeometry.TxWidth(txSz) >> 2;
        var stepY = Av1BlockGeometry.TxHeight(txSz) >> 2;
        var sbMask = _sequence.Use128SuperBlock ? 31 : 15;
        var row = (startY << subY) >> 2;
        var col = (startX << subX) >> 2;
        var subBlockMiRow = row & sbMask;
        var subBlockMiCol = col & sbMask;

        PredictBlock(plane, startX, startY, txSz, x, y, subBlockMiRow, subBlockMiCol, stepX, stepY, subX, subY);

        MarkLoopFilterTxSize(plane, startX, startY, txSz);

        if (plane == 0)
        {
            _maxLumaW = startX + stepX * 4;
            _maxLumaH = startY + stepY * 4;
        }

        if (!_skip)
        {
            var eob = DecodeCoefficients(plane, startX, startY, txSz);
            if (eob > 0) Reconstruct(plane, startX, startY, txSz);
        }

        for (var i = 0; i < stepY; i++)
        {
            for (var j = 0; j < stepX; j++) SetBlockDecoded(plane, (subBlockMiRow >> subY) + i, (subBlockMiCol >> subX) + j);
        }
    }
    #endregion

    #region 上下文与辅助
    private Boolean IsInside(Int32 candidateRow, Int32 candidateCol) =>
        candidateCol >= _miColStart && candidateCol < _miColEnd && candidateRow >= _miRowStart && candidateRow < _miRowEnd;

    private void ClearAboveContext()
    {
        for (var i = 0; i < _frame.MiCols; i++)
        {
            for (var plane = 0; plane < PlaneCount; plane++)
            {
                _aboveLevel[plane][i] = 0;
                _aboveDc[plane][i] = 0;
            }
        }
    }

    private void ClearLeftContext()
    {
        for (var i = 0; i < _frame.MiRows; i++)
        {
            for (var plane = 0; plane < PlaneCount; plane++)
            {
                _leftLevel[plane][i] = 0;
                _leftDc[plane][i] = 0;
            }
        }
    }

    private void ClearCdef(Int32 r, Int32 c)
    {
        var index = r * _frame.MiCols + c;
        _cdefIndices[index] = -1;
        if (_sequence.Use128SuperBlock)
        {
            // 篡改过的序列头可能声明 128 超块而帧尺寸很小，逐项做边界检查
            const Int32 CdefSize4 = 16;
            if (c + CdefSize4 < _frame.MiCols) _cdefIndices[index + CdefSize4] = -1;
            if (r + CdefSize4 < _frame.MiRows) _cdefIndices[index + CdefSize4 * _frame.MiCols] = -1;
            if (r + CdefSize4 < _frame.MiRows && c + CdefSize4 < _frame.MiCols)
                _cdefIndices[index + CdefSize4 * _frame.MiCols + CdefSize4] = -1;
        }
    }

    private void ResetBlockContext(Int32 bw4, Int32 bh4)
    {
        var planes = 1 + (_hasChroma ? 2 : 0);
        for (var plane = 0; plane < planes; plane++)
        {
            var subX = plane > 0 ? _sequence.SubsamplingX : 0;
            var subY = plane > 0 ? _sequence.SubsamplingY : 0;
            var colEnd = Math.Min((_miCol + bw4) >> subX, _aboveLevel[plane].Length);
            for (var i = _miCol >> subX; i < colEnd; i++)
            {
                _aboveLevel[plane][i] = 0;
                _aboveDc[plane][i] = 0;
            }

            var rowEnd = Math.Min((_miRow + bh4) >> subY, _leftLevel[plane].Length);
            for (var i = _miRow >> subY; i < rowEnd; i++)
            {
                _leftLevel[plane][i] = 0;
                _leftDc[plane][i] = 0;
            }
        }
    }

    /// <summary>调试用：记录符号读取顺序（id、行、值）</summary>
    public List<(Int32 Id, Int32 Row, Int32 Symbol)> Trace;

    private Int32 Read(CdfId id, Int32 row)
    {
        var symbol = _symbols.ReadSymbol(_cdf[(Int32)id], row * _widths[(Int32)id], _widths[(Int32)id]);
        if (Trace != null) Trace.Add(((Int32)id, row, symbol));

        return symbol;
    }

    private static Int32 Clip3(Int32 min, Int32 max, Int32 value) => value < min ? min : value > max ? max : value;
    #endregion

    #region CDF 初始化
    private static Int32 QContext(Int32 baseQIndex) => baseQIndex <= 20 ? 0 : baseQIndex <= 60 ? 1 : baseQIndex <= 120 ? 2 : 3;

    private static UInt16[][] BuildDefaults()
    {
        var list = new UInt16[CdfCount][];
        list[(Int32)CdfId.PartitionW8] = Av1DefaultCdf.PartitionW8;
        list[(Int32)CdfId.PartitionW16] = Av1DefaultCdf.PartitionW16;
        list[(Int32)CdfId.PartitionW32] = Av1DefaultCdf.PartitionW32;
        list[(Int32)CdfId.PartitionW64] = Av1DefaultCdf.PartitionW64;
        list[(Int32)CdfId.PartitionW128] = Av1DefaultCdf.PartitionW128;
        list[(Int32)CdfId.Skip] = Av1DefaultCdf.Skip;
        list[(Int32)CdfId.IntraYMode] = Av1DefaultCdf.IntraFrameYMode;
        list[(Int32)CdfId.UvModeCflAllowed] = Av1DefaultCdf.UvModeCflAllowed;
        list[(Int32)CdfId.UvModeCflNotAllowed] = Av1DefaultCdf.UvModeCflNotAllowed;
        list[(Int32)CdfId.AngleDelta] = Av1DefaultCdf.AngleDelta;
        list[(Int32)CdfId.CflSign] = Av1DefaultCdf.CflSign;
        list[(Int32)CdfId.CflAlpha] = Av1DefaultCdf.CflAlpha;
        list[(Int32)CdfId.FilterIntra] = Av1DefaultCdf.FilterIntra;
        list[(Int32)CdfId.FilterIntraMode] = Av1DefaultCdf.FilterIntraMode;
        list[(Int32)CdfId.TxfmSplit] = Av1DefaultCdf.TxfmSplit;
        list[(Int32)CdfId.Tx8x8] = Av1DefaultCdf.Tx8x8;
        list[(Int32)CdfId.Tx16x16] = Av1DefaultCdf.Tx16x16;
        list[(Int32)CdfId.Tx32x32] = Av1DefaultCdf.Tx32x32;
        list[(Int32)CdfId.Tx64x64] = Av1DefaultCdf.Tx64x64;
        list[(Int32)CdfId.IntraTxTypeSet1] = Av1DefaultCdf.IntraTxTypeSet1;
        list[(Int32)CdfId.IntraTxTypeSet2] = Av1DefaultCdf.IntraTxTypeSet2;
        list[(Int32)CdfId.DeltaQ] = Av1DefaultCdf.DeltaQ;
        list[(Int32)CdfId.DeltaLf] = Av1DefaultCdf.DeltaLf;
        list[(Int32)CdfId.SegmentId] = Av1DefaultCdf.SegmentId;
        list[(Int32)CdfId.UseWiener] = Av1DefaultCdf.UseWiener;
        list[(Int32)CdfId.UseSgrproj] = Av1DefaultCdf.UseSgrproj;
        list[(Int32)CdfId.RestorationType] = Av1DefaultCdf.RestorationType;
        list[(Int32)CdfId.TxbSkip] = Av1DefaultCdf.TxbSkip;
        list[(Int32)CdfId.EobPt16] = Av1DefaultCdf.EobPt16;
        list[(Int32)CdfId.EobPt32] = Av1DefaultCdf.EobPt32;
        list[(Int32)CdfId.EobPt64] = Av1DefaultCdf.EobPt64;
        list[(Int32)CdfId.EobPt128] = Av1DefaultCdf.EobPt128;
        list[(Int32)CdfId.EobPt256] = Av1DefaultCdf.EobPt256;
        list[(Int32)CdfId.EobPt512] = Av1DefaultCdf.EobPt512;
        list[(Int32)CdfId.EobPt1024] = Av1DefaultCdf.EobPt1024;
        list[(Int32)CdfId.EobExtra] = Av1DefaultCdf.EobExtra;
        list[(Int32)CdfId.DcSign] = Av1DefaultCdf.DcSign;
        list[(Int32)CdfId.CoeffBase] = Av1DefaultCdf.CoeffBase;
        list[(Int32)CdfId.CoeffBaseEob] = Av1DefaultCdf.CoeffBaseEob;
        list[(Int32)CdfId.CoeffBr] = Av1DefaultCdf.CoeffBr;

        return list;
    }

    private static UInt16[][] BuildCdfs(Int32 qContext)
    {
        var result = new UInt16[CdfCount][];
        for (var i = 0; i < CdfCount; i++)
        {
            var source = _defaults[i];
            var perQ = _rowsPerQContext[i];
            if (perQ == 0)
            {
                result[i] = (UInt16[])source.Clone();
            }
            else
            {
                var width = _widths[i];
                var slice = new UInt16[perQ * width];
                Array.Copy(source, qContext * perQ * width, slice, 0, slice.Length);
                result[i] = slice;
            }
        }

        return result;
    }
    #endregion
}
