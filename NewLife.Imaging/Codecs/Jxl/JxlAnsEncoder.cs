namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL rANS 编码器（平铺直方图）</summary>
/// <remarks>
/// 对齐 libjxl 解码端的 12 位精度 rANS：栈式编码、低位先出的 16 位归一化。
/// 只支持「每个符号概率相同」的平铺直方图且字母表为 2 的幂，
/// 此时 libjxl 的别名表退化为按符号连续分段（第 s 个符号占据槽位 [s*f, (s+1)*f)），
/// 与普通累积频次布局一致，因此编码端不需要重建别名表。
/// 符号按倒序编码，写出的 16 位字按「后进先出」逆序落盘，解码端顺序读取。
/// </remarks>
internal sealed class JxlAnsEncoder
{
    private readonly Int32 _logAlphaSize;
    private readonly Int32 _frequency;
    private readonly List<UInt32> _words = [];
    private UInt32 _state = JxlAnsDecoder.Signature;

    /// <summary>以字母表大小构造编码器</summary>
    /// <param name="alphabetSize">字母表大小，需为 2 的幂且不超过 <see cref="JxlAnsHistogram.MaxAlphabet"/></param>
    public JxlAnsEncoder(Int32 alphabetSize)
    {
        if (alphabetSize is < 1 or > JxlAnsHistogram.MaxAlphabet || (alphabetSize & (alphabetSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(alphabetSize), "字母表大小必须是 2 的幂。");

        _logAlphaSize = JxlMath.FloorLog2((UInt32)alphabetSize);
        _frequency = JxlAnsHistogram.Total >> _logAlphaSize;
    }

    /// <summary>每个符号的频次</summary>
    public Int32 Frequency => _frequency;

    /// <summary>编码一个符号（必须倒序调用）</summary>
    /// <param name="symbol">token，取值小于字母表大小</param>
    public void Encode(Int32 symbol)
    {
        if ((UInt32)symbol >= (UInt32)(JxlAnsHistogram.Total / _frequency))
            throw new ArgumentOutOfRangeException(nameof(symbol));

        var frequency = (UInt32)_frequency;
        var maximum = (UInt64)frequency << 20;
        while ((UInt64)_state >= maximum)
        {
            _words.Add(_state & 0xFFFF);
            _state >>= 16;
        }

        _state = (_state / frequency) << JxlAnsHistogram.LogTotal
            | (_state % frequency)
            | (UInt32)(symbol * _frequency);
    }

    /// <summary>把终止状态与归一化字写入码流</summary>
    /// <param name="writer">位写入器</param>
    public void Write(JxlBitWriter writer)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        writer.WriteBits(_state, 32);
        for (var i = _words.Count - 1; i >= 0; i--) writer.WriteBits(_words[i], 16);
    }
}

/// <summary>JPEG XL rANS 解码器（平铺直方图）</summary>
/// <remarks>
/// 与 <see cref="JxlAnsEncoder"/> 互逆，语义对齐 libjxl <c>ANSSymbolReader</c>：
/// 先读 32 位初始状态，每步取低 12 位定位符号与槽内偏移，状态低于 2^16 时补读 16 位；
/// 全部符号解完后状态应为 <see cref="Signature"/>。
/// </remarks>
internal sealed class JxlAnsDecoder
{
    /// <summary>终止状态常量的高 16 位，用于校验 ANS 码流是否完整</summary>
    public const UInt32 Signature = 0x13u << 16;

    private readonly Int32 _logAlphaSize;
    private readonly Int32 _entrySize;
    private readonly JxlBitReader _reader;
    private UInt32 _state;

    /// <summary>从码流构造解码器</summary>
    /// <param name="reader">位读取器，位于 ANS 负载起点</param>
    /// <param name="alphabetSize">字母表大小，需为 2 的幂</param>
    public JxlAnsDecoder(JxlBitReader reader, Int32 alphabetSize)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        if (alphabetSize is < 1 or > JxlAnsHistogram.MaxAlphabet || (alphabetSize & (alphabetSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(alphabetSize), "字母表大小必须是 2 的幂。");

        _logAlphaSize = JxlMath.FloorLog2((UInt32)alphabetSize);
        _entrySize = JxlAnsHistogram.Total >> _logAlphaSize;
        _state = reader.ReadBits(32);
    }

    /// <summary>当前状态，全部符号解完后应等于 <see cref="Signature"/></summary>
    public UInt32 State => _state;

    /// <summary>解码一个符号</summary>
    /// <returns>token</returns>
    public Int32 Decode()
    {
        var slot = (Int32)(_state & (JxlAnsHistogram.Total - 1));
        var symbol = slot >> (JxlAnsHistogram.LogTotal - _logAlphaSize);
        var offset = slot - (symbol * _entrySize);
        _state = (UInt32)((_entrySize * (_state >> JxlAnsHistogram.LogTotal)) + offset);
        if (_state < 1u << 16) _state = (_state << 16) | _reader.ReadBits(16);

        return symbol;
    }
}
