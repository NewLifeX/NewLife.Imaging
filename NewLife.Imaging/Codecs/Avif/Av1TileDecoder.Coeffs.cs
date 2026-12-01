namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 系数语法解码（对应规范 5.11.39「Coefficients syntax」）</summary>
internal sealed partial class Av1TileDecoder
{
    /// <summary>解码一个变换块的系数，返回 eob</summary>
    /// <param name="plane">平面：0 亮度，1/2 色度</param>
    /// <param name="startX">变换块起始列（平面样本坐标）</param>
    /// <param name="startY">变换块起始行（平面样本坐标）</param>
    /// <param name="txSz">变换尺寸</param>
    /// <returns>非零系数个数</returns>
    private Int32 DecodeCoefficients(Int32 plane, Int32 startX, Int32 startY, Av1TxSize txSz)
    {
        var miCols = _frame.MiCols;
        var x4 = startX >> 2;
        var y4 = startY >> 2;
        var w4 = Av1BlockGeometry.TxWidth(txSz) >> 2;
        var h4 = Av1BlockGeometry.TxHeight(txSz) >> 2;
        var txSzCtx = ((Int32)Av1BlockGeometry.TxSizeSqr(txSz) + (Int32)Av1BlockGeometry.TxSizeSqrUp(txSz) + 1) >> 1;
        var ptype = plane > 0 ? 1 : 0;
        var txWidth = Av1BlockGeometry.TxWidth(txSz);
        var txHeight = Av1BlockGeometry.TxHeight(txSz);
        var segEob = txSz is Av1TxSize.Tx16x64 or Av1TxSize.Tx64x16 ? 512 : Math.Min(1024, txWidth * txHeight);

        Array.Clear(_quant, 0, segEob);

        var eob = 0;
        var culLevel = 0;
        var dcCategory = 0;
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;

        // all_zero（txb_skip）
        var residualSize = Av1AdditionalTables.PlaneResidualSize(_miSize, subX, subY);
        var bw = Av1BlockGeometry.BlockWidth(residualSize);
        var bh = Av1BlockGeometry.BlockHeight(residualSize);
        var maxX4 = plane > 0 ? miCols >> subX : miCols;
        var maxY4 = plane > 0 ? _frame.MiRows >> subY : _frame.MiRows;
        Int32 allZeroCtx;
        if (plane == 0)
        {
            var top = 0;
            for (var k = 0; k < w4; k++)
            {
                if (x4 + k < maxX4) top = Math.Max(top, _aboveLevel[plane][x4 + k]);
            }
            var left = 0;
            for (var k = 0; k < h4; k++)
            {
                if (y4 + k < maxY4) left = Math.Max(left, _leftLevel[plane][y4 + k]);
            }
            top = Math.Min(top, 255);
            left = Math.Min(left, 255);

            if (bw == txWidth && bh == txHeight)
                allZeroCtx = 0;
            else if (top == 0 && left == 0)
                allZeroCtx = 1;
            else if (top == 0 || left == 0)
                allZeroCtx = 2 + (Math.Max(top, left) > 3 ? 1 : 0);
            else if (Math.Max(top, left) <= 3)
                allZeroCtx = 4;
            else if (Math.Min(top, left) <= 3)
                allZeroCtx = 5;
            else
                allZeroCtx = 6;
        }
        else
        {
            var above = 0;
            for (var i = 0; i < w4; i++)
            {
                if (x4 + i < maxX4)
                {
                    above |= _aboveLevel[plane][x4 + i];
                    above |= _aboveDc[plane][x4 + i];
                }
            }
            var left = 0;
            for (var i = 0; i < h4; i++)
            {
                if (y4 + i < maxY4)
                {
                    left |= _leftLevel[plane][y4 + i];
                    left |= _leftDc[plane][y4 + i];
                }
            }
            allZeroCtx = (above != 0 ? 1 : 0) + (left != 0 ? 1 : 0) + 7;
            if (bw * bh > txWidth * txHeight) allZeroCtx += 3;
        }

        var allZero = Read(CdfId.TxbSkip, txSzCtx * 13 + allZeroCtx) != 0;

        var txType = Av1TxType.DctDct;
        if (allZero)
        {
            if (plane == 0) SetTxTypes(x4, y4, w4, h4, Av1TxType.DctDct);
        }
        else
        {
            if (plane == 0) txType = ReadTransformType(x4, y4, txSz);
            txType = ComputeTxType(plane, txSz, x4, y4);
            _planeTxType = txType;

            var scan = GetScan(txSz, txType);
            var eobMultisize = Math.Min(Av1BlockGeometry.TxWidthLog2(txSz), 5) + Math.Min(Av1BlockGeometry.TxHeightLog2(txSz), 5) - 4;
            var txClass = GetTxClass(txType);
            var eobCtx = txClass == Av1TxClass.TwoD ? 0 : 1;

            var eobPt = eobMultisize switch
            {
                0 => Read(CdfId.EobPt16, ptype * 2 + eobCtx) + 1,
                1 => Read(CdfId.EobPt32, ptype * 2 + eobCtx) + 1,
                2 => Read(CdfId.EobPt64, ptype * 2 + eobCtx) + 1,
                3 => Read(CdfId.EobPt128, ptype * 2 + eobCtx) + 1,
                4 => Read(CdfId.EobPt256, ptype * 2 + eobCtx) + 1,
                5 => Read(CdfId.EobPt512, ptype) + 1,
                _ => Read(CdfId.EobPt1024, ptype) + 1,
            };

            eob = eobPt < 2 ? eobPt : (1 << (eobPt - 2)) + 1;
            var eobShift = Math.Max(-1, eobPt - 3);
            if (eobShift >= 0)
            {
                var eobExtra = Read(CdfId.EobExtra, (txSzCtx * 2 + ptype) * 9 + (eobPt - 3));
                if (eobExtra != 0) eob += 1 << eobShift;

                for (var i = 1; i < Math.Max(0, eobPt - 2); i++)
                {
                    var shift = Math.Max(0, eobPt - 2) - 1 - i;
                    if (_symbols.ReadLiteral(1) != 0) eob += 1 << shift;
                }
            }

            if (eob > segEob || eob > scan.Length) throw new InvalidDataException("AV1 eob 超出变换块容量。");

            for (var c = eob - 1; c >= 0; c--)
            {
                var pos = scan[c];
                Int32 level;
                if (c == eob - 1)
                {
                    var ctx = GetCoeffBaseCtx(txSz, plane, x4, y4, pos, c, true) - SigCoefContexts + 4;
                    level = Read(CdfId.CoeffBaseEob, (txSzCtx * 2 + ptype) * 4 + ctx) + 1;
                }
                else
                {
                    var ctx = GetCoeffBaseCtx(txSz, plane, x4, y4, pos, c, false);
                    level = Read(CdfId.CoeffBase, (txSzCtx * 2 + ptype) * SigCoefContexts + ctx);
                }

                if (level > NumBaseLevels)
                {
                    var brTxSzCtx = Math.Min(txSzCtx, (Int32)Av1TxSize.Tx32x32);
                    for (var idx = 0; idx < CoeffBaseRange / (BrCdfSize - 1); idx++)
                    {
                        var brCtx = GetCoeffBrCtx(txSz, plane, x4, y4, pos, txType);
                        var br = Read(CdfId.CoeffBr, ((brTxSzCtx * 2 + ptype) * 21) + brCtx);
                        level += br;
                        if (br < BrCdfSize - 1) break;
                    }
                }

                _quant[pos] = level;
            }

            for (var c = 0; c < eob; c++)
            {
                var pos = scan[c];
                Int32 sign;
                if (_quant[pos] != 0)
                {
                    if (c == 0)
                    {
                        var ctx = GetDcSignCtx(plane, x4, y4, w4, h4);
                        sign = Read(CdfId.DcSign, ptype * 3 + ctx);
                    }
                    else
                    {
                        sign = _symbols.ReadLiteral(1);
                    }
                }
                else
                {
                    sign = 0;
                }

                if (_quant[pos] > NumBaseLevels + CoeffBaseRange)
                {
                    var length = 0;
                    while (true)
                    {
                        length++;
                        if (_symbols.ReadLiteral(1) != 0) break;
                        if (length > 20) throw new InvalidDataException("AV1 golomb 长度过大。");
                    }
                    var x = 1;
                    for (var i = length - 2; i >= 0; i--) x = (x << 1) | _symbols.ReadLiteral(1);
                    _quant[pos] = x + CoeffBaseRange + NumBaseLevels;
                }

                if (pos == 0 && _quant[pos] > 0) dcCategory = sign != 0 ? 1 : 2;

                _quant[pos] &= 0xFFFFF;
                culLevel += _quant[pos];
                if (sign != 0) _quant[pos] = -_quant[pos];
            }

            culLevel = Math.Min(63, culLevel);
        }

        for (var i = 0; i < w4; i++)
        {
            if (x4 + i >= _aboveLevel[plane].Length) continue;

            _aboveLevel[plane][x4 + i] = culLevel;
            _aboveDc[plane][x4 + i] = dcCategory;
        }

        for (var i = 0; i < h4; i++)
        {
            if (y4 + i >= _leftLevel[plane].Length) continue;

            _leftLevel[plane][y4 + i] = culLevel;
            _leftDc[plane][y4 + i] = dcCategory;
        }

        return eob;
    }

