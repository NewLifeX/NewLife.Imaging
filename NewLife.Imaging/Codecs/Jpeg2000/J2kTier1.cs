namespace NewLife.Imaging.Codecs.Jpeg2000;

/// <summary>EBCOT tier-1 编解码</summary>
/// <remarks>
/// 上下文与扫描顺序对齐 ISO 15444-1 附录 D 与 OpenJPEG 的参考实现。
/// 解码输出为两倍定标（与 OpenJPEG 一致），可逆路径由调用方除以 2 还原。
/// </remarks>
internal static class J2kTier1
{
    private const Int32 CtxZc = 0;
    private const Int32 CtxSc = 9;
    private const Int32 CtxMag = 14;
    private const Int32 CtxAgg = 17;
    private const Int32 CtxUni = 18;

    #region 解码
    /// <summary>解码一个码块</summary>
    /// <param name="cblk">码块</param>
    /// <param name="tileData">瓦片数据</param>
    /// <param name="bandNo">子带编号</param>
    /// <param name="cblkStyle">码块样式</param>
    /// <returns>两倍定标系数</returns>
    public static Int32[] Decode(J2kCodeBlock cblk, Byte[] tileData, Int32 bandNo, Int32 cblkStyle)
    {
        var w = cblk.Width;
        var h = cblk.Height;
        if (w <= 0 || h <= 0) return [];

        var coef = new Int32[w * h];
        var flags = new Tier1Flags(w, h);

        var bpno = cblk.NumBps - 1;
        var passtype = 2;

        foreach (var seg in cblk.Segments)
        {
            var raw = bpno <= cblk.NumBps - 1 - 4 && passtype < 2 && (cblkStyle & 0x01) != 0;
            var data = Concat(seg, tileData, out var offset, out var length);

            J2kMqDecoder mq = null;
            J2kRawDecoder rawDecoder = null;
            if (raw && length > 0)
                rawDecoder = new J2kRawDecoder(data, offset, length);
            else
                mq = new J2kMqDecoder(data, offset, length);

            for (var pass = 0; pass < seg.Passes; pass++)
            {
                switch (passtype)
                {
                    case 0: DecodeSigPass(coef, flags, w, h, bandNo, bpno + 1, mq, rawDecoder); break;
                    case 1: DecodeRefPass(coef, flags, w, h, bpno + 1, mq, rawDecoder); break;
                    default:
                        DecodeCleanupPass(coef, flags, w, h, bandNo, bpno + 1, mq, rawDecoder, (cblkStyle & 0x20) != 0);
                        break;
                }

                if ((cblkStyle & 0x02) != 0 && mq != null)
                {
                    mq.Reset();
                }

                if (++passtype == 3)
                {
                    passtype = 0;
                    bpno--;
                }
            }
        }

        return coef;
    }

    private static Byte[] Concat(J2kSegment seg, Byte[] tileData, out Int32 offset, out Int32 length)
    {
        length = seg.Length;
        offset = 0;
        if (seg.Pieces.Count == 0) return [];

        if (seg.Pieces.Count == 1)
        {
            offset = seg.Pieces[0].Offset;

            return tileData;
        }

        var data = new Byte[seg.Length];
        var pos = 0;
        foreach (var piece in seg.Pieces)
        {
            Buffer.BlockCopy(tileData, piece.Offset, data, pos, piece.Length);
            pos += piece.Length;
        }

        return data;
    }

