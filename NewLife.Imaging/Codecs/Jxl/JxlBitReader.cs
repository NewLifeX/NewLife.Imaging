namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 位读取器</summary>
/// <remarks>
/// JPEG XL 码流按字节内低位在前（LSB-first）打包，与多数图像格式相反；
/// 越界读取按 0 位补齐，避免畸形码流抛出异常。
/// </remarks>
internal sealed class JxlBitReader
{
    /// <summary>允许越过码流末尾读取的最大位数（rANS 解码器尾部填充的余量）</summary>
    private const Int32 MaxPadding = 64;

    private readonly Byte[] _data;
    private readonly Int32 _limit;
    private Int32 _bit;

    /// <summary>以字节数据构造读取器</summary>
    /// <param name="data">码流数据</param>
    public JxlBitReader(Byte[] data) : this(data, 0) { }

    /// <summary>以字节数据与起始位偏移构造读取器</summary>
    /// <param name="data">码流数据</param>
    /// <param name="bit">起始位偏移</param>
    public JxlBitReader(Byte[] data, Int32 bit)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _bit = bit;
        _limit = _data.Length * 8 + MaxPadding;
    }

    /// <summary>当前已读位数</summary>
    public Int32 Position => _bit;

    /// <summary>读取指定位数，最多 32 位</summary>
    /// <param name="count">位数</param>
    /// <returns>右对齐的无符号值，第 0 位为码流中先出现的位</returns>
    public UInt32 ReadBits(Int32 count)
    {
        if (count is < 0 or > 32) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == 0) return 0;
        if (_bit < 0) throw new InvalidDataException("JPEG XL 码流的位偏移非法。");

        var value = 0u;
        var total = _data.Length * 8;
        for (var i = 0; i < count; i++)
        {
            var index = _bit + i;
            var bit = index >= 0 && index < total ? (_data[index >> 3] >> (index & 7)) & 1 : 0;
            value |= (UInt32)bit << i;
        }

        _bit += count;

        // 码流末尾之后只允许 rANS 尾部那么点填充；再往外读说明码流已损坏，
        // 继续按 0 读会让解析循环（如 MA 树）无限增长
        if (_bit > _limit) throw new InvalidDataException("JPEG XL 码流读取越界。");

        return value;
    }

    /// <summary>读取一个布尔位</summary>
    /// <returns>位为 1 时返回 true</returns>
    public Boolean ReadBit() => ReadBits(1) != 0;

    /// <summary>预看指定位数但不前进</summary>
    /// <param name="count">位数</param>
    /// <returns>右对齐的无符号值</returns>
    public UInt32 PeekBits(Int32 count)
    {
        var position = _bit;
        var value = ReadBits(count);
        _bit = position;

        return value;
    }
}
