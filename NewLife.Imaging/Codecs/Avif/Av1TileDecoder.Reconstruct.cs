namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 帧内预测、反量化与重建</summary>
internal sealed partial class Av1TileDecoder
{
    #region 字段
    private readonly Int32[][] _planes = new Int32[PlaneCount][];
    private readonly Int32[] _planeWidths = new Int32[PlaneCount];
    private readonly Int32[] _planeHeights = new Int32[PlaneCount];
    private readonly Boolean[][] _blockDecoded = new Boolean[PlaneCount][];
    private Int32 _sbDim;
    private Int32 _maxLumaW;
    private Int32 _maxLumaH;
    private Av1TxType _planeTxType;

    #endregion

    #region 属性
    /// <summary>取重建后的平面像素（紧密排列）</summary>
    /// <param name="plane">平面序号：0 亮度，1/2 色度</param>
    /// <returns>像素缓冲</returns>
    public Int32[] GetPlane(Int32 plane) => _planes[plane];

    /// <summary>取平面宽度</summary>
    /// <param name="plane">平面序号</param>
    /// <returns>宽度</returns>
    public Int32 GetPlaneWidth(Int32 plane) => _planeWidths[plane];

    /// <summary>取平面高度</summary>
    /// <param name="plane">平面序号</param>
    /// <returns>高度</returns>
    public Int32 GetPlaneHeight(Int32 plane) => _planeHeights[plane];

    #endregion

    #region 初始化
    private void SetupPlanes()
    {
        // 末尾分区可能越过帧边界，按规范惯例额外留出填充区
        var lumaWidth = _frame.MiCols * MiSizeSamples + PlanePadding;
        var lumaHeight = _frame.MiRows * MiSizeSamples + PlanePadding;
        var planes = _sequence.Monochrome ? 1 : 3;

        for (var plane = 0; plane < PlaneCount; plane++)
        {
            var subX = plane > 0 ? _sequence.SubsamplingX : 0;
            var subY = plane > 0 ? _sequence.SubsamplingY : 0;
            _planeWidths[plane] = plane < planes ? lumaWidth >> subX : 0;
            _planeHeights[plane] = plane < planes ? lumaHeight >> subY : 0;
            _planes[plane] = new Int32[Math.Max(1, _planeWidths[plane] * _planeHeights[plane])];
        }

        _sbDim = (_sequence.Use128SuperBlock ? 32 : 16) + 2;
        for (var plane = 0; plane < PlaneCount; plane++) _blockDecoded[plane] = new Boolean[_sbDim * _sbDim];
    }

    private const Int32 PlanePadding = 64;

    private void ClearBlockDecoded(Int32 r, Int32 c, Int32 sbSize4)
    {
        for (var plane = 0; plane < PlaneCount; plane++)
        {
            if (_blockDecoded[plane] == null) continue;

            var subX = plane > 0 ? _sequence.SubsamplingX : 0;
            var subY = plane > 0 ? _sequence.SubsamplingY : 0;
            var sbWidth4 = (_miColEnd - c) >> subX;
            var sbHeight4 = (_miRowEnd - r) >> subY;
            for (var y = -1; y <= (sbSize4 >> subY); y++)
            {
                for (var x = -1; x <= (sbSize4 >> subX); x++)
                {
                    var value = y < 0 && x < sbWidth4 || x < 0 && y < sbHeight4;
                    _blockDecoded[plane][(y + 1) * _sbDim + x + 1] = value;
                }
            }

            _blockDecoded[plane][((sbSize4 >> subY) + 1) * _sbDim + 0] = false;
        }
    }

    private Boolean IsBlockDecoded(Int32 plane, Int32 row, Int32 col)
    {
        if (_blockDecoded[plane] == null) return false;
        if (row < -1 || col < -1 || row + 1 >= _sbDim || col + 1 >= _sbDim) return false;

        return _blockDecoded[plane][(row + 1) * _sbDim + col + 1];
    }

    private void SetBlockDecoded(Int32 plane, Int32 row, Int32 col)
    {
        if (_blockDecoded[plane] == null) return;
        if (row < -1 || col < -1 || row + 1 >= _sbDim || col + 1 >= _sbDim) return;

        _blockDecoded[plane][(row + 1) * _sbDim + col + 1] = true;
    }
    #endregion

