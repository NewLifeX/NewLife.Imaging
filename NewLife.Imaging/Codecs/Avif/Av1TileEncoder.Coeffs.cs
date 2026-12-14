using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 瓦片编码器系数与上下文（与 <see cref="Av1TileDecoder"/> 对称）</summary>
internal sealed partial class Av1TileEncoder
{
    #region 系数编码
    private void WriteCoefficients(Int32 plane, Int32 startX, Int32 startY, Av1TxSize txSz, Int32[] quant, Int32 eob)
    {
        var x4 = startX >> 2;
        var y4 = startY >> 2;
        var w4 = Av1BlockGeometry.TxWidth(txSz) >> 2;
        var h4 = Av1BlockGeometry.TxHeight(txSz) >> 2;
        var txSzCtx = ((Int32)Av1BlockGeometry.TxSizeSqr(txSz) + (Int32)Av1BlockGeometry.TxSizeSqrUp(txSz) + 1) >> 1;
        var ptype = plane > 0 ? 1 : 0;
        var txWidth = Av1BlockGeometry.TxWidth(txSz);
        var txHeight = Av1BlockGeometry.TxHeight(txSz);

        _quant = _quant ?? new Int32[64 * 64];
        Array.Clear(_quant, 0, _quant.Length);
        _planeTxType = (Int32)Av1TxType.DctDct;
        var all = quant;

        // all_zero（txb_skip）
        var residualSize = Av1AdditionalTables.PlaneResidualSize(_miSize, plane > 0 ? _sequence.SubsamplingX : 0, plane > 0 ? _sequence.SubsamplingY : 0);
        var bw = Av1BlockGeometry.BlockWidth(residualSize);
        var bh = Av1BlockGeometry.BlockHeight(residualSize);
        var subX = plane > 0 ? _sequence.SubsamplingX : 0;
        var subY = plane > 0 ? _sequence.SubsamplingY : 0;
        var maxX4 = plane > 0 ? _frame.MiCols >> subX : _frame.MiCols;
        var maxY4 = plane > 0 ? _frame.MiRows >> subY : _frame.MiRows;

        var allZeroCtx = AllZeroContext(plane, x4, y4, w4, h4, bw, bh, txWidth, txHeight, maxX4, maxY4);

        var culLevel = 0;
        var dcCategory = 0;

        if (eob == 0)
        {
            Write(CdfId.TxbSkip, txSzCtx * 13 + allZeroCtx, 1);
        }
        else
        {
            Write(CdfId.TxbSkip, txSzCtx * 13 + allZeroCtx, 0);

            var txType = Av1TxType.DctDct;
            if (plane == 0)
            {
                var set = GetTxSet(txSz);
                var qidx = _frame.QIndexBySegment != null ? _frame.QIndexBySegment[_segmentId] : _frame.BaseQIndex;
                if (set > 0 && qidx > 0)
                {
                    var sqr = (Int32)Av1BlockGeometry.TxSizeSqr(txSz);
                    var dir = Av1IntraMode.DcPred;
                    Write(set == 1 ? CdfId.IntraTxTypeSet1 : CdfId.IntraTxTypeSet2, sqr * 13 + dir, 1);
                }
            }

            var scan = GetScan(txSz, txType);
            var eobMultisize = Math.Min(Av1BlockGeometry.TxWidthLog2(txSz), 5) + Math.Min(Av1BlockGeometry.TxHeightLog2(txSz), 5) - 4;
            var eobCtx = 0;

            var eobPt = EobPtFor(eob);
            var eobMax = eobMultisize switch
            {
                0 => 5,
                1 => 6,
                2 => 7,
                3 => 8,
                4 => 9,
                5 => 10,
                _ => 11,
            };
            if (eobPt > eobMax) eobPt = eobMax;
            switch (eobMultisize)
            {
                case 0: Write(CdfId.EobPt16, ptype * 2 + eobCtx, eobPt - 1); break;
                case 1: Write(CdfId.EobPt32, ptype * 2 + eobCtx, eobPt - 1); break;
                case 2: Write(CdfId.EobPt64, ptype * 2 + eobCtx, eobPt - 1); break;
                case 3: Write(CdfId.EobPt128, ptype * 2 + eobCtx, eobPt - 1); break;
                case 4: Write(CdfId.EobPt256, ptype * 2 + eobCtx, eobPt - 1); break;
                case 5: Write(CdfId.EobPt512, ptype, eobPt - 1); break;
                default: Write(CdfId.EobPt1024, ptype, eobPt - 1); break;
            }

            var eobBase = eobPt < 2 ? eobPt : (1 << (eobPt - 2)) + 1;
            var eobShift = Math.Max(-1, eobPt - 3);
            if (eobShift >= 0)
            {
                var extra = eob - eobBase;
                var extraBit = extra >= (1 << eobShift) ? 1 : 0;
                Write(CdfId.EobExtra, (txSzCtx * 2 + ptype) * 9 + (eobPt - 3), extraBit);
                if (extraBit != 0) extra -= 1 << eobShift;

                for (var i = 1; i < Math.Max(0, eobPt - 2); i++)
                {
                    var shift = Math.Max(0, eobPt - 2) - 1 - i;
                    var bit = (extra >> shift) & 1;
                    WriteLiteral(bit, 1);
                }
            }

            // 系数幅度
            for (var c = eob - 1; c >= 0; c--)
            {
                var pos = scan[c];
                var level = Math.Abs(all[pos]);
                if (c == eob - 1)
                {
                    var ctx = GetCoeffBaseCtx(plane, x4, y4, pos, c, true) - SigCoefContexts + 4;
                    Write(CdfId.CoeffBaseEob, (txSzCtx * 2 + ptype) * 4 + ctx, Math.Min(level, NumBaseLevels + 1) - 1);
                }
                else
                {
                    var ctx = GetCoeffBaseCtx(plane, x4, y4, pos, c, false);
                    Write(CdfId.CoeffBase, (txSzCtx * 2 + ptype) * SigCoefContexts + ctx, Math.Min(level, NumBaseLevels + 1));
                }

                if (level > NumBaseLevels)
                {
                    var brTxSzCtx = Math.Min(txSzCtx, (Int32)Av1TxSize.Tx32x32);
                    var remaining = level - NumBaseLevels;
                    for (var idx = 0; idx < CoeffBaseRange / (BrCdfSize - 1); idx++)
                    {
                        var brCtx = GetCoeffBrCtx(plane, x4, y4, pos);
                        var br = Math.Min(remaining, BrCdfSize - 1);
                        Write(CdfId.CoeffBr, ((brTxSzCtx * 2 + ptype) * 21) + brCtx, br);
                        remaining -= br;
                        if (br < BrCdfSize - 1) break;
                    }
                }

                // 解码器在该位置读完幅度后才写入 _quant，供后续（更低扫描序）上下文引用
                _quant[pos] = level;
            }

            // 符号 + golomb
            for (var c = 0; c < eob; c++)
            {
                var pos = scan[c];
                var level = Math.Abs(all[pos]);
                if (level == 0) continue;

                var negative = all[pos] < 0;
                if (c == 0)
                {
                    var ctx = GetDcSignCtx(plane, x4, y4, w4, h4);
                    Write(CdfId.DcSign, ptype * 3 + ctx, negative ? 1 : 0);
                }
                else
                {
                    WriteLiteral(negative ? 1 : 0, 1);
                }

                if (level > NumBaseLevels + CoeffBaseRange)
                {
                    var length = GolombLength(level - NumBaseLevels - CoeffBaseRange);
                    for (var i = 0; i < length - 1; i++) WriteLiteral(0, 1);
                    WriteLiteral(1, 1);
                    var x = level - NumBaseLevels - CoeffBaseRange;
                    for (var i = length - 2; i >= 0; i--) WriteLiteral((x >> i) & 1, 1);
                }
            }

            culLevel = 0;
            for (var c = 0; c < eob; c++) culLevel += Math.Abs(_quant[scan[c]]);
            culLevel = Math.Min(63, culLevel);
            if (_quant[0] != 0) dcCategory = _quant[0] < 0 ? 1 : 2;
        }

        // 更新上下文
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
    }

