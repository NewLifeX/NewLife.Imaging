namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL ANS 别名表</summary>
/// <remarks>
/// 与 libjxl <c>InitAliasTable</c> 的构造完全一致：把 <c>[0, 4096)</c> 的槽位划分成
/// <c>2^logAlphaSize</c> 个等长区间，每个区间最多容纳两个符号，区间内先放主符号、
/// 放不下的部分由溢出符号补齐。编码端据此建立「符号 + 槽内序号 → 槽位」的反查表，
/// 与解码端 <c>AliasTable::Lookup</c> 严格互逆。
/// </remarks>
internal sealed class JxlAnsAliasTable
{
    private readonly Int32[] _cutoff;
    private readonly Int32[] _rightValue;
    private readonly Int32[] _offsets1;
    private readonly Int32[] _freq0;
    private readonly Int32[] _freq1;
    private readonly Int32 _logEntrySize;
    private readonly Int32 _entrySizeMinusOne;

    /// <summary>各符号频次，总和为 <see cref="JxlAnsHistogram.Total"/></summary>
    public Int32[] Frequencies { get; }

    /// <summary>各符号的反查表：按槽内序号（偏移）索引，取值为槽位</summary>
    public Int32[][] ReverseMaps { get; }

    private JxlAnsAliasTable(Int32[] frequencies, Int32[] cutoff, Int32[] rightValue, Int32[] offsets1, Int32[] freq0, Int32[] freq1, Int32 logAlphaSize)
    {
        Frequencies = frequencies;
        _cutoff = cutoff;
        _rightValue = rightValue;
        _offsets1 = offsets1;
        _freq0 = freq0;
        _freq1 = freq1;
        _logEntrySize = JxlAnsHistogram.LogTotal - logAlphaSize;
        _entrySizeMinusOne = (1 << _logEntrySize) - 1;

        var reverse = new Int32[frequencies.Length][];
        for (var i = 0; i < reverse.Length; i++) reverse[i] = frequencies[i] > 0 ? new Int32[frequencies[i]] : [];

        // 概率表覆盖 [0, 4096) 的全部槽位，不能只遍历 2^logAlphaSize 个区间
        for (var slot = 0; slot < JxlAnsHistogram.Total; slot++)
        {
            Lookup(slot, out var symbol, out var offset, out _);
            reverse[symbol][offset] = slot;
        }

        ReverseMaps = reverse;
    }

    /// <summary>按频次构造别名表</summary>
    /// <param name="counts">各符号频次，总和须为 4096，允许尾部为 0</param>
    /// <param name="logAlphaSize">字母表大小的以 2 为底对数，取值 5~8</param>
    /// <returns>别名表</returns>
    public static JxlAnsAliasTable Build(ReadOnlySpan<Int32> counts, Int32 logAlphaSize)
    {
        if (logAlphaSize is < 5 or > 8) throw new ArgumentOutOfRangeException(nameof(logAlphaSize));

        const Int32 total = JxlAnsHistogram.Total;
        var tableSize = 1 << logAlphaSize;
        var entrySize = total >> logAlphaSize;

        var length = counts.Length;
        while (length > 0 && counts[length - 1] == 0) length--;
        if (length == 0) length = 1;

        var distribution = new Int32[length];
        var sum = 0;
        for (var i = 0; i < counts.Length; i++)
        {
            if (i < length) distribution[i] = counts[i];
            sum += counts[i];
        }
        if (sum != total) throw new ArgumentException("频次总和必须为 4096。", nameof(counts));
        if (distribution.Length > tableSize) throw new ArgumentException("字母表超出概率表大小。", nameof(counts));

        var frequencies = new Int32[distribution.Length];
        Array.Copy(distribution, frequencies, frequencies.Length);

        var cutoff = new Int32[tableSize];
        var rightValue = new Int32[tableSize];
        var offsets1 = new Int32[tableSize];
        var freq0 = new Int32[tableSize];
        var freq1 = new Int32[tableSize];

        var single = -1;
        for (var i = 0; i < distribution.Length; i++)
        {
            if (distribution[i] == total) single = i;
        }

        if (single >= 0)
        {
            for (var i = 0; i < tableSize; i++)
            {
                rightValue[i] = single;
                cutoff[i] = 0;
                offsets1[i] = entrySize * i;
            }
        }
        else
        {
            var underfull = new List<Int32>();
            var overfull = new List<Int32>();
            for (var i = 0; i < distribution.Length; i++)
            {
                cutoff[i] = distribution[i];
                if (cutoff[i] > entrySize) overfull.Add(i);
                else if (cutoff[i] < entrySize) underfull.Add(i);
            }
            for (var i = distribution.Length; i < tableSize; i++)
            {
                cutoff[i] = 0;
                underfull.Add(i);
            }
            for (var i = 0; i < tableSize; i++) rightValue[i] = i;

            while (overfull.Count > 0)
            {
                var overI = overfull[overfull.Count - 1];
                overfull.RemoveAt(overfull.Count - 1);
                var underI = underfull[underfull.Count - 1];
                underfull.RemoveAt(underfull.Count - 1);

                var underBy = entrySize - cutoff[underI];
                cutoff[overI] -= underBy;
                rightValue[underI] = overI;
                offsets1[underI] = cutoff[overI];
                if (cutoff[overI] < entrySize) underfull.Add(overI);
                else if (cutoff[overI] > entrySize) overfull.Add(overI);
            }

            for (var i = 0; i < tableSize; i++)
            {
                if (cutoff[i] == entrySize)
                {
                    rightValue[i] = i;
                    offsets1[i] = 0;
                }
                else
                {
                    offsets1[i] -= cutoff[i];
                }
            }
        }

        for (var i = 0; i < tableSize; i++)
        {
            freq0[i] = i < distribution.Length ? distribution[i] : 0;
            var i1 = rightValue[i];
            freq1[i] = i1 < distribution.Length ? distribution[i1] : 0;
        }

        return new JxlAnsAliasTable(frequencies, cutoff, rightValue, offsets1, freq0, freq1, logAlphaSize);
    }