    #region 预测
    private void PredictBlock(Int32 plane, Int32 startX, Int32 startY, Av1TxSize txSz, Int32 blockX, Int32 blockY,
        Int32 subBlockMiRow, Int32 subBlockMiCol, Int32 stepX, Int32 stepY, Int32 subX, Int32 subY)
    {
        var txWidth = Av1BlockGeometry.TxWidth(txSz);
        var txHeight = Av1BlockGeometry.TxHeight(txSz);
        var mode = plane == 0 ? _yMode : _uvMode == Av1IntraMode.UvCflPred ? Av1IntraMode.DcPred : _uvMode;
        var haveLeft = (plane == 0 ? _availL : _availLChroma) || blockX > 0;
        var haveAbove = (plane == 0 ? _availU : _availUChroma) || blockY > 0;
        var haveAboveRight = IsBlockDecoded(plane, (subBlockMiRow >> subY) - 1, (subBlockMiCol >> subX) + stepX);
        var haveBelowLeft = IsBlockDecoded(plane, (subBlockMiRow >> subY) + stepY, (subBlockMiCol >> subX) - 1);

        Av1IntraPredictor.Predict(_planes[plane], _planeWidths[plane], _planeHeights[plane],
            startX, startY, haveLeft, haveAbove, haveAboveRight, haveBelowLeft, mode, txWidth, txHeight,
            _sequence.BitDepth, plane == 0 ? _angleDeltaY : _angleDeltaUv, _sequence.EnableIntraEdgeFilter,
            GetFilterType(plane), plane == 0 && _useFilterIntra, _filterIntraMode);

        if (plane > 0 && _uvMode == Av1IntraMode.UvCflPred)
        {
            var alpha = plane == 1 ? _cflAlphaU : _cflAlphaV;
            Av1IntraPredictor.PredictCfl(_planes[plane], _planeWidths[plane], _planes[0], _planeWidths[0],
                startX, startY, _maxLumaW, _maxLumaH, _sequence.SubsamplingX, _sequence.SubsamplingY,
                txWidth, txHeight, alpha, _sequence.BitDepth);
        }
    }

    /// <summary>相邻块是否为平滑帧内模式（用于边缘滤波强度）</summary>
    private Boolean GetFilterType(Int32 plane)
    {
        var aboveSmooth = false;
        var leftSmooth = false;

        if (plane == 0 ? _availU : _availUChroma)
        {
            var r = _miRow - 1;
            var c = _miCol;
            if (plane > 0)
            {
                if (_sequence.SubsamplingX == 1 && (_miCol & 1) == 0) c++;
                if (_sequence.SubsamplingY == 1 && (_miRow & 1) != 0) r--;
            }

            aboveSmooth = IsSmooth(r, c, plane);
        }

        if (plane == 0 ? _availL : _availLChroma)
        {
            var r = _miRow;
            var c = _miCol - 1;
            if (plane > 0)
            {
                if (_sequence.SubsamplingX == 1 && (_miCol & 1) != 0) c--;
                if (_sequence.SubsamplingY == 1 && (_miRow & 1) == 0) r++;
            }

            leftSmooth = IsSmooth(r, c, plane);
        }

        return aboveSmooth || leftSmooth;
    }

    private Boolean IsSmooth(Int32 row, Int32 col, Int32 plane)
    {
        if (row < 0 || col < 0 || row >= _frame.MiRows || col >= _frame.MiCols) return false;

        var mode = plane == 0 ? _yModes[row * _frame.MiCols + col] : _uvModes[row * _frame.MiCols + col];

        return mode is Av1IntraMode.SmoothPred or Av1IntraMode.SmoothVPred or Av1IntraMode.SmoothHPred;
    }
    #endregion

    #region 重建
    private Int32 GetQIndex(Int32 segmentId)
    {
        var altQ = _frame.SegmentationEnabled && _frame.SegmentFeatures != null ? _frame.SegmentFeatures[segmentId][0] : 0;
        if (_frame.SegmentationEnabled && _frame.SegmentFeatures != null && _frame.SegmentFeatures[segmentId][0] != 0)
        {
            var qindex = _frame.DeltaQPresent ? _currentQIndex + altQ : _frame.BaseQIndex + altQ;

            return Clip3(0, 255, qindex);
        }

        if (_frame.DeltaQPresent) return _currentQIndex;

        return _frame.BaseQIndex;
    }

