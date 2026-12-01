namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 前缀码（Huffman）表</summary>
/// <remarks>
/// 按 libjxl <c>BuildHuffmanTable</c> 的约定：长度相同的符号按符号值升序分配规范码，
/// 再按位反转成「先读低位」的码字，因此这里以 (码长, 反转后码字) 查表解码。
/// </remarks>
internal sealed class JxlHuffmanTable
{
    private readonly Dictionary<Int64, Int32> _codes = [];
    private readonly Int32 _maxLength;
    private readonly Int32 _single = -1;

    private JxlHuffmanTable(Int32 single) => _single = single;

    private JxlHuffmanTable(Dictionary<Int64, Int32> codes, Int32 maxLength)
    {
        _codes = codes;
        _maxLength = maxLength;
    }

    /// <summary>单一符号的码表，解码不消耗位</summary>
    /// <param name="symbol">符号</param>
    /// <returns>码表</returns>
    public static JxlHuffmanTable Single(Int32 symbol) => new(symbol);

    /// <summary>按符号码长构造码表</summary>
    /// <param name="lengths">每个符号的码长，0 表示未使用</param>
    /// <returns>码表</returns>
    public static JxlHuffmanTable FromLengths(Int32[] lengths)
    {
        if (lengths == null) throw new ArgumentNullException(nameof(lengths));

        var used = new List<Int32>();
        var maxLength = 0;
        for (var i = 0; i < lengths.Length; i++)
        {
            if (lengths[i] <= 0) continue;

            used.Add(i);
            if (lengths[i] > maxLength) maxLength = lengths[i];
        }

        if (used.Count == 0) throw new InvalidDataException("JPEG XL Huffman 码表为空。");
        if (used.Count == 1) return Single(used[0]);

        // 规范 Huffman：短码先分配，每层起点是上一层已用空间左移一位
        var codes = new Dictionary<Int64, Int32>(used.Count);
        var code = 0;
        for (var length = 1; length <= maxLength; length++)
        {
            code <<= 1;
            foreach (var symbol in used)
            {
                if (lengths[symbol] != length) continue;

                codes[((Int64)length << 32) | (UInt32)Reverse(code, length)] = symbol;
                code++;
            }
        }

        return new JxlHuffmanTable(codes, maxLength);
    }

    /// <summary>读取一个符号</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>符号值</returns>
    public Int32 ReadSymbol(JxlBitReader reader)
    {
        if (_single >= 0) return _single;

        var code = 0;
        for (var length = 1; length <= _maxLength; length++)
        {
            if (reader.ReadBit()) code |= 1 << (length - 1);
            if (_codes.TryGetValue(((Int64)length << 32) | (UInt32)code, out var symbol)) return symbol;
        }

        throw new InvalidDataException("JPEG XL Huffman 码字非法。");
    }

    private static Int32 Reverse(Int32 value, Int32 length)
    {
        var result = 0;
        for (var i = 0; i < length; i++)
        {
            result = (result << 1) | (value & 1);
            value >>= 1;
        }

        return result;
    }
}

/// <summary>JPEG XL 前缀码读取</summary>
/// <remarks>
/// 与 libjxl <c>HuffmanDecodingData::ReadFromBitStream</c> 对齐：2 位选择「简单码 / 跳过位数」，
/// 简单码直接写 1~5 个符号；复杂路径先读 18 个码长效码长，再用它解出各符号的码长。
/// </remarks>
internal static class JxlHuffmanDecoder
{
    private static readonly Int32[] _codeLengthOrder = [1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15];
    private const Int32 CodeLengthCodes = 18;
    private const Int32 DefaultCodeLength = 8;
    private const Int32 RepeatCode = 16;

    // 静态 4 位码：低 4 位索引 -> (码长 << 8) | 码长值
    private static readonly Int32[] _staticCodeLengthLookup = BuildStaticLookup();

    /// <summary>读取一张前缀码表</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="alphabetSize">字母表大小</param>
    /// <returns>码表</returns>
    public static JxlHuffmanTable Read(JxlBitReader reader, Int32 alphabetSize)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        if (alphabetSize < 1) throw new ArgumentOutOfRangeException(nameof(alphabetSize));

        var selector = (Int32)reader.ReadBits(2);
        if (selector == 1) return ReadSimple(reader, alphabetSize);

        var lengths = new Int32[alphabetSize];
        var codeLengths = new Int32[CodeLengthCodes];
        var space = 32;
        var codes = 0;

