namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 尺寸头</summary>
/// <remarks>
/// 码流以 0xFF 0x0A 标记开头，随后是尺寸头：1 位 small 标志、高度、
/// 3 位宽高比（1~7 为 1:1、12:10、4:3、3:2、16:9、5:4、2:1，0 表示显式给出宽度）。
/// 高度与宽度各自按「先 2 位选择位宽、再读对应位数」的分段定长编码，
/// small 为真时用 5 位的 8 像素倍数表示，两个方向都不超过 256 且为 8 的倍数时才会选用。
/// 编解码规则与 libjxl <c>SizeHeader::VisitFields</c> 一致。
/// </remarks>
internal static class JxlSizeHeader
{
    /// <summary>码流标记的第一个字节</summary>
    public const Byte Marker0 = 0xFF;

    /// <summary>码流标记的第二个字节</summary>
    public const Byte Marker1 = 0x0A;

    private static readonly (UInt32 Num, UInt32 Den)[] _ratios =
    [
        (1, 1),
        (12, 10),
        (4, 3),
        (3, 2),
        (16, 9),
        (5, 4),
        (2, 1),
    ];

    /// <summary>检查数据是否为 JPEG XL 码流（裸码流或容器）</summary>
    /// <param name="data">待检测的数据</param>
    /// <returns>是 JPEG XL 数据时返回 true</returns>
    public static Boolean CanDecode(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 2) return false;
        if (data[0] == Marker0 && data[1] == Marker1) return true;

        // 容器以 12 字节的 JXL 签名盒开头，签名盒后紧跟裸码流
        return data.Length >= 14 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 12
            && data[4] == (Byte)'J' && data[5] == (Byte)'X' && data[6] == (Byte)'L' && data[7] == 0x20
            && data[12] == Marker0 && data[13] == Marker1;
    }

    /// <summary>从码流读取宽高</summary>
    /// <param name="reader">位读取器，位于码流标记之后</param>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <returns>是否读取成功</returns>
    public static Boolean TryRead(JxlBitReader reader, out Int32 width, out Int32 height)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        width = 0;
        height = 0;

        var small = reader.ReadBit();
        var ysize = small ? (ReadValue(reader, 5) + 1) * 8 : ReadSized(reader);
        if (ysize <= 0) return false;

        var ratio = (Int32)reader.ReadBits(3);
        var xsize = ratio != 0 ? (Int32)((UInt64)ysize * _ratios[ratio - 1].Num / _ratios[ratio - 1].Den) : 0;
        if (ratio == 0) xsize = small ? (ReadValue(reader, 5) + 1) * 8 : ReadSized(reader);

        if (xsize <= 0 || ysize <= 0) return false;

        width = xsize;
        height = ysize;

        return true;
    }

    /// <summary>把宽高写入码流（不含 0xFF 0x0A 标记）</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    public static void Write(JxlBitWriter writer, Int32 width, Int32 height)
    {
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

        var ratio = FindRatio(width, height);
        var small = height <= 256 && (height % 8) == 0 && (ratio != 0 || (width <= 256 && (width % 8) == 0));

        writer.WriteBit(small);
        if (small) writer.WriteBits((UInt32)((height / 8) - 1), 5);
        else WriteSized(writer, height);

        writer.WriteBits((UInt32)ratio, 3);

        if (ratio != 0) return;

        if (small) writer.WriteBits((UInt32)((width / 8) - 1), 5);
        else WriteSized(writer, width);
    }

    /// <summary>找出宽高匹配的固定宽高比，找不到返回 0</summary>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <returns>宽高比编号 1~7，需要显式宽度时返回 0</returns>
    private static Int32 FindRatio(Int32 width, Int32 height)
    {
        for (var i = 0; i < _ratios.Length; i++)
        {
            if ((UInt64)height * _ratios[i].Num / _ratios[i].Den == (UInt32)width) return i + 1;
        }

        return 0;
    }

    /// <summary>按 2 位位宽选择 + 定长值读取一个尺寸</summary>
    /// <param name="reader">位读取器</param>
    /// <returns>尺寸，0 表示码流不可解析</returns>
    private static Int32 ReadSized(JxlBitReader reader)
    {
        var value = reader.ReadBits(2) switch
        {
            0 => ReadValue(reader, 9),
            1 => ReadValue(reader, 13),
            2 => ReadValue(reader, 18),
            _ => ReadValue(reader, 30),
        };

        return value + 1;
    }

    /// <summary>按 2 位位宽选择 + 定长值写入一个尺寸</summary>
    /// <param name="writer">位写入器</param>
    /// <param name="value">尺寸</param>
    private static void WriteSized(JxlBitWriter writer, Int32 value)
    {
        var offset = (UInt32)value - 1;
        if (offset < 1u << 9)
        {
            writer.WriteBits(0, 2);
            writer.WriteBits(offset, 9);
        }
        else if (offset < 1u << 13)
        {
            writer.WriteBits(1, 2);
            writer.WriteBits(offset, 13);
        }
        else if (offset < 1u << 18)
        {
            writer.WriteBits(2, 2);
            writer.WriteBits(offset, 18);
        }
        else
        {
            writer.WriteBits(3, 2);
            writer.WriteBits(offset, 30);
        }
    }

    private static Int32 ReadValue(JxlBitReader reader, Int32 count)
    {
        var value = reader.ReadBits(count);

        return value > Int32.MaxValue ? 0 : (Int32)value;
    }
}
