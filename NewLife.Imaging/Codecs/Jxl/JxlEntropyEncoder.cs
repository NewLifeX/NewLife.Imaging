namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 熵编码 token</summary>
/// <remarks>上下文取值为 MA 树叶子编号；值已经过符号折叠（<see cref="JxlPack.Signed"/>）。</remarks>
internal struct JxlToken
{
    /// <summary>上下文（MA 树叶子编号）</summary>
    public Int32 Context;

    /// <summary>待编码的整数</summary>
    public UInt32 Value;

    /// <summary>构造 token</summary>
    /// <param name="context">上下文</param>
    /// <param name="value">整数</param>
    public JxlToken(Int32 context, UInt32 value)
    {
        Context = context;
        Value = value;
    }
}

/// <summary>JPEG XL 熵编码配置</summary>
/// <remarks>
/// 一组直方图 + 每直方图的混合整数配置 + 上下文映射；上下文数量不超过 8，
/// 因此上下文映射固定走「简单」分支（1 位标记 + 2 位位宽 + 定长条目）。
/// </remarks>
internal sealed class JxlEntropyCode
{
    /// <summary>字母表大小的以 2 为底对数，取值 5~8</summary>
    public Int32 LogAlphaSize = 5;

    /// <summary>每个直方图的混合整数配置</summary>
    public JxlHybridUintConfig[] UintConfigs = [];

    /// <summary>每个直方图的频次，总和为 4096</summary>
    public Int32[][] Counts = [];

    /// <summary>上下文到直方图的映射</summary>
    public Int32[] ContextMap = [];

    private JxlAnsAliasTable[] _tables;

    /// <summary>各直方图的 ANS 别名表</summary>
    public JxlAnsAliasTable[] Tables
    {
        get
        {
            if (_tables != null) return _tables;

            var tables = new JxlAnsAliasTable[Counts.Length];
            for (var i = 0; i < tables.Length; i++) tables[i] = JxlAnsAliasTable.Build(Counts[i], LogAlphaSize);

            return _tables = tables;
        }
    }
}

/// <summary>JPEG XL 熵编码器</summary>
/// <remarks>
/// 写出顺序对齐 libjxl <c>BuildAndEncodeHistograms</c> 与 <c>WriteTokens</c>：
/// 先写 LZ77 开关（固定关闭）、上下文映射、编码方式（固定 ANS）、字母表对数与混合整数配置，
/// 再逐个写直方图；token 流以 32 位初态开头，逐 token 写 16 位归一化字与附加位。
/// </remarks>
internal static class JxlEntropyEncoder
{
    private const Int32 RepIndex = JxlAnsHistogram.RunIndex;
    private const Int32 UpperBoundLog = 3;      // floor(log2(ANS_LOG_TAB_SIZE + 1))，ANS_LOG_TAB_SIZE = 12

    private static readonly JxlHybridUintConfig[] _candidates =
    [
        new(4, 2, 0),
        new(4, 1, 1),
        new(4, 2, 1),
        new(2, 0, 0),
        new(0, 0, 0),
    ];

