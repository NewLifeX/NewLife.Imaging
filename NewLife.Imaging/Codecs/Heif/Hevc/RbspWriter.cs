namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>RBSP 位写入器</summary>
/// <remarks>按 H.265 7.2 以高位优先写语法元素，负责 rbsp_trailing_bits 与字节对齐。</remarks>
internal sealed class RbspWriter
{
    private Byte[] _buffer;
    private Int32 _length;
    private UInt32 _accumulator;
    private Int32 _fill;

    /// <summary>实例化</summary>
    /// <param name="capacity">初始容量</param>
    public RbspWriter(Int32 capacity = 128) => _buffer = new Byte[capacity <= 0 ? 128 : capacity];

    /// <summary>已写入的位数</summary>
    public Int32 BitLength => (_length << 3) + _fill;

    /// <summary>当前是否已字节对齐</summary>
    public Boolean IsAligned => _fill == 0;

    /// <summary>写入指定位长的无符号整数（高位优先）</summary>
    /// <param name="value">数值</param>
    /// <param name="count">位数</param>
    public void WriteBits(UInt32 value, Int32 count)
    {
        for (var i = count - 1; i >= 0; i--)
        {
            _accumulator = (_accumulator << 1) | ((value >> i) & 1u);
            if (++_fill == 8)
            {
                Append((Byte)_accumulator);
                _accumulator = 0;
                _fill = 0;
            }
        }
    }

    /// <summary>写入一个标志位</summary>
    /// <param name="value">标志</param>
    public void WriteFlag(Boolean value) => WriteBits(value ? 1u : 0u, 1);

    /// <summary>写入无符号指数哥伦布码 ue(v)</summary>
    /// <param name="value">数值</param>
    public void WriteUnsignedExpGolomb(UInt32 value)
    {
        var code = value + 1;
        var bits = 0;
        for (var x = code; x != 0; x >>= 1) bits++;

        WriteBits(0, bits - 1);
        WriteBits(code, bits);
    }

    /// <summary>写入有符号指数哥伦布码 se(v)</summary>
    /// <param name="value">数值</param>
    public void WriteSignedExpGolomb(Int32 value) =>
        WriteUnsignedExpGolomb(value <= 0 ? (UInt32)(-2L * value) : (UInt32)((2L * value) - 1));

    /// <summary>补齐到字节边界（写零位），用于 byte_alignment()</summary>
    public void AlignZero()
    {
        while (_fill != 0) WriteBits(0, 1);
    }

    /// <summary>写 rbsp_trailing_bits：一位 1 加若干零位</summary>
    public void WriteTrailing()
    {
        WriteBits(1, 1);
        AlignZero();
    }

    /// <summary>追加已对齐的原始字节</summary>
    /// <param name="bytes">字节</param>
    public void WriteBytes(ReadOnlySpan<Byte> bytes)
    {
        if (_fill != 0) throw new InvalidOperationException("Raw bytes require byte alignment.");

        foreach (var value in bytes) Append(value);
    }

    /// <summary>读取已写字节（必须已对齐）</summary>
    /// <returns>RBSP 字节</returns>
    public ReadOnlySpan<Byte> GetBytes()
    {
        if (_fill != 0) throw new InvalidOperationException("The RBSP is not byte aligned.");

        return _buffer.AsSpan(0, _length);
    }

    /// <summary>输出字节副本</summary>
    /// <returns>RBSP 字节</returns>
    public Byte[] ToArray()
    {
        var span = GetBytes();
        var output = new Byte[span.Length];
        span.CopyTo(output);

        return output;
    }

    private void Append(Byte value)
    {
        if (_length == _buffer.Length)
        {
            var next = new Byte[_buffer.Length << 1];
            Array.Copy(_buffer, next, _length);
            _buffer = next;
        }

        _buffer[_length++] = value;
    }
}
