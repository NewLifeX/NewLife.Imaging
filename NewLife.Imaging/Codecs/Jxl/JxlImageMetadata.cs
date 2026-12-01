namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 图像元数据（基础信息部分）</summary>
/// <remarks>
/// 读取范围与 libjxl 的 <c>nonserialized_only_parse_basic_info</c> 一致：尺寸头、朝向、
/// 预览/动画/固有尺寸标志、位深、16 位缓冲标志与附加通道数量；色彩编码与色调映射等后续字段不解析。
/// 字段顺序与取值范围对齐 libjxl <c>ImageMetadata::VisitFields</c>，
/// 其中 <c>U32</c> 表示「2 位选择子 + 对应位数的值」的分段编码。
/// </remarks>
internal sealed class JxlImageMetadata
{
    /// <summary>图像宽度</summary>
    public Int32 Width { get; set; }

    /// <summary>图像高度</summary>
    public Int32 Height { get; set; }

    /// <summary>每个样本的位深</summary>
    public Int32 BitsPerSample { get; set; } = 8;

    /// <summary>浮点样本的阶码位数</summary>
    public Int32 ExponentBitsPerSample { get; set; }

    /// <summary>样本是否为浮点</summary>
    public Boolean FloatingPoint { get; set; }

    /// <summary>16 位模块化缓冲是否足够</summary>
    public Boolean Modular16BitSufficient { get; set; } = true;

    /// <summary>EXIF 朝向，1 表示不旋转</summary>
    public Int32 Orientation { get; set; } = 1;

    /// <summary>是否带预览</summary>
    public Boolean HavePreview { get; set; }

    /// <summary>是否带动画</summary>
    public Boolean HaveAnimation { get; set; }

    /// <summary>是否带固有尺寸</summary>
    public Boolean HaveIntrinsicSize { get; set; }

    /// <summary>附加通道数量</summary>
    public Int32 NumExtraChannels { get; set; }

    /// <summary>附加通道信息，仅支持 Alpha</summary>
    public List<JxlExtraChannelInfo> ExtraChannels { get; } = [];

    /// <summary>元数据是否整体采用默认值（此时后续色彩编码等字段也全默认）</summary>
    public Boolean AllDefault { get; set; }

    /// <summary>像素是否以 XYB 绝对色彩空间编码</summary>
    public Boolean XybEncoded { get; set; } = true;

    /// <summary>色彩编码</summary>
    public JxlColorEncoding ColorEncoding { get; set; } = new();

    /// <summary>读取裸码流或容器内的基础信息</summary>
    /// <param name="data">JPEG XL 数据</param>
    /// <param name="metadata">解析结果</param>
    /// <returns>解析成功返回 true</returns>
    public static Boolean TryRead(ReadOnlySpan<Byte> data, out JxlImageMetadata metadata)
    {
        metadata = null;
        if (!JxlSizeHeader.CanDecode(data)) return false;

        var bytes = data.ToArray();
        var offset = bytes[0] == JxlSizeHeader.Marker0 ? 0 : 12;
        var reader = new JxlBitReader(bytes, (offset + 2) * 8);

        if (!JxlSizeHeader.TryRead(reader, out var width, out var height)) return false;

        var result = new JxlImageMetadata { Width = width, Height = height };
        if (!TryReadFields(reader, result)) return false;

        // 截断的码流会让越界读取按 0 补齐，位置越过总位数即判定不可解析
        if (reader.Position > bytes.Length * 8) return false;

        metadata = result;

        return true;
    }

