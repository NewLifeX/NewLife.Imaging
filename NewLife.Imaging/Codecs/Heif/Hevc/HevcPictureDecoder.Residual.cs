namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>HEVC 残差解码与重建</summary>
/// <remarks>
/// 实现 H.265 7.3.8.11 的 residual_coding()：最后有效系数位置、子块标志、显著性、
/// greater1/greater2、Golomb-Rice 剩余电平与符号隐藏；随后按 8.6.3 反量化、8.6.2 反变换并叠加到预测。
/// 符号与剩余电平的约定与本库编码器一致，已由两个独立解码器交叉验证。
/// </remarks>
internal sealed partial class HevcPictureDecoder
{
    private static ReadOnlySpan<Byte> SigContextMap4x4 =>
        [0, 1, 4, 5, 2, 3, 4, 5, 6, 6, 8, 8, 7, 7, 8, 8];

    private void ResidualAndReconstruct(Int32 cIdx, Int32 xTb, Int32 yTb, Int32 log2Size, Int32 predModeIntra)
    {
        var size = 1 << log2Size;
        var count = size * size;
        var coeffs = _coeffs.AsSpan(0, count);
        coeffs.Clear();

        var transformSkip = DecodeResidual(cIdx, log2Size, predModeIntra, coeffs);

        var luma = cIdx == 0;
        var bitDepth = luma ? _sps.BitDepthLuma : _sps.BitDepthChroma;
        var maximum = (1 << bitDepth) - 1;
        var stride = _picture.Strides[cIdx];
        var plane = _picture.Planes[cIdx];

        if (_cuTransquantBypass)
        {
            AddResidual(coeffs, size, bitDepth, plane, stride, xTb, yTb);
        }
        else
        {
            if (!transformSkip) Dequantize(cIdx, log2Size, coeffs);

            if (transformSkip)
            {
                TransformSkip(coeffs, log2Size, bitDepth);
                AddResidual(coeffs, size, bitDepth, plane, stride, xTb, yTb);
            }
            else
            {
                BlockTransform.Inverse(coeffs, _residual.AsSpan(0, count), _temporary.AsSpan(0, count), log2Size, luma && size == 4, bitDepth);
                for (var y = 0; y < size; y++)
                {
                    var row = (yTb + y) * stride;
                    var index = y * size;
                    for (var x = 0; x < size; x++)
                    {
                        var value = plane[row + xTb + x] + _residual[index + x];
                        plane[row + xTb + x] = (UInt16)(value < 0 ? 0 : value > maximum ? maximum : value);
                    }
                }
            }
        }
    }

    private static void AddResidual(ReadOnlySpan<Int32> residual, Int32 size, Int32 bitDepth, UInt16[] plane, Int32 stride, Int32 xTb, Int32 yTb)
    {
        var maximum = (1 << bitDepth) - 1;
        for (var y = 0; y < size; y++)
        {
            var row = (yTb + y) * stride;
            var index = y * size;
            for (var x = 0; x < size; x++)
            {
                var value = plane[row + xTb + x] + residual[index + x];
                plane[row + xTb + x] = (UInt16)(value < 0 ? 0 : value > maximum ? maximum : value);
            }
        }
    }

    private static void TransformSkip(Span<Int32> coefficients, Int32 log2Size, Int32 bitDepth)
    {
        var shift = 5 + log2Size;
        var bdShift = 20 - bitDepth;
        var round = 1 << (bdShift - 1);
        for (var i = 0; i < coefficients.Length; i++) coefficients[i] = ((coefficients[i] << shift) + round) >> bdShift;
    }

    /// <summary>按 8-309 反量化（默认缩放矩阵 m = 16）</summary>
    private void Dequantize(Int32 cIdx, Int32 log2Size, Span<Int32> coefficients)
    {
        var bitDepth = cIdx == 0 ? _sps.BitDepthLuma : _sps.BitDepthChroma;
        var qp = ComponentQp(cIdx);
        var bdShift = (bitDepth + log2Size) - 5;
        var round = 1L << (bdShift - 1);
        var scale = (Int64)BlockTransform.DequantScaleAt(qp % 6) << (qp / 6);

        for (var i = 0; i < coefficients.Length; i++)
        {
            var level = coefficients[i];
            if (level == 0) continue;

            var value = ((level * 16L * scale) + round) >> bdShift;
            coefficients[i] = (Int32)(value < -32768 ? -32768 : value > 32767 ? 32767 : value);
        }
    }

    private Int32 ComponentQp(Int32 cIdx)
    {
        if (cIdx == 0) return _qpYCurrent + _qpBdOffsetY;

        var offset = cIdx == 1 ? _pps.CbQpOffset + _slice.CbQpOffset : _pps.CrQpOffset + _slice.CrQpOffset;
        var qPi = HevcMath.Clip(_qpYCurrent + offset, -_qpBdOffsetC, 57);

        return (_sps.ChromaArrayType == 1 ? BlockTransform.ChromaQp420(qPi) : Math.Min(qPi, 51)) + _qpBdOffsetC;
    }

