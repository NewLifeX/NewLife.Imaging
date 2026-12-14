using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 瓦片编码器语法生成（与 <see cref="Av1TileDecoder"/> 对称）</summary>
internal sealed partial class Av1TileEncoder
{
    #region 模式信息
    private void WriteModeInfo()
    {
        _skip = false;
        _uvMode = -1;
        _readDeltas = false;

        // skip 上下文
        var miCols = _frame.MiCols;
        var skipCtx = (_availU ? (_skips[(_miRow - 1) * miCols + _miCol] ? 1 : 0) : 0)
            + (_availL ? (_skips[_miRow * miCols + _miCol - 1] ? 1 : 0) : 0);
        Write(CdfId.Skip, skipCtx, 0);

        _segmentId = 0;

        // 亮度模式：在非方向候选里按残差能量挑选（方向模式需读写角度增量，暂不启用）
        _selectedYMode = SelectLumaMode();

        var aboveMode = _availU ? _yModes[(_miRow - 1) * miCols + _miCol] : Av1IntraMode.DcPred;
        var leftMode = _availL ? _yModes[_miRow * miCols + _miCol - 1] : Av1IntraMode.DcPred;
        var modeCtx = Av1AdditionalTables.IntraModeContext(aboveMode) * 5 + Av1AdditionalTables.IntraModeContext(leftMode);
        Write(CdfId.IntraYMode, modeCtx, _selectedYMode);

        // 色度模式：DC（在允许 CFL 的表里选 DC 符号 0）
        if (_hasChroma)
        {
            var residual = Av1AdditionalTables.PlaneResidualSize(_miSize, 1, 1);
            var lossless = false;
            var cflAllowed = lossless && residual == Av1BlockSize.Block4x4
                || !lossless && Math.Max(Av1BlockGeometry.BlockWidth(_miSize), Av1BlockGeometry.BlockHeight(_miSize)) <= 32;
            _uvMode = Av1IntraMode.DcPred;
            Write(cflAllowed ? CdfId.UvModeCflAllowed : CdfId.UvModeCflNotAllowed, _selectedYMode, Av1IntraMode.DcPred);
        }
    }

    /// <summary>非方向帧内亮度模式候选（无角度增量语法）</summary>
    private static readonly Int32[] _lumaModes =
    [
        Av1IntraMode.DcPred,
        Av1IntraMode.PaethPred,
        Av1IntraMode.SmoothPred,
        Av1IntraMode.SmoothVPred,
        Av1IntraMode.SmoothHPred,
    ];

    private Int32 SelectLumaMode()
    {
        var pw = _planeWidths[0];
        var ph = _planeHeights[0];
        var txSz = Av1BlockGeometry.MaxTxSizeRect(_miSize);
        var txW = Av1BlockGeometry.TxWidth(txSz);
        var txH = Av1BlockGeometry.TxHeight(txSz);
        var startX = _miCol * MiSizeSamples;
        var startY = _miRow * MiSizeSamples;
        if (startX + txW > pw || startY + txH > ph) return Av1IntraMode.DcPred;

        var haveLeft = startX > 0;
        var haveAbove = startY > 0;
        var haveAboveRight = startY > 0 && startX + txW < pw;
        var haveBelowLeft = startX > 0 && startY + txH < ph;
        var scratch = new Int32[pw * ph];
        var source = _source[0];
        var best = Av1IntraMode.DcPred;
        var bestCost = Int64.MaxValue;

        foreach (var mode in _lumaModes)
        {
            Array.Copy(_recon[0], scratch, pw * ph);
            Av1IntraPredictor.Predict(scratch, pw, ph, startX, startY, haveLeft, haveAbove, haveAboveRight, haveBelowLeft,
                mode, txW, txH, _bitDepth, 0, _sequence.EnableIntraEdgeFilter, false, false, 0);

            var cost = 0L;
            for (var i = 0; i < txH; i++)
            {
                for (var j = 0; j < txW; j++)
                {
                    var idx = (startY + i) * pw + startX + j;
                    cost += Math.Abs(source[idx] - scratch[idx]);
                }
            }

            if (cost < bestCost)
            {
                bestCost = cost;
                best = mode;
            }
        }

        return best;
    }
    #endregion