    private static void DecodeSigPass(Int32[] coef, Tier1Flags flags, Int32 w, Int32 h, Int32 bandNo, Int32 bpno, J2kMqDecoder mq, J2kRawDecoder raw)
    {
        var one = 1 << bpno;
        var half = one >> 1;
        var onePlusHalf = one | half;

        for (var k = 0; k < h; k += 4)
        {
            var jEnd = Math.Min(k + 4, h);
            for (var i = 0; i < w; i++)
            {
                for (var j = k; j < jEnd; j++)
                {
                    var idx = j * w + i;
                    if (flags.Sig[idx] || flags.Visited[idx] || !flags.HasNeighbor(w, h, i, j)) continue;

                    var bit = DecodeBit(mq, raw, flags.ZcContext(w, h, i, j, bandNo));
                    if (bit != 0)
                    {
                        var sign = DecodeBit(mq, raw, flags.ScContext(w, h, i, j)) ^ flags.SignPrediction(w, h, i, j);
                        coef[idx] = sign != 0 ? -onePlusHalf : onePlusHalf;
                        flags.SetSignificant(w, h, i, j, sign != 0);
                    }

                    flags.Visited[idx] = true;
                }
            }
        }
    }

    private static void DecodeRefPass(Int32[] coef, Tier1Flags flags, Int32 w, Int32 h, Int32 bpno, J2kMqDecoder mq, J2kRawDecoder raw)
    {
        var one = 1 << bpno;
        var posHalf = one >> 1;
        var negHalf = bpno > 0 ? -posHalf : -1;

        for (var k = 0; k < h; k += 4)
        {
            var jEnd = Math.Min(k + 4, h);
            for (var i = 0; i < w; i++)
            {
                for (var j = k; j < jEnd; j++)
                {
                    var idx = j * w + i;
                    if (!flags.Sig[idx] || flags.Visited[idx]) continue;

                    var bit = DecodeBit(mq, raw, flags.MagContext(w, h, i, j));
                    var t = bit != 0 ? posHalf : negHalf;
                    coef[idx] += coef[idx] < 0 ? -t : t;
                    flags.Refined[idx] = true;
                }
            }
        }
    }

    private static void DecodeCleanupPass(Int32[] coef, Tier1Flags flags, Int32 w, Int32 h, Int32 bandNo, Int32 bpno, J2kMqDecoder mq, J2kRawDecoder raw, Boolean segsym)
    {
        var one = 1 << bpno;
        var half = one >> 1;
        var onePlusHalf = one | half;

        for (var k = 0; k < h; k += 4)
        {
            var jEnd = Math.Min(k + 4, h);
            var full = jEnd - k == 4;
            for (var i = 0; i < w; i++)
            {
                var agg = full;
                if (agg)
                {
                    for (var j = k; j < jEnd; j++)
                    {
                        var idx = j * w + i;
                        if (flags.Sig[idx] || flags.Visited[idx] || flags.HasNeighbor(w, h, i, j))
                        {
                            agg = false;
                            break;
                        }
                    }
                }

                var runLen = 0;
                if (agg)
                {
                    var bit = DecodeBit(mq, raw, CtxAgg);
                    if (bit == 0)
                    {
                        for (var j = k; j < jEnd; j++) flags.Visited[j * w + i] = false;
                        continue;
                    }

                    var r1 = DecodeBit(mq, raw, CtxUni);
                    var r2 = DecodeBit(mq, raw, CtxUni);
                    runLen = (r1 << 1) | r2;
                }

                for (var j = k + runLen; j < jEnd; j++)
                {
                    var idx = j * w + i;
                    if (agg && j == k + runLen)
                    {
                        var sign = DecodeBit(mq, raw, flags.ScContext(w, h, i, j)) ^ flags.SignPrediction(w, h, i, j);
                        coef[idx] = sign != 0 ? -onePlusHalf : onePlusHalf;
                        flags.SetSignificant(w, h, i, j, sign != 0);
                    }
                    else if (!flags.Sig[idx] && !flags.Visited[idx])
                    {
                        var bit = DecodeBit(mq, raw, flags.ZcContext(w, h, i, j, bandNo));
                        if (bit != 0)
                        {
                            var sign = DecodeBit(mq, raw, flags.ScContext(w, h, i, j)) ^ flags.SignPrediction(w, h, i, j);
                            coef[idx] = sign != 0 ? -onePlusHalf : onePlusHalf;
                            flags.SetSignificant(w, h, i, j, sign != 0);
                        }
                    }

                    flags.Visited[idx] = false;
                }
            }
        }

        if (segsym)
        {
            var v = 0;
            for (var i = 0; i < 4; i++) v = (v << 1) | DecodeBit(mq, raw, CtxUni);
        }
    }