        for (var i = selector; i < CodeLengthCodes && space > 0; i++)
        {
            var entry = _staticCodeLengthLookup[(Int32)reader.PeekBits(4)];
            var bits = entry >> 8;
            var value = entry & 0xFF;
            reader.ReadBits(bits);

            var index = _codeLengthOrder[i];
            codeLengths[index] = value;
            if (value != 0)
            {
                space -= 32 >> value;
                codes++;
            }
        }

        if (codes != 1 && space != 0) throw new InvalidDataException("JPEG XL 码长效码表非法。");

        var table = JxlHuffmanTable.FromLengths(codeLengths);
        var symbol = 0;
        var previous = DefaultCodeLength;
        var repeat = 0;
        var repeatLength = 0;
        var remaining = 32768;

        while (symbol < alphabetSize && remaining > 0)
        {
            var codeLength = table.ReadSymbol(reader);
            if (codeLength < RepeatCode)
            {
                repeat = 0;
                lengths[symbol++] = codeLength;
                if (codeLength != 0)
                {
                    previous = codeLength;
                    remaining -= 32768 >> codeLength;
                }

                continue;
            }

            var extraBits = codeLength - 14;
            var newLength = codeLength == RepeatCode ? previous : 0;
            if (repeatLength != newLength)
            {
                repeat = 0;
                repeatLength = newLength;
            }

            var oldRepeat = repeat;
            if (repeat > 0)
            {
                repeat -= 2;
                repeat <<= extraBits;
            }
            repeat += (Int32)reader.ReadBits(extraBits) + 3;
            var delta = repeat - oldRepeat;
            if (symbol + delta > alphabetSize) throw new InvalidDataException("JPEG XL 码长游程越界。");

            for (var i = 0; i < delta; i++) lengths[symbol++] = repeatLength;
            if (repeatLength != 0) remaining -= delta << (15 - repeatLength);
        }

        if (remaining != 0) throw new InvalidDataException("JPEG XL 码长未填满码空间。");

        return JxlHuffmanTable.FromLengths(lengths);
    }

    private static JxlHuffmanTable ReadSimple(JxlBitReader reader, Int32 alphabetSize)
    {
        var maxBits = alphabetSize > 1 ? JxlMath.FloorLog2((UInt32)(alphabetSize - 1)) + 1 : 0;

        var count = (Int32)reader.ReadBits(2) + 1;
        var symbols = new Int32[4];
        for (var i = 0; i < count; i++)
        {
            var symbol = (Int32)reader.ReadBits(maxBits);
            if (symbol >= alphabetSize) throw new InvalidDataException("JPEG XL 简单码符号越界。");

            symbols[i] = symbol;
        }
        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                if (symbols[i] == symbols[j]) throw new InvalidDataException("JPEG XL 简单码符号重复。");
            }
        }

        if (count == 4 && reader.ReadBit()) count = 5;

        var lengths = new Int32[alphabetSize];
        switch (count)
        {
            case 1:
                return JxlHuffmanTable.Single(symbols[0]);

            case 2:
                if (symbols[0] > symbols[1]) (symbols[0], symbols[1]) = (symbols[1], symbols[0]);
                lengths[symbols[0]] = 1;
                lengths[symbols[1]] = 1;
                break;

            case 3:
                if (symbols[1] > symbols[2]) (symbols[1], symbols[2]) = (symbols[2], symbols[1]);
                lengths[symbols[0]] = 1;
                lengths[symbols[1]] = 2;
                lengths[symbols[2]] = 2;
                break;

            case 4:
                Array.Sort(symbols, 0, 4);
                for (var i = 0; i < 4; i++) lengths[symbols[i]] = 2;
                break;

            default:
                if (symbols[2] > symbols[3]) (symbols[2], symbols[3]) = (symbols[3], symbols[2]);
                lengths[symbols[0]] = 1;
                lengths[symbols[1]] = 2;
                lengths[symbols[2]] = 3;
                lengths[symbols[3]] = 3;
                break;
        }

        return JxlHuffmanTable.FromLengths(lengths);
    }

    private static Int32[] BuildStaticLookup()
    {
        // libjxl 静态表直接以 4 位取值索引：(码长, 码长值)
        ReadOnlySpan<Int32> bits = [2, 2, 2, 3, 2, 2, 2, 4, 2, 2, 2, 3, 2, 2, 2, 4];
        ReadOnlySpan<Int32> values = [0, 4, 3, 2, 0, 4, 3, 1, 0, 4, 3, 2, 0, 4, 3, 5];

        var lookup = new Int32[16];
        for (var index = 0; index < 16; index++) lookup[index] = (bits[index] << 8) | values[index];

        return lookup;
    }
}
