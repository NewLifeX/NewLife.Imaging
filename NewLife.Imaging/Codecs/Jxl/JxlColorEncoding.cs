namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 色彩编码（字段化形式）</summary>
/// <remarks>
/// 字段顺序对齐 libjxl <c>ColorEncoding::VisitFields</c>：整段默认标志、ICC 标志、色彩空间、
/// 白点、原色、传递函数与渲染意图。枚举一律用 libjxl <c>Visitor::Enum</c> 的四选一编码：
/// 00→0、01→1、10+4 位→2..17、11+6 位→18..81。
/// 枚举取值沿用公开 C API（RGB=0/GRAY=1/XYB=2、D65=1/CUSTOM=2、SRGB 原色=1、sRGB 传递=13 等）。
/// </remarks>
internal sealed class JxlColorEncoding
{
    /// <summary>色彩空间：0 RGB、1 灰度、2 XYB、3 CMYK</summary>
    public Int32 ColorSpace { get; set; }

    /// <summary>白点类型，1 为 D65</summary>
    public Int32 WhitePoint { get; set; } = 1;

    /// <summary>原色类型，1 为 sRGB</summary>
    public Int32 Primaries { get; set; } = 1;

    /// <summary>传递函数，13 为 sRGB</summary>
    public Int32 TransferFunction { get; set; } = 13;

    /// <summary>是否使用自定义 gamma 而非传递函数表</summary>
    public Boolean HaveGamma { get; set; }

    /// <summary>自定义 gamma，放大 1e7 后的整数</summary>
    public UInt32 Gamma { get; set; }

    /// <summary>渲染意图，1 为相对色度</summary>
    public Int32 RenderingIntent { get; set; } = 1;

    /// <summary>是否整段采用默认值（等价于 sRGB）</summary>
    public Boolean AllDefault { get; set; } = true;

    /// <summary>是否把 ICC 写进码流（此时不写字段）</summary>
    public Boolean WantIcc { get; set; }

    /// <summary>读取色彩编码</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>读取成功返回 true</returns>
    public static Boolean TryRead(JxlBitReader reader, out JxlColorEncoding encoding)
    {
        encoding = new JxlColorEncoding();
        encoding.AllDefault = reader.ReadBit();
        if (encoding.AllDefault) return true;

        encoding.WantIcc = reader.ReadBit();
        encoding.ColorSpace = ReadEnum(reader);
        if (encoding.WantIcc) return true;

        // 只有 XYB 有隐式白点
        if (encoding.ColorSpace != 2) encoding.WhitePoint = ReadEnum(reader);
        if (encoding.WhitePoint == 2) return false;

        // 只有 RGB/CMYK 有原色
        if (encoding.ColorSpace is 0 or 3)
        {
            encoding.Primaries = ReadEnum(reader);
            if (encoding.Primaries == 2) return false;
        }

        // 非 XYB 时传递函数不是隐式的
        if (encoding.ColorSpace != 2)
        {
            encoding.HaveGamma = reader.ReadBit();
            if (encoding.HaveGamma) encoding.Gamma = reader.ReadBits(24);
            else encoding.TransferFunction = ReadEnum(reader);
        }

        encoding.RenderingIntent = ReadEnum(reader);

        return true;
    }

    /// <summary>写出色彩编码</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="encoding">色彩编码</param>
    public static void Write(JxlBitWriter writer, JxlColorEncoding encoding)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (encoding == null) throw new ArgumentNullException(nameof(encoding));

        writer.WriteBit(encoding.AllDefault);
        if (encoding.AllDefault) return;

        writer.WriteBit(encoding.WantIcc);
        WriteEnum(writer, encoding.ColorSpace);
        if (encoding.WantIcc) return;

        if (encoding.ColorSpace != 2) WriteEnum(writer, encoding.WhitePoint);
        if (encoding.WhitePoint == 2) throw new NotSupportedException("JPEG XL custom white point is not supported.");

        if (encoding.ColorSpace is 0 or 3)
        {
            WriteEnum(writer, encoding.Primaries);
            if (encoding.Primaries == 2) throw new NotSupportedException("JPEG XL custom primaries are not supported.");
        }

        if (encoding.ColorSpace != 2)
        {
            writer.WriteBit(encoding.HaveGamma);
            if (encoding.HaveGamma) writer.WriteBits(encoding.Gamma, 24);
            else WriteEnum(writer, encoding.TransferFunction);
        }

        WriteEnum(writer, encoding.RenderingIntent);
    }

    /// <summary>按 libjxl Enum 规则读取枚举</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>枚举值</returns>
    public static Int32 ReadEnum(JxlBitReader reader) => (Int32)reader.ReadBits(2) switch
    {
        0 => 0,
        1 => 1,
        2 => (Int32)reader.ReadBits(4) + 2,
        _ => (Int32)reader.ReadBits(6) + 18,
    };

    /// <summary>按 libjxl Enum 规则写入枚举</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="value">枚举值</param>
    public static void WriteEnum(JxlBitWriter writer, Int32 value)
    {
        if (value == 0)
        {
            writer.WriteBits(0, 2);
        }
        else if (value == 1)
        {
            writer.WriteBits(1, 2);
        }
        else if (value < 18)
        {
            writer.WriteBits(2, 2);
            writer.WriteBits((UInt32)(value - 2), 4);
        }
        else if (value < 82)
        {
            writer.WriteBits(3, 2);
            writer.WriteBits((UInt32)(value - 18), 6);
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
    }
}
