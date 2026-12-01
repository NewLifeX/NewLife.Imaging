namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 混合整数编码配置</summary>
/// <remarks>
/// 小于 <c>1 &lt;&lt; SplitExponent</c> 的值直接作为 token；更大的值把「位数 + 高位尾数 + 低位尾数」
/// 折进 token，剩余低位作为附加位单独写入。规则与 libjxl <c>HybridUintConfig</c> 一致，
/// 例如 split_exponent=4、msb_in_token=2、lsb_in_token=0 时：
/// 0~15 → (token=N, 0 位)；16 → (16, 2 位 '00')；20 → (17, 2 位 '00')；32 → (20, 3 位 '000')；
/// 65535 → (63, 13 位全 1)。
/// </remarks>
internal readonly struct JxlHybridUintConfig
{
    /// <summary>直接编码的上界指数，token 小于 <c>1 &lt;&lt; SplitExponent</c> 时等于原值</summary>
    public readonly Int32 SplitExponent;

    /// <summary>折进 token 的高位尾数位数</summary>
    public readonly Int32 MsbInToken;

    /// <summary>折进 token 的低位尾数位数</summary>
    public readonly Int32 LsbInToken;

    /// <summary>直接编码的上界</summary>
    public Int32 SplitToken => 1 << SplitExponent;

    /// <summary>构造配置</summary>
    /// <param name="splitExponent">直接编码的上界指数</param>
    /// <param name="msbInToken">高位尾数位数</param>
    /// <param name="lsbInToken">低位尾数位数</param>
    public JxlHybridUintConfig(Int32 splitExponent, Int32 msbInToken, Int32 lsbInToken)
    {
        if (splitExponent is < 0 or > 30) throw new ArgumentOutOfRangeException(nameof(splitExponent));
        if (msbInToken < 0 || lsbInToken < 0 || msbInToken + lsbInToken > splitExponent)
            throw new ArgumentOutOfRangeException(nameof(msbInToken));

        SplitExponent = splitExponent;
        MsbInToken = msbInToken;
        LsbInToken = lsbInToken;
    }

    /// <summary>把值拆成 token 与附加位</summary>
    /// <param name="value">待编码的值</param>
    /// <param name="token">写出的 token</param>
    /// <param name="extra">附加位数值</param>
    /// <param name="extraBits">附加位位数</param>
    public void Encode(UInt32 value, out Int32 token, out UInt32 extra, out Int32 extraBits)
    {
        var split = SplitToken;
        if (value < (UInt32)split)
        {
            token = (Int32)value;
            extra = 0;
            extraBits = 0;

            return;
        }

        var n = JxlMath.FloorLog2(value);
        var m = value - (1u << n);
        var lsb = LsbInToken;
        var msb = MsbInToken;
        token = split + ((n - SplitExponent) << (msb + lsb)) + ((Int32)(m >> (n - msb)) << lsb) + (Int32)(m & ((1u << lsb) - 1));
        extraBits = n - msb - lsb;
        extra = (value >> lsb) & ((1u << extraBits) - 1);
    }

    /// <summary>由 token 与附加位还原值</summary>
    /// <param name="token">token</param>
    /// <param name="extra">附加位数值</param>
    /// <returns>原始值</returns>
    public UInt32 Decode(Int32 token, UInt32 extra)
    {
        var split = SplitToken;
        if (token < split) return (UInt32)token;

        var lsb = LsbInToken;
        var msb = MsbInToken;
        var extraBits = SplitExponent - (msb + lsb) + ((token - split) >> (msb + lsb));
        var low = (UInt32)(token & ((1 << lsb) - 1));
        var high = (UInt32)(token >> lsb) & (UInt32)((1 << msb) - 1);

        return (((((1u << msb) | high) << extraBits) | (extra & ((1u << extraBits) - 1))) << lsb) | low;
    }

    /// <summary>按 libjxl 规则写入配置</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="logAlphaSize">字母表大小（ANS 别名表）的以 2 为底对数</param>
    public void Write(JxlBitWriter writer, Int32 logAlphaSize)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        writer.WriteBits((UInt32)SplitExponent, CeilLog2(logAlphaSize + 1));
        if (SplitExponent == logAlphaSize) return;

        writer.WriteBits((UInt32)MsbInToken, CeilLog2(SplitExponent + 1));
        writer.WriteBits((UInt32)LsbInToken, CeilLog2(SplitExponent - MsbInToken + 1));
    }

    /// <summary>按 libjxl 规则读取配置</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="logAlphaSize">字母表大小的以 2 为底对数</param>
    /// <returns>读取到的配置</returns>
    public static JxlHybridUintConfig Read(JxlBitReader reader, Int32 logAlphaSize)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        var split = (Int32)reader.ReadBits(CeilLog2(logAlphaSize + 1));
        var msb = 0;
        var lsb = 0;
        if (split != logAlphaSize)
        {
            msb = (Int32)reader.ReadBits(CeilLog2(split + 1));
            if (msb > split) throw new InvalidDataException("HybridUintConfig msb_in_token is out of range.");
            lsb = (Int32)reader.ReadBits(CeilLog2(split - msb + 1));
        }

        if (msb + lsb > split) throw new InvalidDataException("HybridUintConfig lsb_in_token is out of range.");

        return new JxlHybridUintConfig(split, msb, lsb);
    }

    private static Int32 CeilLog2(Int32 value) => JxlMath.CeilLog2(value);
}
