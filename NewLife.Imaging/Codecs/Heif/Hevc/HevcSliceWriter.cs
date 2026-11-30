namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>条带语法写入器</summary>
/// <remarks>
/// 把 H.265 7.3.8 的语法元素翻译为 CABAC bin 序列：CU 四叉树标志、帧内模式、编码块标志
/// 与残差系数。残差编码按 7.3.8.11 实现，包含最后一个非零系数的前缀/后缀、子块标志、
/// 显著性上下文推导、greater1/greater2 与 Golomb-Rice 剩余电平。
/// </remarks>
internal sealed class HevcSliceWriter : IDisposable
{
    private static ReadOnlySpan<Byte> GroupIndex =>
        [0, 1, 2, 3, 4, 4, 5, 5, 6, 6, 6, 6, 7, 7, 7, 7, 8, 8, 8, 8, 8, 8, 8, 8, 9, 9, 9, 9, 9, 9, 9, 9];

    private static ReadOnlySpan<Byte> MinInGroup => [0, 1, 2, 3, 4, 6, 8, 12, 16, 24];

    private static ReadOnlySpan<Byte> SigContextMap4x4 => [0, 1, 4, 5, 2, 3, 4, 5, 6, 6, 8, 8, 7, 7, 8, 8];

    private readonly Byte[] _states = new Byte[HevcContextSet.Count];
    private readonly ArithmeticEncoder _engine = new();

    /// <summary>实例化并按 I 条带初始化上下文</summary>
    /// <param name="sliceQp">条带 QP</param>
    public HevcSliceWriter(Int32 sliceQp) => HevcContextSet.Initialize(_states, sliceQp);

    /// <summary>已输出的算术编码字节</summary>
    public ReadOnlySpan<Byte> Data => _engine.Data;

    /// <summary>写 split_cu_flag</summary>
    /// <param name="ctxInc">上下文增量，0~2</param>
    /// <param name="split">是否分裂</param>
    public void CodeSplitCuFlag(Int32 ctxInc, Boolean split) =>
        _engine.EncodeBin(ref _states[HevcContextSet.SplitCu + ctxInc], split);

    /// <summary>写最小 CU 的 part_mode，false 表示 2N×2N</summary>
    /// <param name="partNxN">是否 N×N</param>
    public void CodePartMode(Boolean partNxN) =>
        _engine.EncodeBin(ref _states[HevcContextSet.PartMode], !partNxN);

    /// <summary>写亮度帧内预测模式</summary>
    /// <param name="mode">模式 0~34</param>
    /// <param name="mpm0">候选 0</param>
    /// <param name="mpm1">候选 1</param>
    /// <param name="mpm2">候选 2</param>
    public void CodeIntraLumaMode(Int32 mode, Int32 mpm0, Int32 mpm1, Int32 mpm2)
    {
        var index = mode == mpm0 ? 0 : mode == mpm1 ? 1 : mode == mpm2 ? 2 : -1;
        _engine.EncodeBin(ref _states[HevcContextSet.PrevIntraLumaPred], index >= 0);
        if (index >= 0)
        {
            _engine.EncodeBypass(index != 0);
            if (index > 0) _engine.EncodeBypass(index != 1);

            return;
        }

        Span<Int32> sorted = stackalloc Int32[3] { mpm0, mpm1, mpm2 };
        SortThree(sorted);
        var remaining = mode;
        for (var i = 2; i >= 0; i--)
        {
            if (remaining > sorted[i]) remaining--;
        }

        _engine.EncodeBypassBits((UInt32)remaining, 5);
    }

    /// <summary>写 intra_chroma_pred_mode</summary>
    /// <param name="syntax">语法值：0 平面、1 垂直、2 水平、3 直流、4 跟随亮度</param>
    public void CodeChromaMode(Int32 syntax)
    {
        _engine.EncodeBin(ref _states[HevcContextSet.IntraChromaPredMode], syntax != 4);
        if (syntax != 4) _engine.EncodeBypassBits((UInt32)syntax, 2);
    }

    /// <summary>写 cbf_luma</summary>
    /// <param name="cbf">是否有非零系数</param>
    /// <param name="trafoDepth">变换树深度</param>
    public void CodeCbfLuma(Boolean cbf, Int32 trafoDepth) =>
        _engine.EncodeBin(ref _states[HevcContextSet.CbfLuma + (trafoDepth == 0 ? 1 : 0)], cbf);

    /// <summary>写 cbf_cb 或 cbf_cr</summary>
    /// <param name="cbf">是否有非零系数</param>
    /// <param name="trafoDepth">变换树深度</param>
    public void CodeCbfChroma(Boolean cbf, Int32 trafoDepth) =>
        _engine.EncodeBin(ref _states[HevcContextSet.CbfChroma + trafoDepth], cbf);