    /// <summary>按槽位查符号、槽内偏移与频次</summary>
    /// <param name="slot">槽位，取值 0~4095</param>
    /// <param name="symbol">符号</param>
    /// <param name="offset">该槽位在符号内的序号</param>
    /// <param name="frequency">该符号的频次</param>
    public void Lookup(Int32 slot, out Int32 symbol, out Int32 offset, out Int32 frequency)
    {
        var i = slot >> _logEntrySize;
        var pos = slot & _entrySizeMinusOne;
        if (pos >= _cutoff[i])
        {
            symbol = _rightValue[i];
            offset = _offsets1[i] + pos;
            frequency = _freq1[i];
        }
        else
        {
            symbol = i;
            offset = pos;
            frequency = _freq0[i];
        }
    }
}

/// <summary>JPEG XL rANS 符号编码器（任意频次分布）</summary>
/// <remarks>
/// 与 <see cref="JxlAnsDecoder"/> 互逆：以 0x130000 为初始状态，逐符号倒序编码，
/// 状态达到「频次 × 2^20」时吐出 16 位归一化字；同一状态贯穿全部直方图，
/// 直方图只决定符号的频次与槽位反查表，与 libjxl <c>ANSCoder</c> 一致。
/// </remarks>
internal sealed class JxlAnsSymbolEncoder
{
    private readonly JxlAnsAliasTable[] _tables;
    private UInt32 _state = JxlAnsDecoder.Signature;

    /// <summary>以各直方图的别名表构造编码器</summary>
    /// <param name="tables">直方图别名表</param>
    public JxlAnsSymbolEncoder(JxlAnsAliasTable[] tables) => _tables = tables ?? throw new ArgumentNullException(nameof(tables));

    /// <summary>编码结束后的状态，正常为 <see cref="JxlAnsDecoder.Signature"/></summary>
    public UInt32 State => _state;

    /// <summary>编码一个符号（必须按解码顺序倒序调用）</summary>
    /// <param name="histogram">直方图索引</param>
    /// <param name="symbol">token</param>
    /// <param name="word">需要写出的 16 位归一化字</param>
    /// <returns>需要写出归一化字时返回 true</returns>
    public Boolean Encode(Int32 histogram, Int32 symbol, out UInt16 word)
    {
        var table = _tables[histogram];
        var frequency = (UInt32)table.Frequencies[symbol];
        if (frequency == 0) throw new ArgumentOutOfRangeException(nameof(symbol), "该直方图未包含此符号。");

        word = 0;
        var hasWord = false;
        var maximum = (UInt64)frequency << 20;
        while ((UInt64)_state >= maximum)
        {
            word = (UInt16)(_state & 0xFFFF);
            _state >>= 16;
            hasWord = true;
        }

        var slot = table.ReverseMaps[symbol][(Int32)(_state % frequency)];
        _state = ((_state / frequency) << JxlAnsHistogram.LogTotal) | (UInt32)slot;

        return hasWord;
    }
}
