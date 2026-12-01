namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 环路去块滤波</summary>
internal sealed partial class Av1TileDecoder
{
    #region 字段
    private const Int32 MaxLoopFilterLevel = 63;

    private readonly Av1TxSize[][] _lfTxSizes = new Av1TxSize[PlaneCount][];
    private readonly Byte[] _lfDeltaGrid;
    #endregion

    #region 初始化
    private void SetupLoopFilter()
    {
        for (var plane = 0; plane < PlaneCount; plane++)
        {
            var subX = plane > 0 ? _sequence.SubsamplingX : 0;
            var subY = plane > 0 ? _sequence.SubsamplingY : 0;
            var cols = _frame.MiCols >> subX;
            var rows = _frame.MiRows >> subY;
            var sizes = new Av1TxSize[cols * rows];
            for (var i = 0; i < sizes.Length; i++) sizes[i] = Av1TxSize.Tx4x4;
            _lfTxSizes[plane] = sizes;
        }
    }

    private void SaveDeltaLf(Int32 index)
    {
        for (var i = 0; i < 4; i++) _lfDeltaGrid[index * 4 + i] = (Byte)(SByte)Clip3(-MaxLoopFilterLevel, MaxLoopFilterLevel, _deltaLf[i]);
    }

    private void MarkLoopFilterTxSize(Int32 plane, Int32 startX, Int32 startY, Av1TxSize txSz)
    {
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;
        var cols = _frame.MiCols >> subX;
        var rows = _frame.MiRows >> subY;
        var width = Av1BlockGeometry.TxWidth(txSz);
        var height = Av1BlockGeometry.TxHeight(txSz);
        for (var y = startY >> 2; y <= (startY + height - 1) >> 2; y++)
        {
            if (y < 0 || y >= rows) continue;

            for (var x = startX >> 2; x <= (startX + width - 1) >> 2; x++)
            {
                if (x < 0 || x >= cols) continue;

                _lfTxSizes[plane][y * cols + x] = txSz;
            }
        }
    }
    #endregion

    #region 入口
    /// <summary>对整个帧应用环路去块滤波</summary>
    public void ApplyLoopFilter()
    {
        if (_frame.CodedLossless) return;

        var numPlanes = _sequence.Monochrome ? 1 : PlaneCount;
        for (var plane = 0; plane < numPlanes; plane++)
        {
            if (plane != 0 && _frame.LoopFilterLevel[plane] == 0) continue;

            for (var pass = 0; pass < 2; pass++)
            {
                var rowStep = plane == 0 ? 1 : 1 << _sequence.SubsamplingY;
                var colStep = plane == 0 ? 1 : 1 << _sequence.SubsamplingX;
                for (var row = 0; row < _frame.MiRows; row += rowStep)
                {
                    for (var col = 0; col < _frame.MiCols; col += colStep) LoopFilterEdge(plane, pass, row, col);
                }
            }
        }
    }

    private void LoopFilterEdge(Int32 plane, Int32 pass, Int32 row, Int32 col)
    {
        var subX = plane == 0 ? 0 : _sequence.SubsamplingX;
        var subY = plane == 0 ? 0 : _sequence.SubsamplingY;
        var dx = pass == 0 ? 1 : 0;
        var dy = pass == 0 ? 0 : 1;

        var x = col * MiSizeSamples;
        var y = row * MiSizeSamples;

        var prevRow = (row | subY) - (dy << subY);
        var prevCol = (col | subX) - (dx << subX);

        if (x >= _frame.FrameWidth || y >= _frame.FrameHeight) return;
        if (pass == 0 && x == 0) return;
        if (pass == 1 && y == 0) return;

        var xP = x >> subX;
        var yP = y >> subY;

        var miSize = (Av1BlockSize)_miSizes[row * _frame.MiCols + col];
        var txSz = GetLoopFilterTxSize(plane, row >> subY, col >> subX);
        var prevTxSz = GetLoopFilterTxSize(plane, prevRow >> subY, prevCol >> subX);
        var planeSize = PlaneResidualSize(miSize, subX, subY);
        var skip = _skips[row * _frame.MiCols + col];

        var isBlockEdge = pass == 0
            ? xP % Av1BlockGeometry.BlockWidth(planeSize) == 0
            : yP % Av1BlockGeometry.BlockHeight(planeSize) == 0;
        var isTxEdge = pass == 0
            ? xP % Av1BlockGeometry.TxWidth(txSz) == 0
            : yP % Av1BlockGeometry.TxHeight(txSz) == 0;
        if (!isTxEdge) return;
        if (!isBlockEdge && skip) return;

        var baseSize = pass == 0
            ? Math.Min(Av1BlockGeometry.TxWidth(prevTxSz), Av1BlockGeometry.TxWidth(txSz))
            : Math.Min(Av1BlockGeometry.TxHeight(prevTxSz), Av1BlockGeometry.TxHeight(txSz));
        var filterSize = Math.Min(plane == 0 ? 16 : 8, baseSize);

        ComputeLoopFilterParams(row, col, plane, pass, out var lvl, out var limit, out var blimit, out var thresh);
        if (lvl == 0) ComputeLoopFilterParams(prevRow, prevCol, plane, pass, out lvl, out limit, out blimit, out thresh);
        if (lvl <= 0) return;

        for (var i = 0; i < MiSizeSamples; i++) SampleFilter(plane, xP + dy * i, yP + dx * i, limit, blimit, thresh, dx, dy, filterSize);
    }
    #endregion

