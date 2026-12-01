namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC 去块滤波（H.265 8.7.2）</summary>
/// <remarks>
/// 先纵向后横向处理变换块与预测块边界：帧内块边界强度恒为 2，
/// 阈值由两侧 QP 均值查 beta/tC 表并按位深与条带偏移缩放；4×4 变换块的边界落在 4 样本栅格，
/// 色度边界落在 8 样本色度栅格（4:2:0 即 16 亮度样本）。
/// </remarks>
internal sealed partial class HevcPictureDecoder
{
    private static ReadOnlySpan<Byte> BetaTable =>
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 20, 22, 24,
        26, 28, 30, 32, 34, 36, 38, 40, 42, 44, 46, 48, 50, 52, 54, 56, 58, 60, 62, 64,
    ];

    private static ReadOnlySpan<Byte> TcTable =>
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 3,
        3, 3, 3, 4, 4, 4, 5, 5, 6, 6, 7, 8, 9, 10, 11, 13, 14, 16, 18, 20, 22, 24,
    ];

    private HevcSliceHeader SliceAt(Int32 x, Int32 y) =>
        _ctbSlice[((y >> _ctbLog2) * _widthInCtbs) + (x >> _ctbLog2)];

    /// <summary>标记一个变换块的左、上边界</summary>
    private void MarkTransformEdges(Int32 x0, Int32 y0, Int32 size)
    {
        if (_slice.DeblockingDisabled) return;

        var xEnd = Math.Min(x0 + size, _sps.CodedWidth);
        var yEnd = Math.Min(y0 + size, _sps.CodedHeight);
        if (x0 > 0)
        {
            for (var y = y0; y < yEnd; y += 4) _edgeVer[Block(x0, y)] = 2;
        }

        if (y0 > 0)
        {
            for (var x = x0; x < xEnd; x += 4) _edgeHor[Block(x, y0)] = 2;
        }
    }

    private void Deblock()
    {
        DeblockDirection(true);
        DeblockDirection(false);
    }

    private void DeblockDirection(Boolean vertical)
    {
        var width = _sps.CodedWidth;
        var height = _sps.CodedHeight;
        var edges = vertical ? _edgeVer : _edgeHor;
        var lumaStride = _picture.Strides[0];
        var luma = _picture.Planes[0];
        var bitDepthY = _sps.BitDepthLuma;
        var maxY = (1 << bitDepthY) - 1;

        for (var y = 0; y < height; y += 4)
        {
            for (var x = 0; x < width; x += 4)
            {
                if (vertical ? x == 0 : y == 0) continue;
                if (edges[Block(x, y)] == 0) continue;

                var xP = vertical ? x - 1 : x;
                var yP = vertical ? y : y - 1;
                var sliceQ = SliceAt(x, y);
                var sliceP = SliceAt(xP, yP);
                if (!sliceQ.LoopFilterAcrossSlices && sliceP.SliceAddrRs != sliceQ.SliceAddrRs) continue;

                var qpQ = _qpY[Block(x, y)];
                var qpP = _qpY[Block(xP, yP)];
                var qPL = (qpQ + qpP + 1) >> 1;
                var bitScaleY = 1 << (bitDepthY - 8);
                var beta = BetaTable[HevcMath.Clip(qPL + (sliceQ.BetaOffsetDiv2 << 1), 0, 51)] * bitScaleY;
                var tc = TcTable[HevcMath.Clip(qPL + 2 + (sliceQ.TcOffsetDiv2 << 1), 0, 53)] * bitScaleY;
                var noP = _noFilter[Block(xP, yP)] != 0;
                var noQ = _noFilter[Block(x, y)] != 0;
                var across = vertical ? 1 : lumaStride;
                var along = vertical ? lumaStride : 1;
                FilterLumaEdge(luma, (y * lumaStride) + x, across, along, beta, tc, noP, noQ, maxY);

                if (_sps.ChromaArrayType == 0) continue;
                if ((vertical ? x : y) % 16 != 0) continue;
                if ((vertical ? y : x) % 8 != 0) continue;

                var chromaStride = _picture.Strides[1];
                var cAcross = vertical ? 1 : chromaStride;
                var cAlong = vertical ? chromaStride : 1;
                var cBase = ((y / _sps.SubHeightC) * chromaStride) + (x / _sps.SubWidthC);
                var bitScaleC = 1 << (_sps.BitDepthChroma - 8);
                var maxC = (1 << _sps.BitDepthChroma) - 1;
                for (var c = 1; c <= 2; c++)
                {
                    var qPi = qPL + (c == 1 ? _pps.CbQpOffset + _slice.CbQpOffset : _pps.CrQpOffset + _slice.CrQpOffset);
                    qPi = HevcMath.Clip(qPi, -_qpBdOffsetC, 57);
                    var qpC = BlockTransform.ChromaQp420(qPi);
                    var tcC = TcTable[HevcMath.Clip(qpC + 2 + (sliceQ.TcOffsetDiv2 << 1), 0, 53)] * bitScaleC;
                    FilterChromaEdge(_picture.Planes[c], cBase, cAcross, cAlong, tcC, noP, noQ, maxC);
                }
            }
        }
    }

    private static void FilterLumaEdge(UInt16[] samples, Int32 origin, Int32 across, Int32 along, Int32 beta, Int32 tc,
        Boolean noP, Boolean noQ, Int32 maximum)
    {
        Int32 P(Int32 i, Int32 k) => samples[origin - ((i + 1) * across) + (k * along)];
        Int32 Q(Int32 i, Int32 k) => samples[origin + (i * across) + (k * along)];

        var dp0 = Math.Abs((P(2, 0) - (2 * P(1, 0))) + P(0, 0));
        var dp3 = Math.Abs((P(2, 3) - (2 * P(1, 3))) + P(0, 3));
        var dq0 = Math.Abs((Q(2, 0) - (2 * Q(1, 0))) + Q(0, 0));
        var dq3 = Math.Abs((Q(2, 3) - (2 * Q(1, 3))) + Q(0, 3));
        var dpq0 = dp0 + dq0;
        var dpq3 = dp3 + dq3;
        var dp = dp0 + dp3;
        var dq = dq0 + dq3;
        if (dpq0 + dpq3 >= beta) return;

        var strong0 = (2 * dpq0) < (beta >> 2)
            && Math.Abs(P(3, 0) - P(0, 0)) + Math.Abs(Q(0, 0) - Q(3, 0)) < (beta >> 3)
            && Math.Abs(P(0, 0) - Q(0, 0)) < ((5 * tc + 1) >> 1);
        var strong3 = (2 * dpq3) < (beta >> 2)
            && Math.Abs(P(3, 3) - P(0, 3)) + Math.Abs(Q(0, 3) - Q(3, 3)) < (beta >> 3)
            && Math.Abs(P(0, 3) - Q(0, 3)) < ((5 * tc + 1) >> 1);
        var strong = strong0 && strong3;
        var filterP1 = dp < ((beta + (beta >> 1)) >> 3);
        var filterQ1 = dq < ((beta + (beta >> 1)) >> 3);

        for (var k = 0; k < 4; k++)
        {
            Int32 p0 = P(0, k), p1 = P(1, k), p2 = P(2, k), p3 = P(3, k);
            Int32 q0 = Q(0, k), q1 = Q(1, k), q2 = Q(2, k), q3 = Q(3, k);
            var indexP = origin + (k * along) - across;
            var indexQ = origin + (k * along);
            if (strong)
            {
                if (!noP)
                {
                    samples[indexP] = (UInt16)HevcMath.Clip(((p2 + (2 * p1) + (2 * p0) + (2 * q0) + q1 + 4) >> 3), p0 - (2 * tc), p0 + (2 * tc));
                    samples[indexP - across] = (UInt16)HevcMath.Clip((p2 + p1 + p0 + q0 + 2) >> 2, p1 - (2 * tc), p1 + (2 * tc));
                    samples[indexP - (2 * across)] = (UInt16)HevcMath.Clip(((2 * p3) + (3 * p2) + p1 + p0 + q0 + 4) >> 3, p2 - (2 * tc), p2 + (2 * tc));
                }

                if (!noQ)
                {
                    samples[indexQ] = (UInt16)HevcMath.Clip((p1 + (2 * p0) + (2 * q0) + (2 * q1) + q2 + 4) >> 3, q0 - (2 * tc), q0 + (2 * tc));
                    samples[indexQ + across] = (UInt16)HevcMath.Clip((p0 + q0 + q1 + q2 + 2) >> 2, q1 - (2 * tc), q1 + (2 * tc));
                    samples[indexQ + (2 * across)] = (UInt16)HevcMath.Clip((p0 + q0 + q1 + (3 * q2) + (2 * q3) + 4) >> 3, q2 - (2 * tc), q2 + (2 * tc));
                }
            }
            else
            {
                var delta = ((9 * (q0 - p0)) - (3 * (q1 - p1)) + 8) >> 4;
                if (Math.Abs(delta) >= tc * 10) continue;

                delta = HevcMath.Clip(delta, -tc, tc);
                if (!noP)
                {
                    samples[indexP] = (UInt16)HevcMath.Clip(p0 + delta, 0, maximum);
                    if (filterP1)
                    {
                        var deltaP = HevcMath.Clip(((((p2 + p0 + 1) >> 1) - p1) + delta) >> 1, -(tc >> 1), tc >> 1);
                        samples[indexP - across] = (UInt16)HevcMath.Clip(p1 + deltaP, 0, maximum);
                    }
                }

                if (!noQ)
                {
                    samples[indexQ] = (UInt16)HevcMath.Clip(q0 - delta, 0, maximum);
                    if (filterQ1)
                    {
                        var deltaQ = HevcMath.Clip(((((q2 + q0 + 1) >> 1) - q1) - delta) >> 1, -(tc >> 1), tc >> 1);
                        samples[indexQ + across] = (UInt16)HevcMath.Clip(q1 + deltaQ, 0, maximum);
                    }
                }
            }
        }
    }

    private static void FilterChromaEdge(UInt16[] samples, Int32 origin, Int32 across, Int32 along, Int32 tc,
        Boolean noP, Boolean noQ, Int32 maximum)
    {
        for (var k = 0; k < 4; k++)
        {
            var indexQ = origin + (k * along);
            var indexP = indexQ - across;
            Int32 p0 = samples[indexP], p1 = samples[indexP - across];
            Int32 q0 = samples[indexQ], q1 = samples[indexQ + across];
            var delta = HevcMath.Clip((((q0 - p0) << 2) + p1 - q1 + 4) >> 3, -tc, tc);
            if (!noP) samples[indexP] = (UInt16)HevcMath.Clip(p0 + delta, 0, maximum);
            if (!noQ) samples[indexQ] = (UInt16)HevcMath.Clip(q0 - delta, 0, maximum);
        }
    }
}
