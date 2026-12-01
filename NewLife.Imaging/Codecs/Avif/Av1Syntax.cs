namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 位读取器（高位在前）</summary>
/// <remarks>AV1 的 OBU 语法按高位在前的顺序读位，与 JPEG XL 相反，因此单独实现。</remarks>
internal sealed class Av1BitReader
{
    private readonly Byte[] _data;
    private Int32 _bit;

    /// <summary>以字节偏移创建读取器</summary>
    /// <param name="data">数据</param>
    /// <param name="offset">起始字节偏移</param>
    /// <param name="length">可用长度，-1 表示到末尾</param>
    public Av1BitReader(Byte[] data, Int32 offset = 0, Int32 length = -1)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (offset < 0 || offset > data.Length) throw new ArgumentOutOfRangeException(nameof(offset));

        _data = data;
        _bit = offset * 8;
        End = length < 0 || offset + length > data.Length ? data.Length * 8 : (offset + length) * 8;
    }

    /// <summary>可用位上限</summary>
    public Int32 End { get; }

    /// <summary>当前已读位数</summary>
    public Int32 Position => _bit;

    /// <summary>是否越界</summary>
    public Boolean IsOverrun => _bit > End;

    /// <summary>读取指定位数，最多 32 位</summary>
    /// <param name="count">位数</param>
    /// <returns>读到的值，越界部分按 0 补齐</returns>
    public UInt32 ReadBits(Int32 count)
    {
        if (count is < 0 or > 32) throw new ArgumentOutOfRangeException(nameof(count));

        var value = 0u;
        for (var i = 0; i < count; i++)
        {
            value <<= 1;
            var index = _bit + i;
            if (index < End && index < _data.Length * 8) value |= (UInt32)((_data[index >> 3] >> (7 - (index & 7))) & 1);
        }

        _bit += count;

        return value;
    }

    /// <summary>读取一个布尔位</summary>
    /// <returns>位为 1 时返回 true</returns>
    public Boolean ReadBit() => ReadBits(1) != 0;

    /// <summary>按 AV1 的 uvlc 读取无符号变长整数</summary>
    /// <returns>读到的值</returns>
    public UInt32 ReadUvlc()
    {
        var leading = 0;
        while (!ReadBit())
        {
            leading++;
            if (leading > 32) throw new InvalidDataException("AV1 uvlc 码字过长。");
        }
        if (leading == 0) return 0;

        return (UInt32)((1u << leading) - 1 + ReadBits(leading));
    }

    /// <summary>读取 leb128 变长长度</summary>
    /// <param name="data">数据</param>
    /// <param name="position">当前字节位置，读后前进</param>
    /// <returns>长度值</returns>
    public static Int32 ReadLeb128(Byte[] data, ref Int32 position)
    {
        var value = 0;
        var shift = 0;
        while (true)
        {
            if (position >= data.Length) throw new InvalidDataException("AV1 leb128 长度越界。");

            var b = data[position++];
            value |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;

            shift += 7;
            if (shift > 28) throw new InvalidDataException("AV1 leb128 长度过长。");
        }

        return value;
    }
}

/// <summary>AV1 OBU 类型</summary>
internal enum Av1ObuType
{
    /// <summary>保留</summary>
    Reserved = 0,

    /// <summary>序列头</summary>
    SequenceHeader = 1,

    /// <summary>时序分隔</summary>
    TemporalDelimiter = 2,

    /// <summary>帧头</summary>
    FrameHeader = 3,

    /// <summary>Tile 组</summary>
    TileGroup = 4,

    /// <summary>元数据</summary>
    Metadata = 5,

    /// <summary>完整帧</summary>
    Frame = 6,
}

/// <summary>AV1 OBU</summary>
internal readonly struct Av1Obu
{
    /// <summary>OBU 类型</summary>
    public Av1ObuType Type { get; init; }

    /// <summary>载荷在数据中的起始字节</summary>
    public Int32 Offset { get; init; }

    /// <summary>载荷长度</summary>
    public Int32 Length { get; init; }
}

/// <summary>AV1 序列头</summary>
internal sealed class Av1SequenceHeader
{
    /// <summary>序列档次</summary>
    public Int32 SeqProfile;

    /// <summary>位深，8/10/12</summary>
    public Int32 BitDepth;

    /// <summary>是否单色</summary>
    public Boolean Monochrome;

    /// <summary>水平色度子采样，1 表示有子采样</summary>
    public Int32 SubsamplingX;

    /// <summary>垂直色度子采样，1 表示有子采样</summary>
    public Int32 SubsamplingY;

    /// <summary>是否全范围</summary>
    public Boolean ColorRange;

    /// <summary>色彩原色，-1 表示未声明</summary>
    public Int32 ColorPrimaries = -1;

    /// <summary>传递特性，-1 表示未声明</summary>
    public Int32 TransferCharacteristics = -1;

    /// <summary>矩阵系数，-1 表示未声明</summary>
    public Int32 MatrixCoefficients = -1;

    /// <summary>最大帧宽</summary>
    public Int32 MaxFrameWidth;

    /// <summary>最大帧高</summary>
    public Int32 MaxFrameHeight;

    /// <summary>是否 128×128 超块</summary>
    public Boolean Use128SuperBlock;

    /// <summary>是否启用 CDEF</summary>
    public Boolean EnableCdef;