    #region 参数推导
    private Av1TxSize GetLoopFilterTxSize(Int32 plane, Int32 row, Int32 col)
    {
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;
        var cols = _frame.MiCols >> subX;
        var rows = _frame.MiRows >> subY;
        if (row < 0 || row >= rows || col < 0 || col >= cols) return Av1TxSize.Tx4x4;

        return _lfTxSizes[plane][row * cols + col];
    }

    private static Av1BlockSize PlaneResidualSize(Av1BlockSize size, Int32 subX, Int32 subY)
    {
        var width = Math.Max(MiSizeSamples, Av1BlockGeometry.BlockWidth(size) >> subX);
        var height = Math.Max(MiSizeSamples, Av1BlockGeometry.BlockHeight(size) >> subY);
        return BlockSizeFromSamples(width, height);
    }

    private static Av1BlockSize BlockSizeFromSamples(Int32 width, Int32 height)
    {
        // netstandard2.0/net45 没有泛型 GetValues(Type)，这两个目标不参与 AOT，保留反射重载
#if NET5_0_OR_GREATER
        foreach (var size in Enum.GetValues<Av1BlockSize>())
#else
        foreach (Av1BlockSize size in Enum.GetValues(typeof(Av1BlockSize)))
#endif
        {
            if (Av1BlockGeometry.BlockWidth(size) == width && Av1BlockGeometry.BlockHeight(size) == height) return size;
        }

        return Av1BlockSize.Block4x4;
    }

    private void ComputeLoopFilterParams(Int32 row, Int32 col, Int32 plane, Int32 pass,
        out Int32 lvl, out Int32 limit, out Int32 blimit, out Int32 thresh)
    {
        lvl = 0;
        if (row < 0 || row >= _frame.MiRows || col < 0 || col >= _frame.MiCols)
        {
            limit = 0;
            blimit = 0;
            thresh = 0;
            return;
        }

        var index = row * _frame.MiCols + col;
        var segment = _segmentIds[index];
        var deltaLF = _frame.DeltaLfMulti
            ? GetDeltaLf(index, plane == 0 ? pass : plane + 1)
            : GetDeltaLf(index, 0);

        var i = plane == 0 ? pass : plane + 1;
        var baseFilterLevel = Clip3(0, MaxLoopFilterLevel, deltaLF + _frame.LoopFilterLevel[i]);
        var lvlSeg = baseFilterLevel;

        // 分割特征：SEG_LVL_ALT_LF_Y_V 起依次对应各方向
        var feature = SegmentAltLfYv + i;
        if (_frame.SegmentationEnabled && IsSegmentFeatureActive(segment, feature))
        {
            lvlSeg += _frame.SegmentFeatures[segment][feature];
            lvlSeg = Clip3(0, MaxLoopFilterLevel, lvlSeg);
        }

        if (_frame.LoopFilterDeltaEnabled)
        {
            var nShift = lvlSeg >> 5;
            // 本解码器仅支持帧内，参考帧恒为 INTRA_FRAME
            lvlSeg += _frame.LoopFilterRefDeltas[0] << nShift;
            lvlSeg = Clip3(0, MaxLoopFilterLevel, lvlSeg);
        }

        lvl = lvlSeg;

        var sharpness = _frame.LoopFilterSharpness;
        var shift = sharpness > 4 ? 2 : sharpness > 0 ? 1 : 0;
        limit = sharpness > 0 ? Clip3(1, 9 - sharpness, lvl >> shift) : Math.Max(1, lvl >> shift);
        blimit = 2 * (lvl + 2) + limit;
        thresh = lvl >> 4;
    }