    /// <summary>从位读取器的当前位置读取基础字段（尺寸头之后）</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="metadata">解析结果</param>
    /// <returns>解析成功返回 true</returns>
    public static Boolean TryRead(JxlBitReader reader, JxlImageMetadata metadata)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));
        if (metadata == null) throw new ArgumentNullException(nameof(metadata));

        return TryReadFields(reader, metadata);
    }

    /// <summary>写入尺寸头之后的基础字段（不含 0xFF 0x0A 与尺寸头）</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="metadata">元数据</param>
    public static void Write(JxlBitWriter writer, JxlImageMetadata metadata)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (metadata == null) throw new ArgumentNullException(nameof(metadata));

        var extraFields = metadata.Orientation != 1 || metadata.HavePreview || metadata.HaveAnimation || metadata.HaveIntrinsicSize;

        // 只有基础信息时才走 all_default 折叠：色彩编码等字段未解析，不能声明整体默认
        writer.WriteBit(false);
        writer.WriteBit(extraFields);
        if (extraFields)
        {
            writer.WriteBits((UInt32)(metadata.Orientation - 1), 3);
            writer.WriteBit(metadata.HaveIntrinsicSize);
            if (metadata.HaveIntrinsicSize) JxlSizeHeader.Write(writer, metadata.Width, metadata.Height);
            writer.WriteBit(metadata.HavePreview);
            if (metadata.HavePreview) WritePreview(writer, metadata.Width, metadata.Height);
            writer.WriteBit(metadata.HaveAnimation);
            if (metadata.HaveAnimation) throw new NotSupportedException("JPEG XL animation headers are not supported.");
        }

        WriteBitDepth(writer, metadata.FloatingPoint, metadata.BitsPerSample, metadata.ExponentBitsPerSample);
        writer.WriteBit(metadata.Modular16BitSufficient);
        WriteNumExtraChannels(writer, metadata.ExtraChannels.Count);
        foreach (var extra in metadata.ExtraChannels) JxlExtraChannelInfo.Write(writer, extra);

        writer.WriteBit(metadata.XybEncoded);
        JxlColorEncoding.Write(writer, metadata.ColorEncoding);
        if (extraFields) throw new NotSupportedException("JPEG XL tone mapping is not supported.");

        // 扩展段采用 U64 编码，0 值固定 2 位
        writer.WriteBits(0, 2);
    }

    private static Boolean TryReadFields(JxlBitReader reader, JxlImageMetadata metadata)
    {
        var allDefault = reader.ReadBit();
        metadata.AllDefault = allDefault;
        if (allDefault) return true;

        var extraFields = reader.ReadBit();
        if (extraFields)
        {
            metadata.Orientation = (Int32)reader.ReadBits(3) + 1;
            metadata.HaveIntrinsicSize = reader.ReadBit();
            if (metadata.HaveIntrinsicSize && !JxlSizeHeader.TryRead(reader, out _, out _)) return false;

            metadata.HavePreview = reader.ReadBit();
            if (metadata.HavePreview && !TryReadPreview(reader)) return false;

            metadata.HaveAnimation = reader.ReadBit();
            if (metadata.HaveAnimation) return false;
        }

        if (!TryReadBitDepth(reader, metadata)) return false;
        metadata.Modular16BitSufficient = reader.ReadBit();
        metadata.NumExtraChannels = ReadNumExtraChannels(reader);
        for (var i = 0; i < metadata.NumExtraChannels; i++)
        {
            if (!JxlExtraChannelInfo.TryRead(reader, out var extra)) return false;
            metadata.ExtraChannels.Add(extra);
        }

        metadata.XybEncoded = reader.ReadBit();
        if (!JxlColorEncoding.TryRead(reader, out var color)) return false;
        metadata.ColorEncoding = color;

        // 带额外字段时会跟一段色调映射，这里不解析
        if (extraFields) return false;

        // 扩展段：非 0 掩码表示有本实现不认识的字段，按长度跳过
        JxlFields.ReadExtensions(reader);

        return true;
    }

    private static Boolean TryReadBitDepth(JxlBitReader reader, JxlImageMetadata metadata)
    {
        metadata.FloatingPoint = reader.ReadBit();
        if (!metadata.FloatingPoint)
        {
            metadata.BitsPerSample = (Int32)reader.ReadBits(2) switch
            {
                0 => 8,
                1 => 10,
                2 => 12,
                _ => (Int32)reader.ReadBits(6) + 1,
            };
            metadata.ExponentBitsPerSample = 0;

            return metadata.BitsPerSample <= 31;
        }

        metadata.BitsPerSample = (Int32)reader.ReadBits(2) switch
        {
            0 => 32,
            1 => 16,
            2 => 24,
            _ => (Int32)reader.ReadBits(6) + 1,
        };
        metadata.ExponentBitsPerSample = (Int32)reader.ReadBits(4) + 1;

        return metadata.ExponentBitsPerSample is >= 2 and <= 8;
    }

    /// <summary>写入位深字段（主图像与附加通道共用）</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="floatingPoint">是否浮点</param>
    /// <param name="bitsPerSample">位深</param>
    /// <param name="exponentBits">浮点阶码位数</param>
    internal static void WriteBitDepth(JxlBitWriter writer, Boolean floatingPoint, Int32 bitsPerSample, Int32 exponentBits)
    {
        writer.WriteBit(floatingPoint);
        if (!floatingPoint)
        {
            switch (bitsPerSample)
            {
                case 8: writer.WriteBits(0, 2); break;
                case 10: writer.WriteBits(1, 2); break;
                case 12: writer.WriteBits(2, 2); break;
                default:
                    if (bitsPerSample is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(bitsPerSample));
                    writer.WriteBits(3, 2);
                    writer.WriteBits((UInt32)(bitsPerSample - 1), 6);
                    break;
            }

            return;
        }

        switch (bitsPerSample)
        {
            case 32: writer.WriteBits(0, 2); break;
            case 16: writer.WriteBits(1, 2); break;
            case 24: writer.WriteBits(2, 2); break;
            default:
                if (bitsPerSample is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(bitsPerSample));
                writer.WriteBits(3, 2);
                writer.WriteBits((UInt32)(bitsPerSample - 1), 6);
                break;
        }

        writer.WriteBits((UInt32)(exponentBits - 1), 4);
    }

    private static Int32 ReadNumExtraChannels(JxlBitReader reader) => (Int32)reader.ReadBits(2) switch
    {
        0 => 0,
        1 => 1,
        2 => (Int32)reader.ReadBits(4) + 2,
        _ => (Int32)reader.ReadBits(12) + 1,
    };

    private static void WriteNumExtraChannels(JxlBitWriter writer, Int32 count)
    {
        switch (count)
        {
            case 0: writer.WriteBits(0, 2); break;
            case 1: writer.WriteBits(1, 2); break;
            default:
                if (count is >= 2 and < 18)
                {
                    writer.WriteBits(2, 2);
                    writer.WriteBits((UInt32)(count - 2), 4);
                }
                else
                {
                    writer.WriteBits(3, 2);
                    writer.WriteBits((UInt32)(count - 1), 12);
                }
                break;
        }
    }

    private static Boolean TryReadPreview(JxlBitReader reader)
    {
        var div8 = reader.ReadBit();
        ReadPreviewDimension(reader);

        var ratio = (Int32)reader.ReadBits(3);
        if (ratio == 0) ReadPreviewDimension(reader);

        return true;
    }

    /// <summary>预览尺寸：16/32/5 位 + 1/9 位 + 33 的四选一分段编码</summary>
    private static Int32 ReadPreviewDimension(JxlBitReader reader) => (Int32)reader.ReadBits(2) switch
    {
        0 => 16,
        1 => 32,
        2 => (Int32)reader.ReadBits(5) + 1,
        _ => (Int32)reader.ReadBits(9) + 33,
    };

    private static void WritePreview(JxlBitWriter writer, Int32 width, Int32 height) =>
        throw new NotSupportedException("JPEG XL preview headers are not supported.");
}