    #region 变换尺寸
    private void WriteBlockTxSize()
    {
        _txSize = Av1BlockGeometry.MaxTxSizeRect(_miSize);
        if (_miSize <= Av1BlockSize.Block4x4 || _frame.TxMode != 1) return;

        var maxTxDepth = Av1AdditionalTables.MaxTxDepth(_miSize);
        var maxTxWidth = Av1BlockGeometry.TxWidth(_txSize);
        var maxTxHeight = Av1BlockGeometry.TxHeight(_txSize);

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

        // 不拆分：写深度 0
        Write(id, ctx, 0);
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
    private void WriteResidual()
    {
        var widthChunks = Math.Max(1, Av1BlockGeometry.BlockWidth(_miSize) >> 6);
        var heightChunks = Math.Max(1, Av1BlockGeometry.BlockHeight(_miSize) >> 6);
        var planes = 1 + (_hasChroma ? 2 : 0);

        for (var chunkY = 0; chunkY < heightChunks; chunkY++)
        {
            for (var chunkX = 0; chunkX < widthChunks; chunkX++)
            {
                for (var plane = 0; plane < planes; plane++)
                {
                    var txSz = GetTxSize(plane, _txSize);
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
                            EncodeTransformBlock(plane, baseXBlock, baseYBlock, txSz, x + ((chunkX << 4) >> subX), y + ((chunkY << 4) >> subY));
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
    #endregion

    #region 变换块编码
    private void EncodeTransformBlock(Int32 plane, Int32 baseX, Int32 baseY, Av1TxSize txSz, Int32 x, Int32 y)
    {
        var startX = baseX + 4 * x;
        var startY = baseY + 4 * y;
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;

        var maxX = (_frame.MiCols * MiSizeSamples) >> subX;
        var maxY = (_frame.MiRows * MiSizeSamples) >> subY;
        if (startX >= maxX || startY >= maxY) return;

        var txW = Av1BlockGeometry.TxWidth(txSz);
        var txH = Av1BlockGeometry.TxHeight(txSz);

        // 预测：直接调用解码端预测器保证一致
        PredictPlane(plane, startX, startY, txSz);

        // 计算残差并正向变换 + 量化
        var residual = new Int32[txW * txH];
        var source = _source[plane];
        var recon = _recon[plane];
        var pw = _planeWidths[plane];
        for (var i = 0; i < txH; i++)
        {
            for (var j = 0; j < txW; j++)
            {
                var s = source[(startY + i) * pw + startX + j];
                var p = recon[(startY + i) * pw + startX + j];
                residual[i * txW + j] = s - p;
            }
        }

        var coeffs = new Int32[txW * txH];
        Av1ForwardTransforms.Forward2D(txSz, Av1TxType.DctDct, false, _bitDepth, residual, coeffs);

        var scan = Av1ScanOrder.Get(Math.Min(txW, txW), Math.Min(txH, txH));
        var quant = new Int32[txW * txH];
        var eob = Av1Quantizer.Quantize(coeffs, quant, txSz, _bitDepth, _baseQIndex, plane, scan);

        WriteCoefficients(plane, startX, startY, txSz, quant, eob);

        // 重建：反量化 + 逆变换 + 预测
        Reconstruct(plane, startX, startY, txSz, quant, eob);
    }

    private void PredictPlane(Int32 plane, Int32 startX, Int32 startY, Av1TxSize txSz)
    {
        var pw = _planeWidths[plane];
        var txW = Av1BlockGeometry.TxWidth(txSz);
        var txH = Av1BlockGeometry.TxHeight(txSz);
        var haveLeft = startX > 0;
        var haveAbove = startY > 0;
        var haveAboveRight = startY > 0 && startX + txW < pw;
        var haveBelowLeft = startX > 0 && startY + txH < _planeHeights[plane];

        Av1IntraPredictor.Predict(_recon[plane], pw, _planeHeights[plane], startX, startY,
            haveLeft, haveAbove, haveAboveRight, haveBelowLeft,
            plane == 0 ? _selectedYMode : Av1IntraMode.DcPred, txW, txH, _bitDepth, 0,
            _sequence.EnableIntraEdgeFilter, false, false, 0);
    }

    private void Reconstruct(Int32 plane, Int32 startX, Int32 startY, Av1TxSize txSz, Int32[] quant, Int32 eob)
    {
        var txW = Av1BlockGeometry.TxWidth(txSz);
        var txH = Av1BlockGeometry.TxHeight(txSz);
        var dc = Av1Quantizer.DcStep(_bitDepth, _baseQIndex);
        var ac = Av1Quantizer.AcStep(_bitDepth, _baseQIndex);
        var denom = Av1Quantizer.DqDenom(txSz);

        var dequant = new Int32[txW * txH];
        for (var i = 0; i < txW * txH; i++)
        {
            var q = i == 0 ? dc : ac;
            dequant[i] = quant[i] * q / denom;
        }

        var residual = new Int32[txW * txH];
        if (eob > 0) Av1Transforms.Inverse2D(txSz, Av1TxType.DctDct, false, _bitDepth, dequant, residual);

        var recon = _recon[plane];
        var pw = _planeWidths[plane];
        var maxValue = (1 << _bitDepth) - 1;
        for (var i = 0; i < txH; i++)
        {
            for (var j = 0; j < txW; j++)
            {
                var index = (startY + i) * pw + startX + j;
                var value = recon[index] + residual[i * txW + j];
                recon[index] = value < 0 ? 0 : value > maxValue ? maxValue : value;
            }
        }
    }
    #endregion
}