    private static Int32 DecodeBit(J2kMqDecoder mq, J2kRawDecoder raw, Int32 ctx) => mq != null ? mq.Decode(ctx) : raw.ReadBit();
    #endregion

    #region 编码
    /// <summary>编码一个码块</summary>
    /// <param name="coefficients">系数</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="bandNo">子带编号</param>
    /// <param name="cblkStyle">码块样式</param>
    /// <param name="numBps">有效位平面数</param>
    /// <returns>编码数据；全零时返回空数组</returns>
    public static Byte[] Encode(Int32[] coefficients, Int32 width, Int32 height, Int32 bandNo, Int32 cblkStyle, out Int32 numBps, out Int32 passes)
    {
        numBps = 0;
        passes = 0;
        if (width <= 0 || height <= 0) return [];

        var max = 0;
        foreach (var value in coefficients)
        {
            var abs = value < 0 ? -value : value;
            if (abs > max) max = abs;
        }

        if (max == 0) return [];

        numBps = 0;
        var temp = max;
        while (temp > 0)
        {
            numBps++;
            temp >>= 1;
        }

        var flags = new Tier1Flags(width, height);
        var mq = new J2kMqEncoder();
        var bpno = numBps - 1;
        var passtype = 2;

        while (bpno >= 0)
        {
            switch (passtype)
            {
                case 0: EncodeSigPass(coefficients, flags, width, height, bandNo, bpno, mq); break;
                case 1: EncodeRefPass(coefficients, flags, width, height, bpno, mq); break;
                default: EncodeCleanupPass(coefficients, flags, width, height, bandNo, bpno, mq, (cblkStyle & 0x20) != 0); break;
            }

            passes++;
            if (++passtype == 3)
            {
                passtype = 0;
                bpno--;
            }
        }

        return mq.Flush();
    }

    private static void EncodeSigPass(Int32[] coef, Tier1Flags flags, Int32 w, Int32 h, Int32 bandNo, Int32 bpno, J2kMqEncoder mq)
    {
        var one = 1 << bpno;

        for (var k = 0; k < h; k += 4)
        {
            var jEnd = Math.Min(k + 4, h);
            for (var i = 0; i < w; i++)
            {
                for (var j = k; j < jEnd; j++)
                {
                    var idx = j * w + i;
                    if (!flags.Sig[idx] && !flags.Visited[idx] && flags.HasNeighbor(w, h, i, j))
                    {
                        var bit = (coef[idx] < 0 ? -coef[idx] : coef[idx]) & one;
                        mq.Encode(flags.ZcContext(w, h, i, j, bandNo), bit != 0 ? 1 : 0);
                        if (bit != 0)
                        {
                            var sign = coef[idx] < 0 ? 1 : 0;
                            mq.Encode(flags.ScContext(w, h, i, j), sign ^ flags.SignPrediction(w, h, i, j));
                            flags.SetSignificant(w, h, i, j, sign != 0);
                        }

                        flags.Visited[idx] = true;
                    }
                }
            }
        }
    }

    private static void EncodeRefPass(Int32[] coef, Tier1Flags flags, Int32 w, Int32 h, Int32 bpno, J2kMqEncoder mq)
    {
        var one = 1 << bpno;

        for (var k = 0; k < h; k += 4)
        {
            var jEnd = Math.Min(k + 4, h);
            for (var i = 0; i < w; i++)
            {
                for (var j = k; j < jEnd; j++)
                {
                    var idx = j * w + i;
                    if (!flags.Sig[idx] || flags.Visited[idx]) continue;

                    var bit = (coef[idx] < 0 ? -coef[idx] : coef[idx]) & one;
                    mq.Encode(flags.MagContext(w, h, i, j), bit != 0 ? 1 : 0);
                    flags.Refined[idx] = true;
                }
            }
        }
    }