/// <summary>JPEG XL 额外通道信息</summary>
/// <remarks>
/// 字段顺序对齐 libjxl <c>ExtraChannelInfo::VisitFields</c>：整段默认标志、类型、位深、
/// 尺寸位移、名称，Alpha 类型再跟一个「是否预乘」标志。本实现只写出 Alpha 通道。
/// </remarks>
internal sealed class JxlExtraChannelInfo
{
    /// <summary>通道类型，0 为 Alpha</summary>
    public Int32 Type;

    /// <summary>样本是否为浮点</summary>
    public Boolean FloatingPoint;

    /// <summary>位深</summary>
    public Int32 BitsPerSample = 8;

    /// <summary>浮点阶码位数</summary>
    public Int32 ExponentBitsPerSample;

    /// <summary>尺寸位移，0 表示与主图像同尺寸</summary>
    public Int32 DimShift;

    /// <summary>通道名称</summary>
    public String Name = "";

    /// <summary>Alpha 是否预乘</summary>
    public Boolean AlphaAssociated;

    /// <summary>是否整段采用默认值</summary>
    public Boolean AllDefault = true;

    /// <summary>创建 8 位 Alpha 通道（整段默认）</summary>
    /// <returns>额外通道信息</returns>
    public static JxlExtraChannelInfo CreateAlpha() => new();