    private const Int32 SegmentAltLfYv = 1;

    private Boolean IsSegmentFeatureActive(Int32 segment, Int32 feature) =>
        _frame.SegmentFeatures != null && _frame.SegmentFeatures[segment][feature] != int.MinValue;

    private Int32 GetDeltaLf(Int32 index, Int32 slot) => slot switch
    {
        0 => (_lfDeltaGrid[index * 4] << 24) >> 24,
        1 => (_lfDeltaGrid[index * 4 + 1] << 24) >> 24,
        2 => (_lfDeltaGrid[index * 4 + 2] << 24) >> 24,
        _ => (_lfDeltaGrid[index * 4 + 3] << 24) >> 24,
    };
    #endregion

    #region 样点滤波
    private Int32 GetSample(Int32 plane, Int32 x, Int32 y)
    {
        var width = _planeWidths[plane];
        var height = _planeHeights[plane];
        if (x < 0) x = 0;
        else if (x >= width) x = width - 1;
        if (y < 0) y = 0;
        else if (y >= height) y = height - 1;

        return _planes[plane][y * width + x];
    }

    private void SetSample(Int32 plane, Int32 x, Int32 y, Int32 value)
    {
        var width = _planeWidths[plane];
        var height = _planeHeights[plane];
        if (x < 0 || x >= width || y < 0 || y >= height) return;

        _planes[plane][y * width + x] = value;
    }

    private void SampleFilter(Int32 plane, Int32 x, Int32 y, Int32 limit, Int32 blimit, Int32 thresh, Int32 dx, Int32 dy, Int32 filterSize)
    {
        var bitDepth = _sequence.BitDepth;
        var bdShift = bitDepth - 8;

        var q0 = GetSample(plane, x, y);
        var q1 = GetSample(plane, x + dx, y + dy);
        var q2 = GetSample(plane, x + dx * 2, y + dy * 2);
        var q3 = GetSample(plane, x + dx * 3, y + dy * 3);
        var p0 = GetSample(plane, x - dx, y - dy);
        var p1 = GetSample(plane, x - dx * 2, y - dy * 2);
        var p2 = GetSample(plane, x - dx * 3, y - dy * 3);
        var p3 = GetSample(plane, x - dx * 4, y - dy * 4);

        var hevMask = false;
        var threshBd = thresh << bdShift;
        if (Math.Abs(p1 - p0) > threshBd) hevMask = true;
        if (Math.Abs(q1 - q0) > threshBd) hevMask = true;

        var filterLen = filterSize == 4 ? 4 : plane != 0 ? 6 : filterSize == 8 ? 8 : 16;

        var limitBd = limit << bdShift;
        var blimitBd = blimit << bdShift;
        var mask = false;
        if (Math.Abs(p1 - p0) > limitBd) mask = true;
        if (Math.Abs(q1 - q0) > limitBd) mask = true;
        if (Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 > blimitBd) mask = true;
        if (filterLen >= 6)
        {
            if (Math.Abs(p2 - p1) > limitBd) mask = true;
            if (Math.Abs(q2 - q1) > limitBd) mask = true;
        }
        if (filterLen >= 8)
        {
            if (Math.Abs(p3 - p2) > limitBd) mask = true;
            if (Math.Abs(q3 - q2) > limitBd) mask = true;
        }
        if (mask) return;

        var thresholdBd = 1 << bdShift;
        var flatMask = true;
        if (filterSize >= 8)
        {
            if (Math.Abs(p1 - p0) > thresholdBd || Math.Abs(q1 - q0) > thresholdBd) flatMask = false;
            if (Math.Abs(p2 - p0) > thresholdBd || Math.Abs(q2 - q0) > thresholdBd) flatMask = false;
            if (filterLen >= 8 && (Math.Abs(p3 - p0) > thresholdBd || Math.Abs(q3 - q0) > thresholdBd)) flatMask = false;
        }

        if (filterSize == 4 || !flatMask)
        {
            NarrowFilter(plane, x, y, dx, dy, hevMask);
            return;
        }

        var log2Size = 3;
        if (filterSize != 8)
        {
            var p4 = GetSample(plane, x - dx * 5, y - dy * 5);
            var p5 = GetSample(plane, x - dx * 6, y - dy * 6);
            var p6 = GetSample(plane, x - dx * 7, y - dy * 7);
            var q4 = GetSample(plane, x + dx * 4, y + dy * 4);
            var q5 = GetSample(plane, x + dx * 5, y + dy * 5);
            var q6 = GetSample(plane, x + dx * 6, y + dy * 6);

            var flatMask2 = true;
            if (Math.Abs(p6 - p0) > thresholdBd || Math.Abs(q6 - q0) > thresholdBd) flatMask2 = false;
            if (Math.Abs(p5 - p0) > thresholdBd || Math.Abs(q5 - q0) > thresholdBd) flatMask2 = false;
            if (Math.Abs(p4 - p0) > thresholdBd || Math.Abs(q4 - q0) > thresholdBd) flatMask2 = false;
            if (flatMask2) log2Size = 4;
        }

        WideFilter(plane, x, y, dx, dy, log2Size);
    }

