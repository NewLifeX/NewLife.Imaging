namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>RBSP 位读取器</summary>
/// <remarks>
/// 按 H.265 7.2 读取已去除防竞争字节的 RBSP：大端位序、无符号/有符号指数哥伦布、
/// 字节对齐与填充位跳过。越界读取按 0 位补齐，避免畸形码流抛出异常。
/// </remarks>
internal struct HevcBitReader
{
    private readonly Byte[] _data;
    private readonly Int32 _startBit;
    private readonly Int32 _endBit;
    private Int32 _position;

    /// <summary>以 RBSP 字节构造读取器</summary>
    /// <param name="data">已去除防竞争字节的 RBSP</param>
    public HevcBitReader(Byte[] data) : this(data, 0, data.Length) { }

    /// <summary>以 RBSP 字节片段构造读取器</summary>
    /// <param name="data">源缓冲</param>
    /// <param name="offset">起始字节偏移</param>
    /// <param name="length">可用字节长度</param>
    public HevcBitReader(Byte[] data, Int32 offset, Int32 length)
    {
        _data = data;
        _startBit = offset * 8;
        _endBit = _startBit + (Math.Min(length, data.Length - offset) * 8);
        _position = 0;
    }

    /// <summary>当前已读位数</summary>
    public Int32 Position
    {
        get => _position;
        set => _position = value;
    }

    /// <summary>剩余可读位数</summary>
    public Int32 BitsRemaining => _endBit - _startBit - _position;

    /// <summary>是否已字节对齐</summary>
    public Boolean IsByteAligned => (_position & 7) == 0;

    /// <summary>读取指定位数，最多 32 位</summary>
    /// <param name="count">位数</param>
    /// <returns>右对齐的无符号值</returns>
    public UInt32 ReadBits(Int32 count)
    {
        if (count <= 0) return 0;

        var value = 0u;
        for (var i = 0; i < count; i++)
        {
            var bit = 0u;
            var index = _startBit + _position;
            if (index < _endBit) bit = (UInt32)((_data[index >> 3] >> (7 - (index & 7))) & 1);
            _position++;
            value = (value << 1) | bit;
        }

        return value;
    }

    /// <summary>读取一个标志位</summary>
    /// <returns>为 1 时返回 true</returns>
    public Boolean ReadFlag() => ReadBits(1) != 0;

    /// <summary>读取无符号指数哥伦布码</summary>
    /// <returns>解码值</returns>
    public UInt32 ReadUnsignedExpGolomb()
    {
        var zeros = 0;
        while (!ReadFlag())
        {
            zeros++;
            if (zeros > 31) return 0;
        }

        return zeros == 0 ? 0 : ((1u << zeros) - 1) + ReadBits(zeros);
    }

    /// <summary>读取有符号指数哥伦布码</summary>
    /// <returns>解码值</returns>
    public Int32 ReadSignedExpGolomb()
    {
        var value = ReadUnsignedExpGolomb();
        var magnitude = (Int32)((value + 1) >> 1);

        return (value & 1) == 0 ? -magnitude : magnitude;
    }

    /// <summary>跳过到字节对齐</summary>
    public void AlignToByte()
    {
        var remain = _position & 7;
        if (remain != 0) ReadBits(8 - remain);
    }

    /// <summary>跳过若干字节</summary>
    /// <param name="count">字节数</param>
    public void SkipBytes(Int32 count) => _position += count * 8;

    /// <summary>从 NAL 单元去除防竞争字节</summary>
    /// <param name="nal">含 2 字节头的 NAL 单元</param>
    /// <returns>RBSP 字节</returns>
    public static Byte[] Unescape(ReadOnlySpan<Byte> nal)
    {
        var output = new Byte[nal.Length];
        var length = 0;
        var zeros = 0;
        foreach (var value in nal)
        {
            if (zeros == 2 && value == 3)
            {
                zeros = 0;
                continue;
            }

            output[length++] = value;
            zeros = value == 0 ? zeros + 1 : 0;
        }

        Array.Resize(ref output, length);

        return output;
    }

    /// <summary>把长度前缀的 NAL 负载拆成 NAL 列表</summary>
    /// <param name="payload">mdat 中的图像负载</param>
    /// <param name="lengthSize">长度字段字节数，1~4</param>
    /// <returns>NAL 单元列表</returns>
    public static List<Byte[]> SplitLengthPrefixed(ReadOnlySpan<Byte> payload, Int32 lengthSize = 4)
    {
        var result = new List<Byte[]>();
        if (lengthSize is < 1 or > 4) lengthSize = 4;

        var offset = 0;
        while (offset + lengthSize <= payload.Length)
        {
            var length = 0;
            for (var i = 0; i < lengthSize; i++) length = (length << 8) | payload[offset + i];

            offset += lengthSize;
            if (length <= 0 || offset + length > payload.Length) break;

            result.Add(payload.Slice(offset, length).ToArray());
            offset += length;
        }

        return result;
    }

    /// <summary>取 NAL 类型</summary>
    /// <param name="nal">NAL 单元</param>
    /// <returns>6 位类型</returns>
    public static Int32 GetNalType(ReadOnlySpan<Byte> nal) => nal.Length < 2 ? -1 : (nal[0] >> 1) & 0x3f;
}
