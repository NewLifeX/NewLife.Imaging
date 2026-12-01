namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL ANS 直方图</summary>
/// <remarks>
/// 按 libjxl <c>enc_ans.cc</c> 与 <c>dec_ans.cc</c> 的四条路径实现：
/// 平铺直方图（每个符号概率相同）、单符号退化直方图、双符号直方图与通用「对数计数 + 游程」直方图；
/// 计数总和固定为 <see cref="Total"/>。
/// </remarks>
internal static class JxlAnsHistogram
{
    /// <summary>概率表大小，对应 12 位精度</summary>
    public const Int32 Total = 1 << 12;

    /// <summary>概率表的以 2 为底对数</summary>
    public const Int32 LogTotal = 12;

    /// <summary>单符号直方图的最大字母表</summary>
    public const Int32 MaxAlphabet = 256;

    /// <summary>「计数位宽」静态 Huffman 码的码字，按位宽索引</summary>
    public static readonly Byte[] WidthCodeBits = [17, 11, 15, 3, 9, 7, 4, 2, 5, 6, 0, 33, 1, 65];

    /// <summary>「计数位宽」静态 Huffman 码的码长，按位宽索引</summary>
    public static readonly Byte[] WidthCodeLengths = [5, 4, 4, 4, 4, 4, 3, 3, 3, 3, 3, 6, 7, 7];

    /// <summary>游程符号在位宽表中的索引</summary>
    public const Int32 RunIndex = 13;

    // 解码查表：低 7 位 -> (码长 << 8) | 位宽
    private static readonly Int32[] _widthCodeLookup = BuildWidthCodeLookup();

    /// <summary>写入平铺直方图</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="alphabetSize">字母表大小，需为 2 的幂且不超过 <see cref="MaxAlphabet"/></param>
    public static void WriteFlat(JxlBitWriter writer, Int32 alphabetSize)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (alphabetSize is < 1 or > MaxAlphabet || (alphabetSize & (alphabetSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(alphabetSize), "字母表大小必须是 2 的幂。");

        writer.WriteBit(false);
        writer.WriteBit(true);
        WriteVarLenUint8(writer, alphabetSize - 1);
    }

    /// <summary>写入单符号直方图</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="symbol">唯一出现的符号</param>
    public static void WriteSingle(JxlBitWriter writer, Int32 symbol)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (symbol is < 0 or >= MaxAlphabet) throw new ArgumentOutOfRangeException(nameof(symbol));

        writer.WriteBit(true);
        writer.WriteBit(false);
        WriteVarLenUint8(writer, symbol);
    }

    /// <summary>写入双符号直方图</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="symbol0">第一个符号</param>
    /// <param name="count0">第一个符号的计数，取值 1~<see cref="Total"/>-1</param>
    /// <param name="symbol1">第二个符号</param>
    public static void WriteDouble(JxlBitWriter writer, Int32 symbol0, Int32 count0, Int32 symbol1)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (symbol0 == symbol1) throw new ArgumentException("两个符号必须不同。", nameof(symbol1));
        if (symbol0 is < 0 or >= MaxAlphabet) throw new ArgumentOutOfRangeException(nameof(symbol0));
        if (symbol1 is < 0 or >= MaxAlphabet) throw new ArgumentOutOfRangeException(nameof(symbol1));
        if (count0 is < 1 or >= Total) throw new ArgumentOutOfRangeException(nameof(count0));