    private void NarrowFilter(Int32 plane, Int32 x, Int32 y, Int32 dx, Int32 dy, Boolean hevMask)
    {
        var bitDepth = _sequence.BitDepth;
        var offset = 0x80 << (bitDepth - 8);

        var q0 = GetSample(plane, x, y);
        var q1 = GetSample(plane, x + dx, y + dy);
        var p0 = GetSample(plane, x - dx, y - dy);
        var p1 = GetSample(plane, x - dx * 2, y - dy * 2);

        var ps1 = p1 - offset;
        var ps0 = p0 - offset;
        var qs0 = q0 - offset;
        var qs1 = q1 - offset;

        var filter = hevMask ? Filter4Clamp(bitDepth, ps1 - qs1) : 0;
        filter = Filter4Clamp(bitDepth, filter + 3 * (qs0 - ps0));
        var filter1 = Filter4Clamp(bitDepth, filter + 4) >> 3;
        var filter2 = Filter4Clamp(bitDepth, filter + 3) >> 3;
        var oq0 = Filter4Clamp(bitDepth, qs0 - filter1) + offset;
        var op0 = Filter4Clamp(bitDepth, ps0 + filter2) + offset;
        SetSample(plane, x, y, oq0);
        SetSample(plane, x - dx, y - dy, op0);

        if (hevMask) return;

        filter = Av1Transforms.Round2(filter1, 1);
        var oq1 = Filter4Clamp(bitDepth, qs1 - filter) + offset;
        var op1 = Filter4Clamp(bitDepth, ps1 + filter) + offset;
        SetSample(plane, x + dx, y + dy, oq1);
        SetSample(plane, x - dx * 2, y - dy * 2, op1);
    }

    private static Int32 Filter4Clamp(Int32 bitDepth, Int32 value) => Clip3(-(1 << (bitDepth - 1)), (1 << (bitDepth - 1)) - 1, value);

    private void WideFilter(Int32 plane, Int32 x, Int32 y, Int32 dx, Int32 dy, Int32 log2Size)
    {
        var n = log2Size == 4 ? 6 : plane == 0 ? 3 : 2;
        var n2 = log2Size == 3 && plane == 0 ? 0 : 1;

        var filtered = new Int32[2 * n];
        for (var i = -n; i < n; i++)
        {
            var t = 0;
            for (var j = -n; j <= n; j++)
            {
                var p = Clip3(-(n + 1), n, i + j);
                var tap = Math.Abs(j) <= n2 ? 2 : 1;
                t += GetSample(plane, x + p * dx, y + p * dy) * tap;
            }
            filtered[i + n] = Av1Transforms.Round2(t, log2Size);
        }

        for (var i = -n; i < n; i++) SetSample(plane, x + i * dx, y + i * dy, filtered[i + n]);
    }
    #endregion
}