    private Int32 AllZeroContext(Int32 plane, Int32 x4, Int32 y4, Int32 w4, Int32 h4, Int32 bw, Int32 bh, Int32 txWidth, Int32 txHeight, Int32 maxX4, Int32 maxY4)
    {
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

            if (bw == txWidth && bh == txHeight) return 0;
            if (top == 0 && left == 0) return 1;
            if (top == 0 || left == 0) return 2 + (Math.Max(top, left) > 3 ? 1 : 0);
            if (Math.Max(top, left) <= 3) return 4;
            if (Math.Min(top, left) <= 3) return 5;

            return 6;
        }

        var above = 0;
        for (var i = 0; i < w4; i++)
        {
            if (x4 + i < maxX4)
            {
                above |= _aboveLevel[plane][x4 + i];
                above |= _aboveDc[plane][x4 + i];
            }
        }
        var leftv = 0;
        for (var i = 0; i < h4; i++)
        {
            if (y4 + i < maxY4)
            {
                leftv |= _leftLevel[plane][y4 + i];
                leftv |= _leftDc[plane][y4 + i];
            }
        }
        var ctx = (above != 0 ? 1 : 0) + (leftv != 0 ? 1 : 0) + 7;
        if (bw * bh > txWidth * txHeight) ctx += 3;

