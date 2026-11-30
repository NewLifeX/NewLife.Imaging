namespace NewLife.Imaging.Codecs.Heif.Container;

/// <summary>可增长的字节缓冲，按大端写整数</summary>
internal sealed class ByteBuffer
{
    private Byte[] _data;
    private Int32 _length;

    /// <summary>实例化</summary>
    /// <param name="capacity">初始容量</param>
    public ByteBuffer(Int32 capacity = 64) => _data = new Byte[capacity <= 0 ? 64 : capacity];

    /// <summary>已写入字节数</summary>
    public Int32 Length => _length;

    /// <summary>以只读视图访问已写入内容</summary>
    public ReadOnlySpan<Byte> Span => _data.AsSpan(0, _length);

    /// <summary>写一个字节</summary>
    /// <param name="value">值</param>
    public void WriteByte(Byte value)
    {
        Ensure(1);
        _data[_length++] = value;
    }

    /// <summary>写 16 位大端</summary>
    /// <param name="value">值</param>
    public void WriteUInt16(UInt32 value)
    {
        Ensure(2);
        _data[_length++] = (Byte)(value >> 8);
        _data[_length++] = (Byte)value;
    }

    /// <summary>写 32 位大端</summary>
    /// <param name="value">值</param>
    public void WriteUInt32(UInt32 value)
    {
        Ensure(4);
        _data[_length++] = (Byte)(value >> 24);
        _data[_length++] = (Byte)(value >> 16);
        _data[_length++] = (Byte)(value >> 8);
        _data[_length++] = (Byte)value;
    }

    /// <summary>写 32 位大端有符号整数</summary>
    /// <param name="value">值</param>
    public void WriteInt32(Int32 value) => WriteUInt32((UInt32)value);

    /// <summary>写字节序列</summary>
    /// <param name="value">字节</param>
    public void WriteBytes(ReadOnlySpan<Byte> value)
    {
        Ensure(value.Length);
        value.CopyTo(_data.AsSpan(_length));
        _length += value.Length;
    }

    /// <summary>写 ASCII 字符串</summary>
    /// <param name="value">文本</param>
    public void WriteAscii(String value)
    {
        foreach (var ch in value) WriteByte((Byte)ch);
    }

    /// <summary>写以零结尾的 ASCII 字符串</summary>
    /// <param name="value">文本</param>
    public void WriteCString(String value)
    {
        WriteAscii(value);
        WriteByte(0);
    }

    /// <summary>写入若干零字节</summary>
    /// <param name="count">个数</param>
    public void WriteZeros(Int32 count)
    {
        Ensure(count);
        for (var i = 0; i < count; i++) _data[_length++] = 0;
    }

    /// <summary>输出字节副本</summary>
    /// <returns>内容</returns>
    public Byte[] ToArray()
    {
        var output = new Byte[_length];
        Array.Copy(_data, output, _length);

        return output;
    }

    private void Ensure(Int32 count)
    {
        if (_length + count <= _data.Length) return;

        var size = _data.Length;
        while (size < _length + count) size <<= 1;

        var next = new Byte[size];
        Array.Copy(_data, next, _length);
        _data = next;
    }
}
