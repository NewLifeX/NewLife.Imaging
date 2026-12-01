namespace NewLife.Imaging.Codecs.Heif;

/// <summary>HEIF 色彩信息，对应 colr 属性中的 nclx 类型</summary>
/// <remarks>取值遵循 H.273：colour_primaries、transfer_characteristics、matrix_coefficients 与 full_range_flag。</remarks>
internal struct HeifColorInfo
{
    /// <summary>色彩原色代码</summary>
    public Byte Primaries;

    /// <summary>传递特性代码</summary>
    public Byte Transfer;

    /// <summary>矩阵系数代码</summary>
    public Byte Matrix;

    /// <summary>是否全范围量化</summary>
    public Boolean FullRange;

    /// <summary>缺省色彩信息：BT.601 全范围，与本库编码器写出的 nclx 一致</summary>
    public static HeifColorInfo Default => new() { Primaries = 1, Transfer = 13, Matrix = 6, FullRange = true };

    /// <summary>解析 colr 属性负载</summary>
    /// <param name="payload">colr 属性负载，前 4 字节为类型</param>
    /// <param name="info">解析得到的色彩信息</param>
    /// <returns>是 nclx 且长度足够时返回 true</returns>
    public static Boolean TryParse(ReadOnlySpan<Byte> payload, out HeifColorInfo info)
    {
        info = Default;
        if (payload.Length < 11) return false;
        if (payload[0] != 'n' || payload[1] != 'c' || payload[2] != 'l' || payload[3] != 'x') return false;

        info.Primaries = (Byte)((payload[4] << 8) | payload[5]);
        info.Transfer = (Byte)((payload[6] << 8) | payload[7]);
        info.Matrix = (Byte)((payload[8] << 8) | payload[9]);
        info.FullRange = (payload[10] & 0x80) != 0;

        return true;
    }

    /// <summary>取出 colr 属性中的 ICC 配置</summary>
    /// <param name="payload">colr 属性负载</param>
    /// <returns>ICC 原始字节，非 ICC 类型时返回空</returns>
    public static Byte[] GetIccProfile(ReadOnlySpan<Byte> payload)
    {
        if (payload.Length < 5) return null;
        var type = (payload[0] << 24) | (payload[1] << 16) | (payload[2] << 8) | payload[3];
        if (type != 0x70726f66 && type != 0x72494343) return null;

        return payload.Slice(4).ToArray();
    }
}