        return ctx;
    }

    private static Int32 EobPtFor(Int32 eob)
    {
        if (eob <= 1) return 1;

        // 每个 eobPt 可表示的最大 eob = 2^(pt-1)（pt>=2）；取能覆盖 eob 的最小 pt
        var pt = 2;
        while ((1 << (pt - 1)) < eob) pt++;

        // EobPt1024 表最多 11 个符号（eobPt 1..11）
        return pt > 11 ? 11 : pt;
    }

    private static Int32 GolombLength(Int32 x)
    {
        var length = 1;
        var v = x;
        while (v > 1)
        {
            v >>= 1;
            length++;
        }

        return length;
    }
    #endregion

    #region 系数上下文
    private Int32 GetTxSet(Av1TxSize txSz)
    {
        var sqrUp = Av1BlockGeometry.TxSizeSqrUp(txSz);
        if (sqrUp > Av1TxSize.Tx32x32) return 0;
        if (sqrUp == Av1TxSize.Tx32x32) return 0;
        if (_frame.ReducedTxSet) return 2;
        if (Av1BlockGeometry.TxSizeSqr(txSz) == Av1TxSize.Tx16x16) return 2;

        return 1;
    }

    private static Int32 GetTxClass(Av1TxType txType) => txType switch
    {
        Av1TxType.VDct or Av1TxType.VAdst or Av1TxType.VFlipadst => 2,
        Av1TxType.HDct or Av1TxType.HAdst or Av1TxType.HFlipadst => 1,
        _ => 0,
    };

    private static UInt16[] GetScan(Av1TxSize txSz, Av1TxType txType)
    {
        if (txSz == Av1TxSize.Tx16x64) return Av1ScanOrder.Get(16, 32);
        if (txSz == Av1TxSize.Tx64x16) return Av1ScanOrder.Get(32, 16);
        if (Av1BlockGeometry.TxSizeSqrUp(txSz) == Av1TxSize.Tx64x64) return Av1ScanOrder.Get(32, 32);

        var width = Av1BlockGeometry.TxWidth(txSz);
        var height = Av1BlockGeometry.TxHeight(txSz);
        if (txType == Av1TxType.Idtx) return Av1ScanOrder.Get(width, height);

        return Av1ScanOrder.Get(width, height);
    }

    private Int32 GetCoeffBaseCtx(Int32 plane, Int32 x4, Int32 y4, Int32 pos, Int32 c, Boolean isEob)
    {
        var adjTxSz = Av1BlockGeometry.AdjustedTxSize(plane == 0 ? _txSize : GetTxSize(plane, _txSize));
        var bwl = Av1BlockGeometry.TxWidthLog2(adjTxSz);
        var width = 1 << bwl;
        var height = Av1BlockGeometry.TxHeight(adjTxSz);

        if (isEob)
        {
            if (c == 0) return SigCoefContexts - 4;
            if (c <= (height << bwl) / 8) return SigCoefContexts - 3;
            if (c <= (height << bwl) / 4) return SigCoefContexts - 2;

            return SigCoefContexts - 1;
        }

        var txClass = 0;
        var row = pos >> bwl;
        var col = pos - (row << bwl);
        var mag = 0;
        for (var idx = 0; idx < 5; idx++)
        {
            var refRow = row + Av1AdditionalTables.SigRefDiffOffset(txClass, idx, 0);
            var refCol = col + Av1AdditionalTables.SigRefDiffOffset(txClass, idx, 1);
            if (refRow >= 0 && refCol >= 0 && refRow < height && refCol < width)
                mag += Math.Min(Math.Abs(_quant[(refRow << bwl) + refCol]), 3);
        }

        var ctx = Math.Min((mag + 1) >> 1, 4);
        if (row == 0 && col == 0) return 0;

        var txSzPlane = plane == 0 ? _txSize : GetTxSize(plane, _txSize);

        return ctx + Av1AdditionalTables.CoeffBaseCtxOffset(txSzPlane, Math.Min(row, 4), Math.Min(col, 4));
    }

    private Int32 GetCoeffBrCtx(Int32 plane, Int32 x4, Int32 y4, Int32 pos)
    {
        var adjTxSz = Av1BlockGeometry.AdjustedTxSize(plane == 0 ? _txSize : GetTxSize(plane, _txSize));
        var bwl = Av1BlockGeometry.TxWidthLog2(adjTxSz);
        var txw = Av1BlockGeometry.TxWidth(adjTxSz);
        var txh = Av1BlockGeometry.TxHeight(adjTxSz);
        var row = pos >> bwl;
        var col = pos - (row << bwl);

        var mag = 0;
        for (var idx = 0; idx < 3; idx++)
        {
            var refRow = row + Av1AdditionalTables.MagRefOffset(0, idx, 0);
            var refCol = col + Av1AdditionalTables.MagRefOffset(0, idx, 1);
            if (refRow >= 0 && refCol >= 0 && refRow < txh && refCol < 1 << bwl)
                mag += Math.Min(Math.Abs(_quant[refRow * txw + refCol]), CoeffBaseRange + NumBaseLevels + 1);
        }

        mag = Math.Min((mag + 1) >> 1, 6);
        if (pos == 0) return mag;

        return mag + (row < 2 && col < 2 ? 7 : 14);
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
    #endregion
}