    /// <summary>是否启用环路恢复</summary>
    public Boolean EnableRestoration;

    /// <summary>是否启用超分辨率</summary>
    public Boolean EnableSuperRes;

    /// <summary>解析序列头 OBU 载荷</summary>
    /// <param name="data">数据</param>
    /// <param name="offset">载荷起始字节</param>
    /// <param name="length">载荷长度</param>
    /// <returns>序列头</returns>
    public static Av1SequenceHeader Parse(Byte[] data, Int32 offset, Int32 length)
    {
        var reader = new Av1BitReader(data, offset, length);
        var header = new Av1SequenceHeader { SeqProfile = (Int32)reader.ReadBits(3) };

        reader.ReadBit();       // still_picture
        var reduced = reader.ReadBit();
        if (reduced)
        {
            reader.ReadBits(5);     // seq_level_idx[0]
        }
        else
        {
            if (reader.ReadBit())
            {
                reader.ReadBits(32);
                reader.ReadBits(32);
                if (reader.ReadBit()) reader.ReadUvlc();
            }

            var decoderModelInfo = reader.ReadBit();
            if (decoderModelInfo)
            {
                reader.ReadBits(5);
                reader.ReadBits(32);
                reader.ReadBits(5);
                reader.ReadBits(5);
            }

            var initialDisplayDelay = reader.ReadBit();
            var operatingPoints = (Int32)reader.ReadBits(5) + 1;
            for (var i = 0; i < operatingPoints; i++)
            {
                reader.ReadBits(12);
                var level = (Int32)reader.ReadBits(5);
                if (level > 7) reader.ReadBit();

                if (decoderModelInfo && reader.ReadBit())
                {
                    for (var j = 0; j < 8; j++) reader.ReadBit();
                }

                if (initialDisplayDelay && reader.ReadBit()) reader.ReadBits(4);
            }
        }

        var widthBits = (Int32)reader.ReadBits(4) + 1;
        var heightBits = (Int32)reader.ReadBits(4) + 1;
        header.MaxFrameWidth = (Int32)reader.ReadBits(widthBits) + 1;
        header.MaxFrameHeight = (Int32)reader.ReadBits(heightBits) + 1;

        if (!reduced && reader.ReadBit())
        {
            reader.ReadBits(4);
            reader.ReadBits(3);
        }

        header.Use128SuperBlock = reader.ReadBit();
        reader.ReadBit();       // enable_filter_intra
        reader.ReadBit();       // enable_intra_edge_filter

        if (!reduced)
        {
            reader.ReadBits(4);     // interintra / masked_compound / warped_motion / dual_filter
            var orderHint = reader.ReadBit();
            if (orderHint)
            {
                reader.ReadBit();
                reader.ReadBit();
            }

            if (!reader.ReadBit())
            {
                if (reader.ReadBit() && reader.ReadBit()) { }

                // seq_force_screen_content_tools > 0 时才写整数运动矢量开关
                reader.ReadBit();
            }

            if (orderHint) reader.ReadBits(3);
        }

        header.EnableSuperRes = reader.ReadBit();
        header.EnableCdef = reader.ReadBit();
        header.EnableRestoration = reader.ReadBit();

        ReadColorConfig(reader, header);

        reader.ReadBit();       // film_grain_params_present

        if (reader.IsOverrun) throw new InvalidDataException("AV1 序列头解析越界。");

        return header;
    }

    private static void ReadColorConfig(Av1BitReader reader, Av1SequenceHeader header)
    {
        var highBitDepth = reader.ReadBit();
        var twelveBit = false;
        if (header.SeqProfile == 2 && highBitDepth) twelveBit = reader.ReadBit();

        header.BitDepth = !highBitDepth ? 8 : (twelveBit ? 12 : 10);

        header.Monochrome = header.SeqProfile != 1 && reader.ReadBit();

        if (reader.ReadBit())
        {
            header.ColorPrimaries = (Int32)reader.ReadBits(8);
            header.TransferCharacteristics = (Int32)reader.ReadBits(8);
            header.MatrixCoefficients = (Int32)reader.ReadBits(8);
        }

        header.ColorRange = reader.ReadBit();

        if (header.Monochrome)
        {
            header.SubsamplingX = 1;
            header.SubsamplingY = 1;

            return;
        }

        // 身份矩阵的 RGB 码流不做色度子采样
        if (header.ColorPrimaries == 1 && header.TransferCharacteristics == 13 && header.MatrixCoefficients == 0)
        {
            header.SubsamplingX = 0;
            header.SubsamplingY = 0;

            return;
        }

        if (header.SeqProfile == 0)
        {
            header.SubsamplingX = 1;
            header.SubsamplingY = 1;
        }
        else if (header.SeqProfile == 1)
        {
            header.SubsamplingX = 0;
            header.SubsamplingY = 0;
        }
        else if (header.BitDepth == 12)
        {
            header.SubsamplingX = reader.ReadBit() ? 1 : 0;
            header.SubsamplingY = header.SubsamplingX != 0 && reader.ReadBit() ? 1 : 0;
        }
        else
        {
            header.SubsamplingX = 1;
            header.SubsamplingY = 0;
        }

        if (header.SubsamplingX != 0 && header.SubsamplingY != 0) reader.ReadBits(2);     // chroma_sample_position
        reader.ReadBit();                                                                // separate_uv_delta_q
    }
}