        writer.WriteBit(true);
        writer.WriteBit(true);
        WriteVarLenUint8(writer, symbol0);
        WriteVarLenUint8(writer, symbol1);
        writer.WriteBits((UInt32)count0, LogTotal);
    }

    /// <summary>读取直方图计数</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="counts">计数数组，总和为 <see cref="Total"/></param>
    /// <returns>读取成功返回 true</returns>
    public static Boolean TryRead(JxlBitReader reader, out Int32[] counts)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        counts = null;
        var simpleCode = reader.ReadBit();
        if (simpleCode)
        {
            var numSymbols = (Int32)reader.ReadBits(1) + 1;
            Span<Int32> symbols = stackalloc Int32[2];
            var maxSymbol = 0;
            for (var i = 0; i < numSymbols; i++)
            {
                symbols[i] = ReadVarLenUint8(reader);
                if (symbols[i] > maxSymbol) maxSymbol = symbols[i];
            }

            var result = new Int32[maxSymbol + 1];
            if (numSymbols == 1)
            {
                result[symbols[0]] = Total;
            }
            else
            {
                if (symbols[0] == symbols[1]) return false;
                result[symbols[0]] = (Int32)reader.ReadBits(LogTotal);
                result[symbols[1]] = Total - result[symbols[0]];
                if (result[symbols[1]] <= 0) return false;
            }

            counts = result;

            return true;
        }

        if (reader.ReadBit())
        {
            var alphabetSize = ReadVarLenUint8(reader) + 1;
            if (alphabetSize > Total) return false;

            var flat = new Int32[alphabetSize];
            for (var i = 0; i < alphabetSize; i++) flat[i] = Total / alphabetSize;
            for (var i = 0; i < Total % alphabetSize; i++) flat[i]++;
            counts = flat;

            return true;
        }

        return TryReadGeneral(reader, out counts);
    }

    /// <summary>读取通用「对数计数 + 游程」直方图</summary>
    /// <remarks>与 libjxl <c>ReadHistogram</c> 的通用分支逐位对齐，是 <see cref="JxlEntropyEncoder"/> 通用路径的逆运算。</remarks>
    private static Boolean TryReadGeneral(JxlBitReader reader, out Int32[] counts)
    {
        counts = null;

        // shift 采用「若干 1 + 终止」的前缀码，log 达到上界时省略终止位
        const Int32 upperBoundLog = 3;
        var log = 0;
        while (log < upperBoundLog && reader.ReadBit()) log++;

        var shift = (Int32)(reader.ReadBits(log) | (1u << log)) - 1;
        if (shift > LogTotal + 1) return false;

        var length = ReadVarLenUint8(reader) + 3;
        if (length > MaxAlphabet) return false;

        var logCounts = new Int32[length];
        var runs = new Int32[length];
        var omitLog = -1;
        var omitPos = -1;

        for (var i = 0; i < length; i++)
        {
            var entry = _widthCodeLookup[(Int32)reader.PeekBits(7)];
            var bits = entry >> 8;
            var logcount = (entry & 0xFF) - 1;
            reader.ReadBits(bits);

            logCounts[i] = logcount;
            if (logcount == LogTotal)
            {
                var run = ReadVarLenUint8(reader);
                runs[i] = run + 5;
                i += run + 3;

                continue;
            }

            if (logcount > omitLog)
            {
                omitLog = logcount;
                omitPos = i;
            }
        }

        if (omitPos < 0) return false;
        if (omitPos + 1 < length && logCounts[omitPos + 1] == LogTotal) return false;

        var result = new Int32[length];
        var previous = 0;
        var same = 0;
        var total = 0;
        for (var i = 0; i < length; i++)
        {
            if (runs[i] > 0)
            {
                same = runs[i] - 1;
                previous = i > 0 ? result[i - 1] : 0;
            }

            if (same > 0)
            {
                result[i] = previous;
                same--;
            }
            else
            {
                var code = logCounts[i];
                if (i == omitPos || code < 0) continue;

                if (shift == 0 || code == 0)
                {
                    result[i] = 1 << code;
                }
                else
                {
                    var bitcount = GetPopulationCountPrecision(code, shift);
                    var extra = bitcount > 0 ? (Int32)reader.ReadBits(bitcount) : 0;
                    result[i] = (1 << code) + (extra << (code - bitcount));
                }
            }

            total += result[i];
        }

        result[omitPos] = Total - total;
        if (result[omitPos] <= 0) return false;

        counts = result;

        return true;
    }

    /// <summary>计算直方图计数在指定位移下保留的尾数位数</summary>
    /// <param name="logcount">计数的以 2 为底对数</param>
    /// <param name="shift">精度位移</param>
    /// <returns>保留的位数</returns>
    public static Int32 GetPopulationCountPrecision(Int32 logcount, Int32 shift)
    {
        var value = Math.Min(logcount, shift - ((LogTotal - logcount) >> 1));

        return value < 0 ? 0 : value;
    }

    private static Int32[] BuildWidthCodeLookup()
    {
        const Int32 peek = 1 << 7;
        var lookup = new Int32[peek];
        for (var index = 0; index < peek; index++)
        {
            for (var width = 0; width < WidthCodeBits.Length; width++)
            {
                var length = WidthCodeLengths[width];
                var mask = (1 << length) - 1;
                if ((index & mask) == WidthCodeBits[width])
                {
                    lookup[index] = (length << 8) | width;

                    break;
                }
            }
        }

        return lookup;
    }

    /// <summary>写入 0~255 的变长整数</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="value">待写入的值</param>
    public static void WriteVarLenUint8(JxlBitWriter writer, Int32 value)
    {
        if (value is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(value));
        if (value == 0)
        {
            writer.WriteBit(false);

            return;
        }

        writer.WriteBit(true);
        var nbits = JxlMath.FloorLog2((UInt32)value);
        writer.WriteBits((UInt32)nbits, 3);
        writer.WriteBits((UInt32)(value - (1 << nbits)), nbits);
    }

    /// <summary>读取 0~255 的变长整数</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>读取到的值</returns>
    public static Int32 ReadVarLenUint8(JxlBitReader reader)
    {
        if (!reader.ReadBit()) return 0;

        var nbits = (Int32)reader.ReadBits(3);
        if (nbits == 0) return 1;

        return (Int32)reader.ReadBits(nbits) + (1 << nbits);
    }

    /// <summary>由计数创建归一化直方图（总和不足时按比例补齐，不改变非零符号集合）</summary>
    /// <param name="frequencies">各符号出现次数</param>
    /// <returns>总和为 <see cref="Total"/> 的计数</returns>
    public static Int32[] Normalize(ReadOnlySpan<Int32> frequencies)
    {
        var counts = new Int32[frequencies.Length];
        var sum = 0L;
        foreach (var value in frequencies) sum += value;
        if (sum <= 0) throw new ArgumentException("直方图不能为空。", nameof(frequencies));

        var assigned = 0;
        var best = -1;
        for (var i = 0; i < frequencies.Length; i++)
        {
            if (frequencies[i] <= 0) continue;

            var count = (Int32)((Int64)frequencies[i] * Total / sum);
            if (count == 0) count = 1;
            counts[i] = count;
            assigned += count;
            if (best < 0 || frequencies[i] > frequencies[best]) best = i;
        }

        counts[best] += Total - assigned;

        return counts;
    }
}