    /// <summary>创建指定位深的 Alpha 通道</summary>
    /// <param name="bits">位深</param>
    /// <returns>额外通道信息</returns>
    public static JxlExtraChannelInfo CreateAlpha(Int32 bits) => new() { BitsPerSample = bits, AllDefault = bits == 8 };

    /// <summary>写出额外通道信息</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="info">通道信息</param>
    public static void Write(JxlBitWriter writer, JxlExtraChannelInfo info)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (info == null) throw new ArgumentNullException(nameof(info));

        var allDefault = info.Type == 0 && !info.FloatingPoint && info.BitsPerSample == 8 && info.DimShift == 0
            && String.IsNullOrEmpty(info.Name) && !info.AlphaAssociated;
        writer.WriteBit(allDefault);
        if (allDefault) return;

        JxlColorEncoding.WriteEnum(writer, info.Type);
        JxlImageMetadata.WriteBitDepth(writer, info.FloatingPoint, info.BitsPerSample, info.ExponentBitsPerSample);

        switch (info.DimShift)
        {
            case 0: writer.WriteBits(0, 2); break;
            case 3: writer.WriteBits(1, 2); break;
            case 4: writer.WriteBits(2, 2); break;
            default:
                writer.WriteBits(3, 2);
                writer.WriteBits((UInt32)(info.DimShift - 1), 3);
                break;
        }

        WriteName(writer, info.Name);

        if (info.Type == 0) writer.WriteBit(info.AlphaAssociated);
    }

    /// <summary>读取额外通道信息</summary>
    /// <param name="reader">位读取器</param>
    /// <param name="info">解析结果</param>
    /// <returns>解析成功返回 true</returns>
    public static Boolean TryRead(JxlBitReader reader, out JxlExtraChannelInfo info)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        info = null;
        var allDefault = reader.ReadBit();
        var result = new JxlExtraChannelInfo { AllDefault = allDefault };
        if (allDefault)
        {
            info = result;

            return true;
        }

        result.Type = JxlColorEncoding.ReadEnum(reader);
        result.FloatingPoint = reader.ReadBit();
        if (!result.FloatingPoint)
        {
            result.BitsPerSample = (Int32)reader.ReadBits(2) switch
            {
                0 => 8,
                1 => 10,
                2 => 12,
                _ => (Int32)reader.ReadBits(6) + 1,
            };
        }
        else
        {
            result.BitsPerSample = (Int32)reader.ReadBits(2) switch
            {
                0 => 32,
                1 => 16,
                2 => 24,
                _ => (Int32)reader.ReadBits(6) + 1,
            };
            result.ExponentBitsPerSample = (Int32)reader.ReadBits(4) + 1;
        }

        result.DimShift = (Int32)reader.ReadBits(2) switch
        {
            0 => 0,
            1 => 3,
            2 => 4,
            _ => (Int32)reader.ReadBits(3) + 1,
        };

        result.Name = ReadName(reader);
        if (result.Type == 0) result.AlphaAssociated = reader.ReadBit();

        info = result;

        return result.Type == 0;
    }

    private static void WriteName(JxlBitWriter writer, String name)
    {
        name ??= "";
        var length = name.Length;
        if (length == 0)
        {
            writer.WriteBits(0, 2);
        }
        else if (length < 16)
        {
            writer.WriteBits(1, 2);
            writer.WriteBits((UInt32)length, 4);
        }
        else if (length < 48)
        {
            writer.WriteBits(2, 2);
            writer.WriteBits((UInt32)(length - 16), 5);
        }
        else
        {
            writer.WriteBits(3, 2);
            writer.WriteBits((UInt32)(length - 48), 10);
        }

        foreach (var ch in name) writer.WriteBits(ch, 8);
    }

    private static String ReadName(JxlBitReader reader)
    {
        var length = (Int32)reader.ReadBits(2) switch
        {
            0 => 0,
            1 => (Int32)reader.ReadBits(4),
            2 => (Int32)reader.ReadBits(5) + 16,
            _ => (Int32)reader.ReadBits(10) + 48,
        };
        if (length == 0) return "";

        var chars = new Char[length];
        for (var i = 0; i < length; i++) chars[i] = (Char)reader.ReadBits(8);

        return new String(chars);
    }
}
