namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 位写入器</summary>
/// <remarks>与 <see cref="JxlBitReader"/> 互逆：字节内低位在前，未写满的尾字节按 0 补齐。</remarks>
internal sealed class JxlBitWriter
{
    private Byte[] _data = new Byte[64];
    private Int32 _length;
    private Int32 _bits;
    private UInt32 _pending;

    /// <summary>已写位数</summary>
    public Int32 BitCount => (_length * 8) + _bits;

    /// <summary>写入指定位数，最多 32 位</summary>
    /// <param name="value">右对齐的值，第 0 位先写入</param>
    /// <param name="count">位数</param>
    public void WriteBits(UInt32 value, Int32 count)
    {
        if (count is < 0 or > 32) throw new ArgumentOutOfRangeException(nameof(count));

        for (var i = 0; i < count; i++)
        {
            if (((value >> i) & 1) != 0) _pending |= 1u << _bits;
            if (++_bits < 8) continue;

            Append((Byte)_pending);
            _pending = 0;
            _bits = 0;
        }
    }

    /// <summary>写入一个布尔位</summary>
    /// <param name="value">为 true 时写 1</param>
    public void WriteBit(Boolean value) => WriteBits(value ? 1u : 0u, 1);

    /// <summary>把未写满的尾字节补 0 后取出全部字节</summary>
    /// <returns>码流字节</returns>
    public Byte[] ToArray()
    {
        var length = _length + (_bits > 0 ? 1 : 0);
        var result = new Byte[length];
        Array.Copy(_data, result, _length);
        if (_bits > 0) result[_length] = (Byte)_pending;

        return result;
    }

    /// <summary>把未写满的尾字节补 0，对齐到字节边界</summary>
    public void AlignToByte()
    {
        if (_bits == 0) return;

        Append((Byte)_pending);
        _pending = 0;
        _bits = 0;
    }

    private void Append(Byte value)
    {
        if (_length >= _data.Length) Array.Resize(ref _data, _data.Length * 2);
        _data[_length++] = value;
    }
}
