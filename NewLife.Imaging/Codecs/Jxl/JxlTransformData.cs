namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 变换数据段（上采样权重）</summary>
/// <remarks>
/// 位于图像元数据之后、帧头之前。全默认时只占 1 位；否则先写 opsin 逆矩阵（仅 XYB），
/// 再写 3 位自定义权重掩码与相应权重。自定义权重只服务 VarDCT，暂不支持。
/// </remarks>
internal static class JxlTransformData
{
    /// <summary>读取变换数据段</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="xybEncoded">是否 XYB 编码</param>
    public static void Read(JxlBitReader reader, Boolean xybEncoded)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        if (reader.ReadBit()) return;

        if (xybEncoded) throw new NotSupportedException("JPEG XL XYB opsin 逆矩阵尚未支持。");

        var mask = (Int32)reader.ReadBits(3);
        if (mask != 0) throw new NotSupportedException("JPEG XL 自定义上采样权重尚未支持。");
    }

    /// <summary>写全默认的变换数据段</summary>
    /// <param name="writer">位写入器</param>
    public static void Write(JxlBitWriter writer)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        writer.WriteBit(true);
    }
}