    /// <summary>写入变换类型网格，块越出帧边界时跳过越界部分</summary>
    private void SetTxTypes(Int32 x4, Int32 y4, Int32 w4, Int32 h4, Av1TxType txType)
    {
        var miCols = _frame.MiCols;
        var miRows = _frame.MiRows;
        for (var i = 0; i < w4; i++)
        {
            for (var j = 0; j < h4; j++)
            {
                if (x4 + i >= miCols || y4 + j >= miRows) continue;

                _txTypes[(y4 + j) * miCols + x4 + i] = (Int32)txType;
            }
        }
    }

    /// <summary>读取变换类型（仅亮度）</summary>
    private Av1TxType ReadTransformType(Int32 x4, Int32 y4, Av1TxSize txSz)
    {
        var set = GetTxSet(txSz);
        var qindex = _frame.QIndexBySegment != null ? _frame.QIndexBySegment[_segmentId] : _frame.BaseQIndex;
        var txType = Av1TxType.DctDct;
        if (set > 0 && qindex > 0)
        {
            var intraDir = _useFilterIntra ? Av1AdditionalTables.FilterIntraModeToIntraDir(_filterIntraMode) : _yMode;
            var sqr = (Int32)Av1BlockGeometry.TxSizeSqr(txSz);
            var index = Read(set == 1 ? CdfId.IntraTxTypeSet1 : CdfId.IntraTxTypeSet2, sqr * 13 + intraDir);
            txType = Av1AdditionalTables.IntraTxTypeFromInvSet(set, index);
        }

        var w4 = Av1BlockGeometry.TxWidth(txSz) >> 2;
        var h4 = Av1BlockGeometry.TxHeight(txSz) >> 2;
        SetTxTypes(x4, y4, w4, h4, txType);

        return txType;
    }