    private static void EncodeCleanupPass(Int32[] coef, Tier1Flags flags, Int32 w, Int32 h, Int32 bandNo, Int32 bpno, J2kMqEncoder mq, Boolean segsym)
    {
        var one = 1 << bpno;

        for (var k = 0; k < h; k += 4)
        {
            var jEnd = Math.Min(k + 4, h);
            var full = jEnd - k == 4;
            for (var i = 0; i < w; i++)
            {
                var agg = full;
                if (agg)
                {
                    for (var j = k; j < jEnd; j++)
                    {
                        var idx = j * w + i;
                        if (flags.Sig[idx] || flags.Visited[idx] || flags.HasNeighbor(w, h, i, j))
                        {
                            agg = false;
                            break;
                        }
                    }
                }

                var runLen = 0;
                if (agg)
                {
                    runLen = 4;
                    for (var j = k; j < jEnd; j++)
                    {
                        var idx = j * w + i;
                        var abs = coef[idx] < 0 ? -coef[idx] : coef[idx];
                        if ((abs & one) != 0)
                        {
                            runLen = j - k;
                            break;
                        }
                    }

                    mq.Encode(CtxAgg, runLen != 4 ? 1 : 0);
                    if (runLen == 4)
                    {
                        for (var j = k; j < jEnd; j++) flags.Visited[j * w + i] = false;
                        continue;
                    }

                    mq.Encode(CtxUni, runLen >> 1);
                    mq.Encode(CtxUni, runLen & 1);
                }

                for (var j = k + runLen; j < jEnd; j++)
                {
                    var idx = j * w + i;
                    if (agg && j == k + runLen)
                    {
                        // 聚合模式的首个显著系数不发零编码位，直接编码符号
                        var sign = coef[idx] < 0 ? 1 : 0;
                        mq.Encode(flags.ScContext(w, h, i, j), sign ^ flags.SignPrediction(w, h, i, j));
                        flags.SetSignificant(w, h, i, j, sign != 0);
                    }
                    else if (!flags.Sig[idx] && !flags.Visited[idx])
                    {
                        var abs = coef[idx] < 0 ? -coef[idx] : coef[idx];
                        var bit = (abs & one) != 0 ? 1 : 0;
                        mq.Encode(flags.ZcContext(w, h, i, j, bandNo), bit);
                        if (bit != 0)
                        {
                            var sign = coef[idx] < 0 ? 1 : 0;
                            mq.Encode(flags.ScContext(w, h, i, j), sign ^ flags.SignPrediction(w, h, i, j));
                            flags.SetSignificant(w, h, i, j, sign != 0);
                        }
                    }

                    flags.Visited[idx] = false;
                }
            }
        }

        if (segsym)
        {
            for (var i = 1; i < 5; i++) mq.Encode(CtxUni, i % 2);
        }
    }
    #endregion

    #region 上下文标志
    /// <summary>tier-1 逐系数标志与上下文计算</summary>
    private sealed class Tier1Flags
    {
        private readonly Int32 _w;
        private readonly Int32 _h;
        public readonly Boolean[] Sig;
        public readonly Boolean[] Neg;
        public readonly Boolean[] Visited;
        public readonly Boolean[] Refined;

        public Tier1Flags(Int32 width, Int32 height)
        {
            _w = width;
            _h = height;
            var size = width * height;
            Sig = new Boolean[size];
            Neg = new Boolean[size];
            Visited = new Boolean[size];
            Refined = new Boolean[size];
        }

        private Boolean IsSig(Int32 x, Int32 y) => x >= 0 && y >= 0 && x < _w && y < _h && Sig[y * _w + x];

        private Boolean IsNeg(Int32 x, Int32 y) => x >= 0 && y >= 0 && x < _w && y < _h && Sig[y * _w + x] && Neg[y * _w + x];