    /// <summary>按 token 统计量构造熵编码配置</summary>
    /// <param name="tokens">全部 token；上下文须小于 <paramref name="numContexts"/></param>
    /// <param name="numContexts">上下文数量，等于 MA 树叶子数量</param>
    /// <returns>熵编码配置</returns>
    public static JxlEntropyCode Build(IReadOnlyList<JxlToken> tokens, Int32 numContexts)
    {
        if (tokens == null) throw new ArgumentNullException(nameof(tokens));
        if (numContexts is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(numContexts));

        var values = new List<UInt32>[numContexts];
        for (var i = 0; i < numContexts; i++) values[i] = [];

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Context < 0 || token.Context >= numContexts) throw new InvalidOperationException("token 上下文越界。");
            values[token.Context].Add(token.Value);
        }

        var code = new JxlEntropyCode
        {
            ContextMap = new Int32[numContexts],
            UintConfigs = new JxlHybridUintConfig[numContexts],
            Counts = new Int32[numContexts][],
        };

        var maxToken = 0;
        for (var c = 0; c < numContexts; c++)
        {
            var config = ChooseConfig(values[c], out var tokenCounts);
            code.UintConfigs[c] = config;
            code.ContextMap[c] = c;
            code.Counts[c] = tokenCounts;

            for (var i = tokenCounts.Length - 1; i > maxToken; i--)
            {
                if (tokenCounts[i] > 0)
                {
                    maxToken = i;
                    break;
                }
            }
        }

        var logAlpha = 5;
        while (maxToken >= 1 << logAlpha) logAlpha++;
        if (logAlpha > 8) throw new NotSupportedException("超出 JPEG XL 单字节字母表范围的残差无法编码。");
        code.LogAlphaSize = logAlpha;

        for (var c = 0; c < numContexts; c++) code.Counts[c] = Normalize(code.Counts[c]);

        return code;
    }

    /// <summary>写出熵编码配置（直方图部分）</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="code">熵编码配置</param>
    /// <param name="numContexts">上下文数量</param>
    public static void WriteHistograms(JxlBitWriter writer, JxlEntropyCode code, Int32 numContexts)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (code == null) throw new ArgumentNullException(nameof(code));

        writer.WriteBit(false);     // 不使用 LZ77

        if (numContexts > 1)
        {
            var histograms = code.Counts.Length;
            if (histograms > 8) throw new NotSupportedException("上下文数量超过 8 时无法使用简单上下文映射。");

            var bits = JxlMath.CeilLog2(histograms);
            writer.WriteBit(true);
            writer.WriteBits((UInt32)bits, 2);
            if (bits > 0)
            {
                for (var i = 0; i < numContexts; i++) writer.WriteBits((UInt32)code.ContextMap[i], bits);
            }
        }

        writer.WriteBit(false);     // 使用 ANS 而非前缀码
        writer.WriteBits((UInt32)(code.LogAlphaSize - 5), 2);
        foreach (var config in code.UintConfigs) config.Write(writer, code.LogAlphaSize);
        foreach (var counts in code.Counts) WriteHistogram(writer, counts);
    }

    /// <summary>写出 token 流</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="tokens">token 列表，按解码顺序排列</param>
    /// <param name="code">熵编码配置</param>
    public static void WriteTokens(JxlBitWriter writer, IReadOnlyList<JxlToken> tokens, JxlEntropyCode code)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (tokens == null) throw new ArgumentNullException(nameof(tokens));
        if (code == null) throw new ArgumentNullException(nameof(code));

        var count = tokens.Count;
        var words = new Int32[count];
        var extras = new UInt32[count];
        var extraBits = new Int32[count];
        var encoder = new JxlAnsSymbolEncoder(code.Tables);

        for (var i = count - 1; i >= 0; i--)
        {
            var token = tokens[i];
            var histogram = code.ContextMap[token.Context];
            code.UintConfigs[histogram].Encode(token.Value, out var symbol, out var extra, out var bits);
            extras[i] = extra;
            extraBits[i] = bits;
            words[i] = encoder.Encode(histogram, symbol, out var word) ? word : -1;
        }

        writer.WriteBits(encoder.State, 32);
        for (var i = 0; i < count; i++)
        {
            if (words[i] >= 0) writer.WriteBits((UInt32)words[i], 16);
            if (extraBits[i] > 0) writer.WriteBits(extras[i], extraBits[i]);
        }
    }

    private static JxlHybridUintConfig ChooseConfig(List<UInt32> values, out Int32[] counts)
    {
        if (values.Count == 0)
        {
            counts = [JxlAnsHistogram.Total];

            return _candidates[0];
        }

        var best = default(JxlHybridUintConfig);
        Int32[] bestCounts = null;
        var bestCost = Double.MaxValue;

        foreach (var config in _candidates)
        {
            var maxToken = 0;
            var extraBits = 0L;
            var histogram = new Dictionary<Int32, Int32>();
            foreach (var value in values)
            {
                config.Encode(value, out var token, out _, out var bits);
                if (token > maxToken) maxToken = token;
                extraBits += bits;
                histogram.TryGetValue(token, out var existing);
                histogram[token] = existing + 1;
            }

            if (maxToken >= JxlAnsHistogram.MaxAlphabet) continue;

            var total = (Double)values.Count;
            var entropy = 0d;
            foreach (var pair in histogram) entropy += pair.Value * Math.Log(total / pair.Value, 2);

            var cost = entropy + extraBits;
            if (cost >= bestCost) continue;

            var array = new Int32[maxToken + 1];
            foreach (var pair in histogram) array[pair.Key] = pair.Value;

            bestCost = cost;
            best = config;
            bestCounts = array;
        }

        counts = bestCounts ?? throw new NotSupportedException("无法找到合适的混合整数配置。");

        return best;
    }

    /// <summary>把计数归一化到 4096，并保证最大频次符号的位宽唯一</summary>
    /// <remarks>
    /// 除最大频次符号外，其余频次上限压到 1023，使位宽不超过 11，从而让被省略符号的位宽
    /// 可以取 12（13 是游程符号，必须避开）。
    /// </remarks>
    private static Int32[] Normalize(Int32[] raw)
    {
        const Int32 total = JxlAnsHistogram.Total;
        const Int32 maxOthers = 1023;

        var length = raw.Length;
        while (length > 1 && raw[length - 1] == 0) length--;

        var sum = 0L;
        var omit = 0;
        for (var i = 0; i < length; i++)
        {
            sum += raw[i];
            if (raw[i] > raw[omit]) omit = i;
        }

        if (sum == 0) return [total];

        var counts = new Int32[length];
        var assigned = 0;
        for (var i = 0; i < length; i++)
        {
            if (i == omit || raw[i] <= 0) continue;

            var value = (Int32)(raw[i] * (Int64)total / sum);
            if (value < 1) value = 1;
            if (value > maxOthers) value = maxOthers;
            counts[i] = value;
            assigned += value;
        }

        var rest = total - assigned;
        while (rest < 1)
        {
            var best = -1;
            for (var i = 0; i < length; i++)
            {
                if (i == omit || counts[i] <= 1) continue;
                if (best < 0 || counts[i] > counts[best]) best = i;
            }
            if (best < 0) break;

            counts[best]--;
            rest++;
        }

        counts[omit] = rest;

        return counts;
    }

    private static Boolean IsFlat(Int32[] counts, Int32 length)
    {
        var per = JxlAnsHistogram.Total / length;
        var extra = JxlAnsHistogram.Total % length;
        for (var i = 0; i < length; i++)
        {
            if (counts[i] != per + (i < extra ? 1 : 0)) return false;
        }

        return true;
    }

    private static void WriteHistogram(JxlBitWriter writer, Int32[] counts)
    {
        var length = counts.Length;
        while (length > 0 && counts[length - 1] == 0) length--;
        if (length == 0)
        {
            WriteSingle(writer, 0);

            return;
        }

        var used = 0;
        var first = -1;
        var second = -1;
        for (var i = 0; i < length; i++)
        {
            if (counts[i] <= 0) continue;

            used++;
            if (first < 0) first = i;
            else if (second < 0) second = i;
        }

        if (used == 1)
        {
            WriteSingle(writer, first);

            return;
        }

        if (used == 2 && counts[first] is > 0 and < JxlAnsHistogram.Total)
        {
            WriteDouble(writer, first, counts[first], second);

            return;
        }

        if (IsFlat(counts, length))
        {
            WriteFlat(writer, length);

            return;
        }

        WriteGeneral(writer, counts, length);
    }

    private static void WriteSingle(JxlBitWriter writer, Int32 symbol)
    {
        writer.WriteBit(true);
        writer.WriteBit(false);
        JxlAnsHistogram.WriteVarLenUint8(writer, symbol);
    }

    private static void WriteDouble(JxlBitWriter writer, Int32 symbol0, Int32 count0, Int32 symbol1)
    {
        writer.WriteBit(true);
        writer.WriteBit(true);
        JxlAnsHistogram.WriteVarLenUint8(writer, symbol0);
        JxlAnsHistogram.WriteVarLenUint8(writer, symbol1);
        writer.WriteBits((UInt32)count0, JxlAnsHistogram.LogTotal);
    }

    private static void WriteFlat(JxlBitWriter writer, Int32 alphabetSize)
    {
        writer.WriteBit(false);
        writer.WriteBit(true);
        JxlAnsHistogram.WriteVarLenUint8(writer, alphabetSize - 1);
    }

    private static void WriteGeneral(JxlBitWriter writer, Int32[] counts, Int32 length)
    {
        var omit = 0;
        for (var i = 1; i < length; i++)
        {
            if (counts[i] > counts[omit]) omit = i;
        }

        var widths = new Int32[length];
        var maxWidth = 0;
        for (var i = 0; i < length; i++)
        {
            if (i == omit || counts[i] <= 0) continue;

            widths[i] = JxlMath.FloorLog2((UInt32)counts[i]) + 1;
            if (widths[i] > maxWidth) maxWidth = widths[i];
        }
        widths[omit] = maxWidth + 1 < 10 ? 10 : maxWidth + 1;

        var runs = new Int32[length];
        var last = 0;
        for (var i = 1; i <= length; i++)
        {
            if (i == length || i == omit || i == omit + 1 || counts[i] != counts[last])
            {
                runs[last] = i - last;
                last = i;
            }
        }

        writer.WriteBit(false);
        writer.WriteBit(false);
        WriteShift(writer, 11);
        JxlAnsHistogram.WriteVarLenUint8(writer, length - 3);

        for (var i = 0; i < length; i++)
        {
            var width = widths[i];
            writer.WriteBits(JxlAnsHistogram.WidthCodeBits[width], JxlAnsHistogram.WidthCodeLengths[width]);
            if (runs[i] >= 5)
            {
                writer.WriteBits(JxlAnsHistogram.WidthCodeBits[RepIndex], JxlAnsHistogram.WidthCodeLengths[RepIndex]);
                JxlAnsHistogram.WriteVarLenUint8(writer, runs[i] - 5);
                i += runs[i] - 1;
            }
        }

        for (var i = 0; i < length; i++)
        {
            var width = widths[i];
            if (width > 1 && i != omit)
            {
                var code = width - 1;
                writer.WriteBits((UInt32)(counts[i] - (1 << code)), code);
            }
            if (runs[i] >= 5) i += runs[i] - 1;
        }
    }

    private static void WriteShift(JxlBitWriter writer, Int32 shift)
    {
        // 与 libjxl 一致：method 的以 2 为底对数为 unary 前缀，(2^log-1) 全 1 表示 log 个 1；
        // 仅当 log 不等于上界 floor(log2(ANS_LOG_TAB_SIZE + 1)) = 3 时才追加终止 0。
        var method = (shift < 11 ? shift : 11) + 1;
        var log = JxlMath.FloorLog2((UInt32)method);
        writer.WriteBits((UInt32)((1 << log) - 1), log);
        if (log != UpperBoundLog) writer.WriteBit(false);
        writer.WriteBits((UInt32)(((1 << log) - 1) & method), log);
    }
}