    private void Reconstruct(Int32 plane, Int32 startX, Int32 startY, Av1TxSize txSz)
    {
        var txWidth = Av1BlockGeometry.TxWidth(txSz);
        var txHeight = Av1BlockGeometry.TxHeight(txSz);
        var dqDenom = txSz is Av1TxSize.Tx32x32 or Av1TxSize.Tx16x32 or Av1TxSize.Tx32x16 or Av1TxSize.Tx16x64 or Av1TxSize.Tx64x16
            ? 2
            : txSz is Av1TxSize.Tx64x64 or Av1TxSize.Tx32x64 or Av1TxSize.Tx64x32 ? 4 : 1;
        var tw = Math.Min(32, txWidth);
        var th = Math.Min(32, txHeight);
        var bitDepth = _sequence.BitDepth;
        var qindex = GetQIndex(_segmentId);
        var dcDelta = plane == 0 ? _frame.DeltaQYDc : plane == 1 ? _frame.DeltaQUDc : _frame.DeltaQVDc;
        var acDelta = plane == 0 ? 0 : plane == 1 ? _frame.DeltaQUAc : _frame.DeltaQVAc;
        var dcQ = Av1QuantTables.DcQlookup[((bitDepth - 8) >> 1) * 256 + Clip3(0, 255, qindex + dcDelta)];
        var acQ = Av1QuantTables.AcQlookup[((bitDepth - 8) >> 1) * 256 + Clip3(0, 255, qindex + acDelta)];

        var qmLevel = 15;
        if (_frame.UsingQMatrix && !_lossless)
            qmLevel = plane == 0 ? _frame.QmY : plane == 1 ? _frame.QmU : _frame.QmV;
        var useMatrix = _frame.UsingQMatrix && _planeTxType < Av1TxType.Idtx && qmLevel < 15;
        var qmPlane = plane > 0 ? 1 : 0;
        var qmBase = (qmLevel * 2 + qmPlane) * Av1QuantTables.QuantizerMatrixTotalSize + Av1QuantTables.QmOffset[(Int32)txSz];
        var matrix = useMatrix ? Av1QuantTables.QuantizerMatrix : null;


        if (plane == 0)
        {
            var txWidth0 = Av1BlockGeometry.TxWidth(txSz);
            var txHeight0 = Av1BlockGeometry.TxHeight(txSz);
            for (var yy = 0; yy < txHeight0; yy += 4)
            {
                for (var xx = 0; xx < txWidth0; xx += 4)
                {
                    var unit = ((startY + yy) >> 2) * _frame.MiCols + ((startX + xx) >> 2);
                }
            }
        }
        var clippedMin = -(1 << (7 + bitDepth));
        var clippedMax = (1 << (7 + bitDepth)) - 1;
        var dequant = new Int32[txWidth * txHeight];
        for (var i = 0; i < th; i++)
        {
            for (var j = 0; j < tw; j++)
            {
                var q = i == 0 && j == 0 ? dcQ : acQ;
                var q2 = q;
                if (matrix != null) q2 = Av1Transforms.Round2(q * matrix[qmBase + i * tw + j], 5);

                var dq = _quant[i * tw + j] * q2;
                var sign = dq < 0 ? -1 : 1;
                var dq2 = sign * (Math.Abs(dq) & 0xFFFFFF) / dqDenom;
                dequant[i * txWidth + j] = dq2 < clippedMin ? clippedMin : dq2 > clippedMax ? clippedMax : dq2;
            }
        }

        var residual = new Int32[txWidth * txHeight];
        if (Environment.GetEnvironmentVariable("AV1_SKIP_RESIDUAL") != "1") Av1Transforms.Inverse2D(txSz, _planeTxType, _lossless, bitDepth, dequant, residual);

        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"block plane{plane} start={startX},{startY} tx={txSz} type={_planeTxType} q={qindex} dcq={dcQ} acq={acQ} skip={_skip} mode={_yMode} uv={_uvMode} matrix={useMatrix}/{qmLevel}");
            for (var i = 0; i < th; i++)
                for (var j = 0; j < tw; j++)
                    if (_quant[i * tw + j] != 0) sb.AppendLine($"  q[{i},{j}]={_quant[i * tw + j]} dq={dequant[i * txWidth + j]} res={residual[i * txWidth + j]}");
            for (var i = 0; i < Math.Min(4, txHeight); i++)
                sb.AppendLine("  res row" + i + ": " + String.Join(",", residual.Skip(i * txWidth).Take(Math.Min(8, txWidth))));
            var pl = _planes[plane];
            var pw = _planeWidths[plane];
            sb.AppendLine("  pred row0: " + String.Join(",", Enumerable.Range(0, Math.Min(16, txWidth)).Select(k => pl[(startY) * pw + startX + k])));
            sb.AppendLine("  pred col0: " + String.Join(",", Enumerable.Range(0, Math.Min(16, txHeight)).Select(k => pl[(startY + k) * pw + startX])));
            sb.AppendLine("  res col0 : " + String.Join(",", Enumerable.Range(0, Math.Min(16, txHeight)).Select(k => residual[k * txWidth])));
            sb.AppendLine("  leftcol  : " + String.Join(",", Enumerable.Range(0, Math.Min(16, txHeight)).Select(k => startX > 0 ? pl[(startY + k) * pw + startX - 1] : -1)));
            sb.AppendLine("  aboverow : " + String.Join(",", Enumerable.Range(0, Math.Min(16, txWidth)).Select(k => startY > 0 ? pl[(startY - 1) * pw + startX + k] : -1)));
        }

        var flipUd = _planeTxType is Av1TxType.FlipadstDct or Av1TxType.FlipadstAdst or Av1TxType.VFlipadst or Av1TxType.FlipadstFlipadst;
        var flipLr = _planeTxType is Av1TxType.DctFlipadst or Av1TxType.AdstFlipadst or Av1TxType.HFlipadst or Av1TxType.FlipadstFlipadst;
        var maxValue = (1 << bitDepth) - 1;
        var planeData = _planes[plane];
        var width = _planeWidths[plane];
        for (var i = 0; i < txHeight; i++)
        {
            var yy = flipUd ? txHeight - i - 1 : i;
            for (var j = 0; j < txWidth; j++)
            {
                var xx = flipLr ? txWidth - j - 1 : j;
                var index = (startY + yy) * width + startX + xx;
                var value = planeData[index] + residual[i * txWidth + j];
                planeData[index] = value < 0 ? 0 : value > maxValue ? maxValue : value;
            }
        }
    }
    #endregion
}







