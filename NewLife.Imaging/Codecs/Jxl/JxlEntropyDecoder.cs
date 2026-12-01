namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 熵编码读取器</summary>
/// <remarks>
/// 与 <see cref="JxlEntropyEncoder.WriteHistograms"/> 互逆，并覆盖 libjxl 的可选特性：
/// LZ77 窗口、简单与复杂上下文映射、rANS 与前缀码两种编码方式。读取顺序与
/// libjxl <c>DecodeHistograms</c> 一致：LZ77 参数 → 上下文映射 → 字母表位数 → 混合整数配置 → 直方图。
/// </remarks>
internal sealed class JxlEntropyDecoder
{
    /// <summary>LZ77 距离窗口大小</summary>
    public const Int32 Lz77WindowSize = 1 << 20;

    /// <summary>特殊距离码数量</summary>
    public const Int32 NumSpecialDistances = 120;

    /// <summary>字母表大小的以 2 为底对数，取值 5~8</summary>
    public Int32 LogAlphaSize = 5;

    /// <summary>每个直方图的混合整数配置</summary>
    public JxlHybridUintConfig[] UintConfigs = [];

    /// <summary>每个直方图的频次，总和为 4096</summary>
    public Int32[][] Counts = [];

    /// <summary>上下文到直方图的映射</summary>
    public Int32[] ContextMap = [];

    /// <summary>是否使用前缀码（Huffman）而非 rANS</summary>
    public Boolean UsePrefixCode;

    /// <summary>前缀码表，仅在 <see cref="UsePrefixCode"/> 为 true 时有效</summary>
    public JxlHuffmanTable[] HuffmanTables;

    /// <summary>是否启用 LZ77</summary>
    public Boolean Lz77Enabled;

    /// <summary>LZ77 长度符号的下界，大于等于该值的符号表示一次复制</summary>
    public Int32 Lz77MinSymbol = 224;

    /// <summary>LZ77 最短复制长度</summary>
    public Int32 Lz77MinLength = 3;

    /// <summary>LZ77 长度符号的混合整数配置</summary>
    public JxlHybridUintConfig Lz77LengthConfig;

    /// <summary>LZ77 距离符号使用的直方图编号</summary>
    public Int32 Lz77DistanceContext;

    /// <summary>直方图数量</summary>
    public Int32 HistogramCount => UsePrefixCode ? HuffmanTables?.Length ?? 0 : Counts.Length;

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

    /// <summary>读取熵编码头</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="numContexts">上下文数量</param>
    /// <param name="disallowLz77">是否禁止 LZ77</param>
    /// <returns>熵编码配置</returns>
    public static JxlEntropyDecoder Read(JxlBitReader reader, Int32 numContexts, Boolean disallowLz77 = false)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        if (numContexts < 1) throw new ArgumentOutOfRangeException(nameof(numContexts));

        var code = new JxlEntropyDecoder();