    private Av1TxType ComputeTxType(Int32 plane, Av1TxSize txSz, Int32 x4, Int32 y4)
    {
        var txSzSqrUp = Av1BlockGeometry.TxSizeSqrUp(txSz);
        if (_lossless || txSzSqrUp > Av1TxSize.Tx32x32) return Av1TxType.DctDct;

        if (plane == 0) return (Av1TxType)_txTypes[y4 * _frame.MiCols + x4];

        var set = GetTxSet(txSz);
        var txType = Av1AdditionalTables.ModeToTxfm(_uvMode);
        if (!Av1AdditionalTables.IsTxTypeInIntraSet(set, txType)) return Av1TxType.DctDct;

        return txType;
    }

    /// <summary>帧内变换集合：0 仅 DCT、1 INTRA_1、2 INTRA_2</summary>
    private Int32 GetTxSet(Av1TxSize txSz)
    {
        var sqrUp = Av1BlockGeometry.TxSizeSqrUp(txSz);
        if (sqrUp > Av1TxSize.Tx32x32) return 0;
        if (sqrUp == Av1TxSize.Tx32x32) return 0;
        if (_frame.ReducedTxSet) return 2;
        if (Av1BlockGeometry.TxSizeSqr(txSz) == Av1TxSize.Tx16x16) return 2;

        return 1;
    }

    private static Av1TxClass GetTxClass(Av1TxType txType) => txType switch
    {
        Av1TxType.VDct or Av1TxType.VAdst or Av1TxType.VFlipadst => Av1TxClass.Vert,
        Av1TxType.HDct or Av1TxType.HAdst or Av1TxType.HFlipadst => Av1TxClass.Horiz,
        _ => Av1TxClass.TwoD,
    };

    private static UInt16[] GetScan(Av1TxSize txSz, Av1TxType txType)
    {
        if (txSz == Av1TxSize.Tx16x64) return Av1ScanOrder.Get(16, 32);
        if (txSz == Av1TxSize.Tx64x16) return Av1ScanOrder.Get(32, 16);
        if (Av1BlockGeometry.TxSizeSqrUp(txSz) == Av1TxSize.Tx64x64) return Av1ScanOrder.Get(32, 32);

        var width = Av1BlockGeometry.TxWidth(txSz);
        var height = Av1BlockGeometry.TxHeight(txSz);
        if (txType == Av1TxType.Idtx) return Av1ScanOrder.Get(width, height);

        var preferRow = txType is Av1TxType.VDct or Av1TxType.VAdst or Av1TxType.VFlipadst;
        var preferCol = txType is Av1TxType.HDct or Av1TxType.HAdst or Av1TxType.HFlipadst;
        if (preferRow) return Av1ScanOrder.GetMrow(width, height) ?? BuildRasterScan(width, height, false);
        if (preferCol) return BuildRasterScan(width, height, true);

        return Av1ScanOrder.Get(width, height);
    }