        public Boolean HasNeighbor(Int32 w, Int32 h, Int32 x, Int32 y)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (IsSig(x + dx, y + dy)) return true;
                }
            }

            return false;
        }

        public void SetSignificant(Int32 w, Int32 h, Int32 x, Int32 y, Boolean negative)
        {
            var idx = y * w + x;
            Sig[idx] = true;
            Neg[idx] = negative;
        }

        public Int32 ZcContext(Int32 w, Int32 h, Int32 x, Int32 y, Int32 bandNo)
        {
            var hCount = (IsSig(x - 1, y) ? 1 : 0) + (IsSig(x + 1, y) ? 1 : 0);
            var vCount = (IsSig(x, y - 1) ? 1 : 0) + (IsSig(x, y + 1) ? 1 : 0);
            var dCount = (IsSig(x - 1, y - 1) ? 1 : 0) + (IsSig(x + 1, y - 1) ? 1 : 0) +
                         (IsSig(x - 1, y + 1) ? 1 : 0) + (IsSig(x + 1, y + 1) ? 1 : 0);

            if (bandNo == 1)
            {
                // HL：水平高频，主方向为垂直邻居
                var t = hCount;
                hCount = vCount;
                vCount = t;
            }

            if (bandNo == 3)
            {
                var hv = hCount + vCount;
                if (dCount == 0) return hv == 0 ? 0 : hv == 1 ? 1 : 2;
                if (dCount == 1) return hv == 0 ? 3 : hv == 1 ? 4 : 5;
                if (dCount == 2) return hv == 0 ? 6 : 7;
                return 8;
            }

            if (hCount == 0)
            {
                if (vCount == 0) return dCount == 0 ? 0 : dCount == 1 ? 1 : 2;
                return vCount == 1 ? 3 : 4;
            }

            if (hCount == 1)
            {
                if (vCount == 0) return dCount == 0 ? 5 : 6;
                return 7;
            }

            return 8;
        }

        private void SignCounts(Int32 x, Int32 y, out Int32 hc, out Int32 vc)
        {
            var posH = (IsSig(x + 1, y) && !IsNeg(x + 1, y) ? 1 : 0) + (IsSig(x - 1, y) && !IsNeg(x - 1, y) ? 1 : 0);
            var negH = (IsNeg(x + 1, y) ? 1 : 0) + (IsNeg(x - 1, y) ? 1 : 0);
            var posV = (IsSig(x, y + 1) && !IsNeg(x, y + 1) ? 1 : 0) + (IsSig(x, y - 1) && !IsNeg(x, y - 1) ? 1 : 0);
            var negV = (IsNeg(x, y + 1) ? 1 : 0) + (IsNeg(x, y - 1) ? 1 : 0);

            hc = Math.Min(posH, 1) - Math.Min(negH, 1);
            vc = Math.Min(posV, 1) - Math.Min(negV, 1);
        }

        public Int32 ScContext(Int32 w, Int32 h, Int32 x, Int32 y)
        {
            SignCounts(x, y, out var hc, out var vc);
            if (hc < 0)
            {
                hc = -hc;
                vc = -vc;
            }

            if (hc == 0)
            {
                if (vc == 0) return CtxSc;
                return CtxSc + 1;
            }

            return vc switch
            {
                -1 => CtxSc + 2,
                0 => CtxSc + 3,
                _ => CtxSc + 4,
            };
        }

        public Int32 SignPrediction(Int32 w, Int32 h, Int32 x, Int32 y)
        {
            SignCounts(x, y, out var hc, out var vc);

            // 与 OpenJPEG t1_init_spb 一致：水平预测为负，或水平为零且垂直预测为负时翻转符号位
            return hc < 0 || (hc == 0 && vc < 0) ? 1 : 0;
        }

        public Int32 MagContext(Int32 w, Int32 h, Int32 x, Int32 y)
        {
            var idx = y * w + x;
            if (Refined[idx]) return CtxMag + 2;

            return HasNeighbor(w, h, x, y) ? CtxMag + 1 : CtxMag;
        }
    }
    #endregion
}