        if (reader.ReadBit())
        {
            if (disallowLz77) throw new InvalidDataException("JPEG XL 此处禁止 LZ77。");

            code.Lz77Enabled = true;
            code.Lz77MinSymbol = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(224), JxlFields.U32Option.Val(512), JxlFields.U32Option.Val(4096), JxlFields.U32Option.BitsOffset(15, 8));
            code.Lz77MinLength = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(3), JxlFields.U32Option.Val(4), JxlFields.U32Option.BitsOffset(2, 5), JxlFields.U32Option.BitsOffset(8, 9));
            numContexts++;
            code.Lz77LengthConfig = JxlHybridUintConfig.Read(reader, 8);
        }

        code.ContextMap = new Int32[numContexts];
        if (numContexts > 1) DecodeContextMap(reader, code.ContextMap, out _);

        if (code.Lz77Enabled) code.Lz77DistanceContext = code.ContextMap[numContexts - 1];

        code.UsePrefixCode = reader.ReadBit();
        var count = numContexts > 1 ? Max(code.ContextMap) + 1 : 1;

        if (code.UsePrefixCode)
        {
            code.LogAlphaSize = 15;
            code.UintConfigs = new JxlHybridUintConfig[count];
            for (var i = 0; i < count; i++) code.UintConfigs[i] = JxlHybridUintConfig.Read(reader, code.LogAlphaSize);

            // 与 libjxl 一致：先读全部字母表大小，再逐个读码表
            var alphabetSizes = new Int32[count];
            for (var i = 0; i < count; i++)
            {
                alphabetSizes[i] = ReadVarLenUint16(reader) + 1;
                if (alphabetSizes[i] > 1 << 15) throw new InvalidDataException("JPEG XL 前缀码字母表越界。");
            }

            code.HuffmanTables = new JxlHuffmanTable[count];
            for (var i = 0; i < count; i++)
                code.HuffmanTables[i] = alphabetSizes[i] > 1 ? JxlHuffmanDecoder.Read(reader, alphabetSizes[i]) : JxlHuffmanTable.Single(0);

            return code;
        }

        code.LogAlphaSize = (Int32)reader.ReadBits(2) + 5;

        code.UintConfigs = new JxlHybridUintConfig[count];
        for (var i = 0; i < count; i++) code.UintConfigs[i] = JxlHybridUintConfig.Read(reader, code.LogAlphaSize);


        code.Counts = new Int32[count][];
        for (var i = 0; i < count; i++)
        {
            if (!JxlAnsHistogram.TryRead(reader, out var counts) || counts == null)
                throw new InvalidDataException("JPEG XL 直方图解析失败。");

            code.Counts[i] = counts;
        }

        return code;
    }

    /// <summary>读取上下文映射（简单编码或复杂编码 + 可选 MTF）</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="contextMap">目标映射</param>
    /// <param name="histogramCount">输出直方图数量</param>
    public static void DecodeContextMap(JxlBitReader reader, Int32[] contextMap, out Int32 histogramCount)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        if (contextMap == null) throw new ArgumentNullException(nameof(contextMap));

        if (reader.ReadBit())
        {
            var bits = (Int32)reader.ReadBits(2);
            if (bits != 0)
            {
                for (var i = 0; i < contextMap.Length; i++) contextMap[i] = (Int32)reader.ReadBits(bits);
            }
            else
            {
                Array.Clear(contextMap, 0, contextMap.Length);
            }
        }
        else
        {
            var useMtf = reader.ReadBit();
            var code = Read(reader, 1, contextMap.Length <= 2);
            var tokens = code.CreateTokenReader(reader);
            var maxSymbol = 0;
            for (var i = 0; i < contextMap.Length; i++)
            {
                var symbol = (Int32)tokens.Read(0);
                if (symbol > maxSymbol) maxSymbol = symbol;

                contextMap[i] = symbol;
            }

            if (maxSymbol >= 256) throw new InvalidDataException("JPEG XL 上下文映射超出 256 个直方图。");

            if (useMtf) InverseMoveToFront(contextMap);
        }

        histogramCount = Max(contextMap) + 1;
    }

    /// <summary>读取 16 位变长整数（libjxl <c>DecodeVarLenUint16</c>）</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>读到的值</returns>
    public static Int32 ReadVarLenUint16(JxlBitReader reader)
    {
        if (!reader.ReadBit()) return 0;

        var bits = (Int32)reader.ReadBits(4);
        if (bits == 0) return 1;

        return (1 << bits) + (Int32)reader.ReadBits(bits);
    }


    private static Int32 Max(Int32[] values)
    {
        var max = 0;
        foreach (var value in values)
        {
            if (value > max) max = value;
        }

        return max;
    }

    private static void InverseMoveToFront(Int32[] values)
    {
        Span<Int32> mtf = stackalloc Int32[256];
        for (var i = 0; i < 256; i++) mtf[i] = i;

        for (var i = 0; i < values.Length; i++)
        {
            var index = values[i];
            if (index is < 0 or > 255) throw new InvalidDataException("JPEG XL MTF 索引越界。");

            var value = mtf[index];
            for (var j = index; j > 0; j--) mtf[j] = mtf[j - 1];
            mtf[0] = value;
            values[i] = value;
        }
    }

    /// <summary>在当前位置之后创建 token 读取器（先读 32 位初始状态）</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="distanceMultiplier">零样本距离倍率，0 表示不使用特殊距离码</param>
    /// <returns>token 读取器</returns>
    public JxlTokenReader CreateTokenReader(JxlBitReader reader, Int32 distanceMultiplier = 0) => new(reader, this, distanceMultiplier);
}