    /// <summary>按规范的 Mcol_Scan 表构造列优先扫描（等价于规范附录表的机械展开）</summary>
    private static UInt16[] BuildRasterScan(Int32 width, Int32 height, Boolean columnMajor)
    {
        var result = new UInt16[width * height];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = columnMajor
                ? (UInt16)((i % height) * width + i / height)
                : (UInt16)((i % width) * height + i / width);
        }

        return result;
    }

    private Int32 GetCoeffBaseCtx(Av1TxSize txSz, Int32 plane, Int32 x4, Int32 y4, Int32 pos, Int32 c, Boolean isEob)
    {
        var adjTxSz = Av1BlockGeometry.AdjustedTxSize(txSz);
        var bwl = Av1BlockGeometry.TxWidthLog2(adjTxSz);
        var width = 1 << bwl;
        var height = Av1BlockGeometry.TxHeight(adjTxSz);
        var txType = ComputeTxType(plane, txSz, x4, y4);

        if (isEob)
        {
            if (c == 0) return SigCoefContexts - 4;
            if (c <= (height << bwl) / 8) return SigCoefContexts - 3;
            if (c <= (height << bwl) / 4) return SigCoefContexts - 2;

            return SigCoefContexts - 1;
        }

        var txClass = GetTxClass(txType);
        var row = pos >> bwl;
        var col = pos - (row << bwl);
        var mag = 0;
        for (var idx = 0; idx < 5; idx++)
        {
            var refRow = row + Av1AdditionalTables.SigRefDiffOffset((Int32)txClass, idx, 0);
            var refCol = col + Av1AdditionalTables.SigRefDiffOffset((Int32)txClass, idx, 1);
            if (refRow >= 0 && refCol >= 0 && refRow < height && refCol < width)
                mag += Math.Min(Math.Abs(_quant[(refRow << bwl) + refCol]), 3);
        }

        var ctx = Math.Min((mag + 1) >> 1, 4);
        if (txClass == Av1TxClass.TwoD)
        {
            if (row == 0 && col == 0) return 0;

            return ctx + Av1AdditionalTables.CoeffBaseCtxOffset(txSz, Math.Min(row, 4), Math.Min(col, 4));
        }

        var index = txClass == Av1TxClass.Vert ? row : col;

        return ctx + Av1AdditionalTables.CoeffBasePosCtxOffset(Math.Min(index, 2));
    }

    private Int32 GetCoeffBrCtx(Av1TxSize txSz, Int32 plane, Int32 x4, Int32 y4, Int32 pos, Av1TxType txType)
    {
        var adjTxSz = Av1BlockGeometry.AdjustedTxSize(txSz);
        var bwl = Av1BlockGeometry.TxWidthLog2(adjTxSz);
        var txw = Av1BlockGeometry.TxWidth(adjTxSz);
        var txh = Av1BlockGeometry.TxHeight(adjTxSz);
        var row = pos >> bwl;
        var col = pos - (row << bwl);
        var txClass = GetTxClass(txType);

        var mag = 0;
        for (var idx = 0; idx < 3; idx++)
        {
            var refRow = row + Av1AdditionalTables.MagRefOffset((Int32)txClass, idx, 0);
            var refCol = col + Av1AdditionalTables.MagRefOffset((Int32)txClass, idx, 1);
            if (refRow >= 0 && refCol >= 0 && refRow < txh && refCol < 1 << bwl)
                mag += Math.Min(_quant[refRow * txw + refCol], CoeffBaseRange + NumBaseLevels + 1);
        }

        mag = Math.Min((mag + 1) >> 1, 6);
        if (pos == 0) return mag;

        if (txClass == Av1TxClass.TwoD) return mag + (row < 2 && col < 2 ? 7 : 14);
        if (txClass == Av1TxClass.Horiz) return mag + (col == 0 ? 7 : 14);

        return mag + (row == 0 ? 7 : 14);
    }

    private Int32 GetDcSignCtx(Int32 plane, Int32 x4, Int32 y4, Int32 w4, Int32 h4)
    {
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;
        var maxX4 = plane > 0 ? _frame.MiCols >> subX : _frame.MiCols;
        var maxY4 = plane > 0 ? _frame.MiRows >> subY : _frame.MiRows;

        var dcSign = 0;
        for (var k = 0; k < w4; k++)
        {
            if (x4 + k >= maxX4) continue;

            var sign = _aboveDc[plane][x4 + k];
            if (sign == 1) dcSign--;
            else if (sign == 2) dcSign++;
        }

        for (var k = 0; k < h4; k++)
        {
            if (y4 + k >= maxY4) continue;

            var sign = _leftDc[plane][y4 + k];
            if (sign == 1) dcSign--;
            else if (sign == 2) dcSign++;
        }

        return dcSign < 0 ? 1 : dcSign > 0 ? 2 : 0;
    }
}