    /// <summary>解析 residual_coding()，返回是否变换跳过</summary>
    private Boolean DecodeResidual(Int32 cIdx, Int32 log2Size, Int32 predModeIntra, Span<Int32> coefficients)
    {
        var size = 1 << log2Size;
        var skip = false;
        if (_pps.TransformSkipEnabled && !_cuTransquantBypass && log2Size <= _pps.Log2MaxTransformSkipSize)
            skip = _cabac.DecodeBin(ref _states[HevcContextSet.TransformSkip + (cIdx > 0 ? 1 : 0)]);

        var luma = cIdx == 0;
        var sigBase = HevcContextSet.SigCoeffLuma + (luma ? 0 : 27);

        Int32 ctxOffset;
        Int32 ctxShift;
        if (luma)
        {
            ctxOffset = (3 * (log2Size - 2)) + ((log2Size - 1) >> 2);
            ctxShift = (log2Size + 1) >> 2;
        }
        else
        {
            ctxOffset = 15;
            ctxShift = log2Size - 2;
        }

        var cMax = (log2Size << 1) - 1;
        var prefixX = 0;
        while (prefixX < cMax && _cabac.DecodeBin(ref _states[HevcContextSet.LastXPrefix + ctxOffset + (prefixX >> ctxShift)])) prefixX++;
        var prefixY = 0;
        while (prefixY < cMax && _cabac.DecodeBin(ref _states[HevcContextSet.LastYPrefix + ctxOffset + (prefixY >> ctxShift)])) prefixY++;

        var lastX = prefixX;
        if (prefixX > 3)
        {
            var bits = (prefixX >> 1) - 1;
            lastX = ((1 << bits) * (2 + (prefixX & 1))) + (Int32)_cabac.DecodeBypassBits(bits);
        }

        var lastY = prefixY;
        if (prefixY > 3)
        {
            var bits = (prefixY >> 1) - 1;
            lastY = ((1 << bits) * (2 + (prefixY & 1))) + (Int32)_cabac.DecodeBypassBits(bits);
        }

        var scan = CoefficientScan.Diagonal;
        if (log2Size == 2 || (log2Size == 3 && luma))
        {
            if (predModeIntra is >= 6 and <= 14) scan = CoefficientScan.Vertical;
            else if (predModeIntra is >= 22 and <= 30) scan = CoefficientScan.Horizontal;
        }

        if (scan == CoefficientScan.Vertical) (lastX, lastY) = (lastY, lastX);
        if (lastX >= size || lastY >= size) throw new InvalidDataException("The last significant coefficient lies outside the transform block.");

        var log2Groups = log2Size - 2;
        var groupsWide = 1 << log2Groups;
        var subScan = CoefficientScan.Get(log2Groups, scan);
        var scan4 = CoefficientScan.Get(2, scan);

        var lastSubBlock = (groupsWide * groupsWide) - 1;
        var lastSbPacked = (lastX >> 2) | ((lastY >> 2) << 4);
        while (subScan[lastSubBlock] != lastSbPacked) lastSubBlock--;
        var lastInner = (lastX & 3) | ((lastY & 3) << 4);
        var lastScanPos = 15;
        while (scan4[lastScanPos] != lastInner) lastScanPos--;

        Span<Byte> coded = stackalloc Byte[64];
        coded.Clear();
        var signHiding = _pps.SignDataHiding && !_cuTransquantBypass;
        var greater1Base = HevcContextSet.Greater1 + (luma ? 0 : 16);
        var greater2Base = HevcContextSet.Greater2 + (luma ? 0 : 4);

        Span<Int32> sigPos = stackalloc Int32[16];
        Span<Int32> absLevel = stackalloc Int32[16];
        var anySubBlock = false;
        var greater1Ctx = 1;

        for (var i = lastSubBlock; i >= 0; i--)
        {
            var xS = subScan[i] & 15;
            var yS = subScan[i] >> 4;
            var inferSbDc = false;
            var right = xS < groupsWide - 1 ? coded[(yS * groupsWide) + xS + 1] : 0;
            var below = yS < groupsWide - 1 ? coded[((yS + 1) * groupsWide) + xS] : 0;
            if (i < lastSubBlock && i > 0)
            {
                var ctxInc = Math.Min(right + below, 1) + (luma ? 0 : 2);
                coded[(yS * groupsWide) + xS] = (Byte)(_cabac.DecodeBin(ref _states[HevcContextSet.CodedSubBlock + ctxInc]) ? 1 : 0);
                inferSbDc = true;
            }
            else
            {
                coded[(yS * groupsWide) + xS] = 1;
            }

            var isCoded = coded[(yS * groupsWide) + xS] != 0;
            var count = 0;
            var start = 15;
            if (i == lastSubBlock)
            {
                sigPos[count++] = lastScanPos;
                start = lastScanPos - 1;
            }

            if (isCoded)
            {
                var pattern = right | (below << 1);
                for (var pos = start; pos >= 0; pos--)
                {
                    var xP = scan4[pos] & 15;
                    var yP = scan4[pos] >> 4;
                    if (pos > 0 || !inferSbDc)
                    {
                        var xC = (xS << 2) + xP;
                        var yC = (yS << 2) + yP;
                        Int32 ctx;
                        if (log2Size == 2)
                        {
                            ctx = SigContextMap4x4[(yC << 2) + xC];
                        }
                        else if (xC + yC == 0)
                        {
                            ctx = 0;
                        }
                        else
                        {
                            ctx = pattern switch
                            {
                                0 => xP + yP >= 3 ? 0 : xP + yP >= 1 ? 1 : 2,
                                1 => yP >= 2 ? 0 : yP >= 1 ? 1 : 2,
                                2 => xP >= 2 ? 0 : xP >= 1 ? 1 : 2,
                                _ => 2,
                            };
                            if (luma)
                            {
                                if (xS + yS > 0) ctx += 3;
                                ctx += log2Size == 3 ? (scan == CoefficientScan.Diagonal ? 9 : 15) : 21;
                            }
                            else
                            {
                                ctx += log2Size == 3 ? 9 : 12;
                            }
                        }

                        if (_cabac.DecodeBin(ref _states[sigBase + ctx]))
                        {
                            sigPos[count++] = pos;
                            inferSbDc = false;
                        }
                    }
                    else
                    {
                        sigPos[count++] = 0;
                    }
                }
            }

            if (count == 0) continue;

            var ctxSet = i == 0 || !luma ? 0 : 2;
            if (anySubBlock && greater1Ctx == 0) ctxSet++;
            anySubBlock = true;
            greater1Ctx = 1;
            var firstGreater1 = -1;
            var greater1Count = Math.Min(count, 8);
            for (var k = 0; k < count; k++) absLevel[k] = 1;
            for (var k = 0; k < greater1Count; k++)
            {
                if (_cabac.DecodeBin(ref _states[greater1Base + (ctxSet * 4) + Math.Min(3, greater1Ctx)]))
                {
                    absLevel[k] = 2;
                    if (firstGreater1 < 0) firstGreater1 = k;
                    greater1Ctx = 0;
                }
                else if (greater1Ctx > 0)
                {
                    greater1Ctx++;
                }
            }

            if (firstGreater1 >= 0 && _cabac.DecodeBin(ref _states[greater2Base + ctxSet])) absLevel[firstGreater1] = 3;

            var lastSigPos = sigPos[0];
            var firstSigPos = sigPos[count - 1];
            var hideSign = signHiding && lastSigPos - firstSigPos > 3;
            var signCount = hideSign ? count - 1 : count;
            var signs = signCount > 0 ? _cabac.DecodeBypassBits(signCount) << (32 - signCount) : 0u;

            var numSig = 0;
            var rice = 0;
            var sum = 0;
            for (var k = 0; k < count; k++)
            {
                var level = absLevel[k];
                var threshold = numSig < 8 ? (k == firstGreater1 ? 3 : 2) : 1;
                if (level == threshold)
                {
                    level = (Int32)Math.Min(level + (Int64)DecodeRemainingLevel(rice), 32767);
                    if (level > 3 * (1 << rice)) rice = Math.Min(rice + 1, 4);
                }

                numSig++;

                var pos = sigPos[k];
                var xC = (xS << 2) + (scan4[pos] & 15);
                var yC = (yS << 2) + (scan4[pos] >> 4);
                Int32 value;
                sum += level;
                if (hideSign && k == count - 1)
                {
                    value = (sum & 1) != 0 ? -level : level;
                }
                else
                {
                    value = (signs & 0x8000_0000u) != 0 ? -level : level;
                    signs <<= 1;
                }

                coefficients[(yC * size) + xC] = value;
            }
        }

        return skip;
    }

    private UInt32 DecodeRemainingLevel(Int32 rice)
    {
        var prefix = 0;
        while (prefix < 4 && _cabac.DecodeBypass()) prefix++;
        if (prefix < 4) return (UInt32)((prefix << rice) + (rice > 0 ? (Int32)_cabac.DecodeBypassBits(rice) : 0));

        var value = 0u;
        var order = rice + 1;
        while (_cabac.DecodeBypass())
        {
            value += 1u << order;
            if (++order > 30) throw new InvalidDataException("coeff_abs_level_remaining escape code is too long.");
        }

        value += _cabac.DecodeBypassBits(order);

        return (UInt32)((4 << rice) + value);
    }
}
