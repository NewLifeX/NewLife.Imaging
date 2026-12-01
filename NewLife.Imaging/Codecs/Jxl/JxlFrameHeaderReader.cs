namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 帧头解析结果</summary>
internal sealed class JxlFrameHeaderInfo
{
    /// <summary>组边长，等于 128 &lt;&lt; group_size_shift</summary>
    public Int32 GroupDim;

    /// <summary>帧编码方式，true 表示模块化</summary>
    public Boolean Modular;

    /// <summary>Pass 数量</summary>
    public Int32 NumPasses;

    /// <summary>是否为末帧</summary>
    public Boolean IsLast;

    /// <summary>是否使用 YCbCr 变换</summary>
    public Boolean UsesYcbcr;
}

/// <summary>JPEG XL 帧头读取</summary>
/// <remarks>
/// 字段顺序对齐 libjxl <c>FrameHeader::VisitFields</c>，只接受能完整还原的组合：
/// 常规帧、模块化、单 pass、无裁剪/无混合/无动画、无环路滤波、无扩展。
/// 其余组合（含 VarDCT 的 all_default 帧）抛 <see cref="NotSupportedException"/> 交给系统 libjxl。
/// </remarks>
internal static class JxlFrameHeaderReader
{
    /// <summary>读取帧头</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="metadata">图像元数据，决定 XYB、附加通道与动画字段</param>
    /// <returns>帧头信息</returns>
    public static JxlFrameHeaderInfo Read(JxlBitReader reader, JxlImageMetadata metadata)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        if (metadata == null) throw new ArgumentNullException(nameof(metadata));

        var info = new JxlFrameHeaderInfo();

        if (reader.ReadBit()) throw new NotSupportedException("JPEG XL 默认帧头（VarDCT）尚未支持。");

        if (JxlFields.ReadU32(reader, JxlFields.U32Option.Val(0), JxlFields.U32Option.Val(1), JxlFields.U32Option.Val(2), JxlFields.U32Option.Val(3)) != 0)
            throw new NotSupportedException("JPEG XL 只支持常规帧，暂不支持 LF 帧与参考帧。");

        info.Modular = reader.ReadBit();
        if (!info.Modular) throw new NotSupportedException("JPEG XL VarDCT 帧尚未支持。");

        if (JxlFields.ReadU64(reader) != 0) throw new NotSupportedException("JPEG XL 噪声/样条/补丁等帧特性尚未支持。");

        if (metadata.XybEncoded) throw new NotSupportedException("JPEG XL XYB 色彩空间尚未支持。");

        info.UsesYcbcr = reader.ReadBit();
        if (info.UsesYcbcr) throw new NotSupportedException("JPEG XL 模块化 YCbCr 变换尚未支持。");

        var upsampling = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(1), JxlFields.U32Option.Val(2), JxlFields.U32Option.Val(4), JxlFields.U32Option.Val(8));
        if (upsampling != 1) throw new NotSupportedException("JPEG XL 上采样尚未支持。");

        foreach (var extra in metadata.ExtraChannels)
        {
            var extraUpsampling = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(1), JxlFields.U32Option.Val(2), JxlFields.U32Option.Val(4), JxlFields.U32Option.Val(8));
            if ((extraUpsampling << extra.DimShift) != 1) throw new NotSupportedException("JPEG XL 附加通道上采样尚未支持。");
        }

        info.GroupDim = 128 << (Int32)reader.ReadBits(2);

        info.NumPasses = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(1), JxlFields.U32Option.Val(2), JxlFields.U32Option.Val(3), JxlFields.U32Option.BitsOffset(3, 4));
        if (info.NumPasses != 1) throw new NotSupportedException("JPEG XL 多 pass 帧尚未支持。");

        if (reader.ReadBit()) throw new NotSupportedException("JPEG XL 自定义帧尺寸与原点尚未支持。");

        ReadBlending(reader, metadata.ExtraChannels.Count);

        info.IsLast = reader.ReadBit();

        if (!info.IsLast)
        {
            var reference = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(0), JxlFields.U32Option.Val(1), JxlFields.U32Option.Val(2), JxlFields.U32Option.Val(3));
            if (reference != 0) throw new NotSupportedException("JPEG XL 参考帧尚未支持。");
        }

        var nameLength = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(0), JxlFields.U32Option.Val(1), JxlFields.U32Option.BitsOffset(4, 2), JxlFields.U32Option.BitsOffset(10, 18));
        for (var i = 0; i < nameLength; i++) reader.ReadBits(8);

        ReadLoopFilter(reader);

        JxlFields.ReadExtensions(reader);

        return info;
    }

    private static void ReadBlending(JxlBitReader reader, Int32 extraChannels)
    {
        var mode = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(0), JxlFields.U32Option.Val(1), JxlFields.U32Option.Val(2), JxlFields.U32Option.BitsOffset(2, 3));
        if (mode != 0) throw new NotSupportedException("JPEG XL 帧混合模式尚未支持。");

        for (var i = 0; i < extraChannels; i++)
        {
            var extraMode = JxlFields.ReadU32(reader, JxlFields.U32Option.Val(0), JxlFields.U32Option.Val(1), JxlFields.U32Option.Val(2), JxlFields.U32Option.BitsOffset(2, 3));
            if (extraMode != 0) throw new NotSupportedException("JPEG XL 附加通道混合模式尚未支持。");
        }
    }

    private static void ReadLoopFilter(JxlBitReader reader)
    {
        if (reader.ReadBit()) return;

        var gab = reader.ReadBit();
        if (gab && reader.ReadBit()) throw new NotSupportedException("JPEG XL 自定义 Gaborish 权重尚未支持。");

        var epf = (Int32)reader.ReadBits(2);
        if (epf != 0) throw new NotSupportedException("JPEG XL 环路滤波（EPF）尚未支持。");
    }
}