    /// <summary>写 end_of_slice_segment_flag</summary>
    /// <param name="last">是否为最后一个 CTU</param>
    public void CodeEndOfSlice(Boolean last) => _engine.EncodeTerminate(last);

    /// <summary>结束条带数据并补齐字节</summary>
    public void Finish() => _engine.Finish();

    /// <summary>写一个变换块的残差编码</summary>
    /// <param name="levels">量化电平，行优先</param>
    /// <param name="log2Size">块边长的 log2，2~5</param>
    /// <param name="scanIdx">扫描方式</param>
    /// <param name="luma">是否亮度</param>
    public void CodeResidual(ReadOnlySpan<Int32> levels, Int32 log2Size, Int32 scanIdx, Boolean luma)
    {
        var size = 1 << log2Size;
        var log2Groups = log2Size - 2;
        var groupsWide = 1 << log2Groups;
        var subScan = CoefficientScan.Get(log2Groups, scanIdx);
        var positionScan = CoefficientScan.Get(2, scanIdx);

        // 先找出最后一个非零系数，并记录哪些子块含非零系数
        Span<Byte> coded = stackalloc Byte[64];
        coded.Clear();
        var lastSub = -1;
        var lastPosition = -1;
        for (var s = (groupsWide * groupsWide) - 1; s >= 0; s--)
        {
            var xS = subScan[s] & 15;
            var yS = subScan[s] >> 4;
            for (var p = 15; p >= 0; p--)
            {
                var x = (xS << 2) + (positionScan[p] & 15);
                var y = (yS << 2) + (positionScan[p] >> 4);
                if (levels[(y * size) + x] == 0) continue;

                coded[(yS * groupsWide) + xS] = 1;
                if (lastSub < 0)
                {
                    lastSub = s;
                    lastPosition = p;
                }
            }
        }

        var lastX = ((subScan[lastSub] & 15) << 2) + (positionScan[lastPosition] & 15);
        var lastY = ((subScan[lastSub] >> 4) << 2) + (positionScan[lastPosition] >> 4);
        CodeLastPosition(scanIdx == CoefficientScan.Vertical ? lastY : lastX,
            scanIdx == CoefficientScan.Vertical ? lastX : lastY, log2Size, luma);

        var sigBase = luma ? HevcContextSet.SigCoeffLuma : HevcContextSet.SigCoeffChroma;
        var firstSigContext = log2Size == 2 ? 0
            : log2Size == 3 ? (luma ? (scanIdx == CoefficientScan.Diagonal ? 9 : 15) : 9)
            : (luma ? 21 : 12);
        Span<Int32> absolute = stackalloc Int32[16];
        var c1 = 1;
        for (var s = lastSub; s >= 0; s--)
        {
            var xS = subScan[s] & 15;
            var yS = subScan[s] >> 4;
            var index = (yS * groupsWide) + xS;
            var codedHere = coded[index] != 0;
            if (s != lastSub && s != 0)
            {
                var right = xS < groupsWide - 1 ? coded[index + 1] : 0;
                var below = yS < groupsWide - 1 ? coded[index + groupsWide] : 0;
                _engine.EncodeBin(ref _states[HevcContextSet.CodedSubBlock + (right | below) + (luma ? 0 : 2)], codedHere);
            }

            if (!codedHere && s != 0 && s != lastSub) continue;

            var count = 0;
            UInt32 signs = 0;
            var highest = -1;
            var lowest = 16;
            var p = 15;
            if (s == lastSub)
            {
                var value = levels[(lastY * size) + lastX];
                absolute[0] = Math.Abs(value);
                signs = value < 0 ? 1u : 0u;
                count = 1;
                highest = lastPosition;
                lowest = lastPosition;
                p = lastPosition - 1;
            }

            var pattern = (xS < groupsWide - 1 ? coded[index + 1] : 0)
                | ((yS < groupsWide - 1 ? coded[index + groupsWide] : 0) << 1);
            for (; p >= 0; p--)
            {
                var position = positionScan[p];
                var xC = (xS << 2) + (position & 15);
                var yC = (yS << 2) + (position >> 4);
                var value = levels[(yC * size) + xC];
                if (p > 0 || s == 0 || s == lastSub || count > 0)
                {
                    var ctx = SignificanceContext(xC, yC, log2Size, pattern, firstSigContext, luma);
                    _engine.EncodeBin(ref _states[sigBase + ctx], value != 0);
                }

                if (value == 0) continue;

                absolute[count++] = Math.Abs(value);
                signs = (signs << 1) | (value < 0 ? 1u : 0u);
                if (highest < 0) highest = p;
                lowest = p;
            }

            if (count == 0) continue;

            var ctxSet = ((s == 0 || !luma) ? 0 : 2) + (c1 == 0 ? 1 : 0);
            c1 = 1;
            var greater1Base = HevcContextSet.Greater1 + (luma ? 0 : 16) + (ctxSet * 4);
            var firstGreater1 = -1;
            var escape = count > 8;
            var limit = Math.Min(count, 8);
            for (var i = 0; i < limit; i++)
            {
                var bin = absolute[i] > 1;
                _engine.EncodeBin(ref _states[greater1Base + c1], bin);
                if (bin)
                {
                    c1 = 0;
                    if (firstGreater1 < 0) firstGreater1 = i;
                    else escape = true;
                }
                else if (c1 is > 0 and < 3)
                {
                    c1++;
                }
            }

            if (c1 == 0 && firstGreater1 >= 0)
            {
                var bin = absolute[firstGreater1] > 2;
                _engine.EncodeBin(ref _states[HevcContextSet.Greater2 + (luma ? 0 : 4) + ctxSet], bin);
                escape |= bin;
            }

            // 符号位按扫描顺序从高到低写入；PPS 未启用符号隐藏
            _engine.EncodeBypassBits(signs, count);

            if (escape) CodeRemainingLevels(absolute, count);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _engine.Dispose();

    private void CodeLastPosition(Int32 x, Int32 y, Int32 log2Size, Boolean luma)
    {
        var ctxOffset = luma ? (3 * (log2Size - 2)) + ((log2Size - 1) >> 2) : 15;
        var ctxShift = luma ? (log2Size + 1) >> 2 : log2Size - 2;
        var groups = GroupIndex[(1 << log2Size) - 1];
        var groupX = GroupIndex[x];
        var groupY = GroupIndex[y];
        for (var i = 0; i < groupX; i++)
            _engine.EncodeBin(ref _states[HevcContextSet.LastXPrefix + ctxOffset + (i >> ctxShift)], true);

        if (groupX < groups)
            _engine.EncodeBin(ref _states[HevcContextSet.LastXPrefix + ctxOffset + (groupX >> ctxShift)], false);

        for (var i = 0; i < groupY; i++)
            _engine.EncodeBin(ref _states[HevcContextSet.LastYPrefix + ctxOffset + (i >> ctxShift)], true);

        if (groupY < groups)
            _engine.EncodeBin(ref _states[HevcContextSet.LastYPrefix + ctxOffset + (groupY >> ctxShift)], false);

        if (groupX > 3) _engine.EncodeBypassBits((UInt32)(x - MinInGroup[groupX]), (groupX - 2) >> 1);
        if (groupY > 3) _engine.EncodeBypassBits((UInt32)(y - MinInGroup[groupY]), (groupY - 2) >> 1);
    }

    private void CodeRemainingLevels(ReadOnlySpan<Int32> absolute, Int32 count)
    {
        var rice = 0;
        var firstCoefficient2 = 1;
        for (var i = 0; i < count; i++)
        {
            var value = absolute[i];
            var baseLevel = i < 8 ? 2 + firstCoefficient2 : 1;
            if (value >= baseLevel)
            {
                CodeGolombRice((UInt32)(value - baseLevel), rice);
                if (value > 3 << rice) rice = Math.Min(rice + 1, 4);
            }

            if (value >= 2) firstCoefficient2 = 0;
        }
    }

    private void CodeGolombRice(UInt32 value, Int32 rice)
    {
        var threshold = 3u << rice;
        if (value < threshold)
        {
            var prefix = (Int32)(value >> rice);
            _engine.EncodeBypassBits((1u << (prefix + 1)) - 2, prefix + 1);
            if (rice > 0) _engine.EncodeBypassBits(value & ((1u << rice) - 1), rice);

            return;
        }

        var tail = value - threshold;
        var length = rice;
        while (tail >= (1u << length))
        {
            tail -= 1u << length;
            length++;
        }

        var prefixBits = 3 + length + 1 - rice;
        _engine.EncodeBypassBits((1u << prefixBits) - 2, prefixBits);
        _engine.EncodeBypassBits(tail, length);
    }

    private static Int32 SignificanceContext(Int32 x, Int32 y, Int32 log2Size, Int32 pattern, Int32 firstContext, Boolean luma)
    {
        if (x + y == 0) return 0;
        if (log2Size == 2) return SigContextMap4x4[(y << 2) + x];

        var xP = x & 3;
        var yP = y & 3;
        var count = pattern switch
        {
            0 => xP + yP >= 3 ? 0 : xP + yP >= 1 ? 1 : 2,
            1 => yP >= 2 ? 0 : yP >= 1 ? 1 : 2,
            2 => xP >= 2 ? 0 : xP >= 1 ? 1 : 2,
            _ => 2,
        };
        var firstGroup = (x >> 2) + (y >> 2) == 0;

        return firstContext + (luma && !firstGroup ? 3 : 0) + count;
    }

    private static void SortThree(Span<Int32> values)
    {
        if (values[0] > values[1]) (values[0], values[1]) = (values[1], values[0]);
        if (values[1] > values[2]) (values[1], values[2]) = (values[2], values[1]);
        if (values[0] > values[1]) (values[0], values[1]) = (values[1], values[0]);
    }
}