/// <summary>JPEG XL token 流读取器</summary>
/// <remarks>
/// 与 <see cref="JxlEntropyEncoder.WriteTokens"/> 互逆：先取 32 位 rANS 初态，
/// 每读一个 token 先按状态查别名表得到符号，状态小于 2^16 时补一个 16 位归一化字，
/// 再按该直方图的混合整数配置读附加位。启用 LZ77 时符号达到阈值即触发窗口复制。
/// </remarks>
internal sealed class JxlTokenReader
{
    private const Int32 kWindowSize = JxlEntropyDecoder.Lz77WindowSize;
    private const Int32 kWindowMask = kWindowSize - 1;

    private readonly JxlBitReader _reader;
    private readonly JxlEntropyDecoder _code;
    private readonly Int32 _distanceMultiplier;
    private readonly UInt32[] _window;
    private UInt32 _state;
    private Int64 _numDecoded;
    private Int64 _copyPos;
    private Int64 _numToCopy;

    /// <summary>以熵编码配置创建读取器</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="code">熵编码配置</param>
    /// <param name="distanceMultiplier">零样本距离倍率，0 表示不使用特殊距离码</param>
    public JxlTokenReader(JxlBitReader reader, JxlEntropyDecoder code, Int32 distanceMultiplier = 0)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _code = code ?? throw new ArgumentNullException(nameof(code));
        _distanceMultiplier = distanceMultiplier;
        _state = code.UsePrefixCode ? JxlAnsDecoder.Signature : reader.ReadBits(32);
        if (code.Lz77Enabled) _window = new UInt32[kWindowSize];
    }

    /// <summary>当前 rANS 状态</summary>
    public UInt32 State => _state;

    /// <summary>读取一个 token</summary>
    /// <param name="context">上下文编号</param>
    /// <returns>还原后的整数值</returns>
    public UInt32 Read(Int32 context)
    {
        if (context < 0 || context >= _code.ContextMap.Length) throw new InvalidDataException("JPEG XL token 上下文越界。");

        return ReadClustered(_code.ContextMap[context]);
    }

    /// <summary>校验终止状态是否等于 rANS 签名</summary>
    /// <returns>状态正确返回 true</returns>
    public Boolean CheckFinalState() => _state == JxlAnsDecoder.Signature;

    private UInt32 ReadClustered(Int32 histogram)
    {
        if (_code.Lz77Enabled && _numToCopy > 0) return CopyFromWindow();

        var symbol = (Int32)ReadSymbol(histogram);
        if (_code.Lz77Enabled && symbol >= _code.Lz77MinSymbol)
        {
            var length = (Int64)ReadValue(_code.Lz77LengthConfig, symbol - _code.Lz77MinSymbol) + _code.Lz77MinLength;

            var distanceSymbol = (Int32)ReadSymbol(_code.Lz77DistanceContext);
            var distance = (Int64)ReadValue(_code.UintConfigs[_code.Lz77DistanceContext], distanceSymbol);
            if (_distanceMultiplier != 0)
            {
                distance = distance < JxlEntropyDecoder.NumSpecialDistances
                    ? SpecialDistance((Int32)distance, _distanceMultiplier)
                    : distance + 1 - JxlEntropyDecoder.NumSpecialDistances;
            }

            if (distance > _numDecoded) distance = _numDecoded;
            if (distance > kWindowSize) distance = kWindowSize;

            _copyPos = _numDecoded - distance;
            _numToCopy = length;
            if (distance == 0)
            {
                var fill = (Int32)Math.Min(_numToCopy, kWindowSize);
                for (var i = 0; i < fill; i++) _window[i] = 0;
            }

            return CopyFromWindow();
        }

        var value = ReadValue(_code.UintConfigs[histogram], symbol);
        if (_code.Lz77Enabled) _window[_numDecoded++ & kWindowMask] = value;

        return value;
    }

    private UInt32 CopyFromWindow()
    {
        var value = _window[_copyPos++ & kWindowMask];
        _numToCopy--;
        _window[_numDecoded++ & kWindowMask] = value;

        return value;
    }

    private UInt32 ReadSymbol(Int32 histogram)
    {
        if (_code.UsePrefixCode) return (UInt32)_code.HuffmanTables[histogram].ReadSymbol(_reader);

        var table = _code.Tables[histogram];

        var slot = (Int32)(_state & (JxlAnsHistogram.Total - 1));
        table.Lookup(slot, out var symbol, out var offset, out var frequency);
        if (frequency <= 0) throw new InvalidDataException("JPEG XL 直方图频次非法。");

        var next = (UInt32)frequency * (_state >> JxlAnsHistogram.LogTotal) + (UInt32)offset;
        if (next < (1u << 16)) next = (next << 16) | _reader.ReadBits(16);
        _state = next;

        return (UInt32)symbol;
    }

    private UInt32 ReadValue(JxlHybridUintConfig config, Int32 symbol)
    {
        var extra = 0u;
        if (symbol >= config.SplitToken)
        {
            var nbits = config.SplitExponent - (config.MsbInToken + config.LsbInToken) +
                        ((symbol - config.SplitToken) >> (config.MsbInToken + config.LsbInToken));
            if (nbits is < 0 or > 32) throw new InvalidDataException("JPEG XL 混合整数附加位越界。");

            extra = _reader.ReadBits(nbits);
        }

        return config.Decode(symbol, extra);
    }

    // WebP 无损的特殊距离码表
    private static readonly Int32[][] _specialDistances =
    [
        [0, 1], [1, 0], [1, 1], [-1, 1], [0, 2], [2, 0], [1, 2], [-1, 2],
        [2, 1], [-2, 1], [2, 2], [-2, 2], [0, 3], [3, 0], [1, 3], [-1, 3],
        [3, 1], [-3, 1], [2, 3], [-2, 3], [3, 2], [-3, 2], [0, 4], [4, 0],
        [1, 4], [-1, 4], [4, 1], [-4, 1], [3, 3], [-3, 3], [2, 4], [-2, 4],
        [4, 2], [-4, 2], [0, 5], [3, 4], [-3, 4], [4, 3], [-4, 3], [5, 0],
        [1, 5], [-1, 5], [5, 1], [-5, 1], [2, 5], [-2, 5], [5, 2], [-5, 2],
        [4, 4], [-4, 4], [3, 5], [-3, 5], [5, 3], [-5, 3], [0, 6], [6, 0],
        [1, 6], [-1, 6], [6, 1], [-6, 1], [2, 6], [-2, 6], [6, 2], [-6, 2],
        [4, 5], [-4, 5], [5, 4], [-5, 4], [3, 6], [-3, 6], [6, 3], [-6, 3],
        [0, 7], [7, 0], [1, 7], [-1, 7], [5, 5], [-5, 5], [7, 1], [-7, 1],
        [4, 6], [-4, 6], [6, 4], [-6, 4], [2, 7], [-2, 7], [7, 2], [-7, 2],
        [3, 7], [-3, 7], [7, 3], [-7, 3], [5, 6], [-5, 6], [6, 5], [-6, 5],
        [8, 0], [4, 7], [-4, 7], [7, 4], [-7, 4], [8, 1], [8, 2], [6, 6],
        [-6, 6], [8, 3], [5, 7], [-5, 7], [7, 5], [-7, 5], [8, 4], [6, 7],
        [-6, 7], [7, 6], [-7, 6], [8, 5], [7, 7], [-7, 7], [8, 6], [8, 7],
    ];

    private static Int32 SpecialDistance(Int32 index, Int32 multiplier)
    {
        var distance = _specialDistances[index][0] + multiplier * _specialDistances[index][1];

        return distance > 1 ? distance : 1;
    }
}
