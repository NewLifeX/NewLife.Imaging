using System.Buffers;

namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>H.265 二进制算术编码器</summary>
/// <remarks>
/// 按 H.265 9.3.4.3 实现 9 位 range 的定长二进制算术编码：上下文 bin 走查表区间，
/// 旁路 bin 直接二分 range，终止符用于 end_of_slice_segment_flag。
/// 输出缓冲从数组池租用，Dispose 时归还。
/// </remarks>
internal sealed class ArithmeticEncoder : IDisposable
{
    private Byte[] _buffer;
    private Int32 _length;
    private UInt32 _low;
    private UInt32 _range;
    private Int32 _bitsLeft;
    private Int32 _cachedCount;
    private UInt32 _cachedByte;
    private UInt32 _partialBits;
    private Int32 _partialCount;

    /// <summary>实例化并启动编码器</summary>
    public ArithmeticEncoder()
    {
        _buffer = ArrayPool<Byte>.Shared.Rent(4096);
        Reset();
    }

    /// <summary>已输出的字节</summary>
    public ReadOnlySpan<Byte> Data => _buffer.AsSpan(0, _length);

    /// <summary>重新开始一个新条带</summary>
    public void Reset()
    {
        _length = 0;
        _low = 0;
        _range = 510;
        _bitsLeft = 23;
        _cachedCount = 0;
        _cachedByte = 0xff;
        _partialBits = 0;
        _partialCount = 0;
    }

    /// <summary>编码一个带上下文的二进制符号</summary>
    /// <param name="state">上下文状态，低 1 位为 MPS</param>
    /// <param name="symbol">符号值</param>
    public void EncodeBin(ref Byte state, Boolean symbol)
    {
        var lps = CabacTables.RangeLps[((state >> 1) << 2) + (Int32)((_range >> 6) & 3)];
        _range -= lps;
        if (symbol != ((state & 1) != 0))
        {
            var shift = CabacTables.RenormShift[lps >> 3];
            _low = (_low + _range) << shift;
            _range = (UInt32)lps << shift;
            _bitsLeft -= shift;
            FlushPending();
        }
        else if (_range < 256)
        {
            _low <<= 1;
            _range <<= 1;
            _bitsLeft--;
            FlushPending();
        }

        state = symbol == ((state & 1) != 0) ? CabacTables.NextMps[state] : CabacTables.NextLps[state];
    }

    /// <summary>编码一个旁路符号</summary>
    /// <param name="symbol">符号值</param>
    public void EncodeBypass(Boolean symbol)
    {
        _low <<= 1;
        if (symbol) _low += _range;

        _bitsLeft--;
        FlushPending();
    }

    /// <summary>编码固定长度的旁路位</summary>
    /// <param name="value">待编码值，低位对齐</param>
    /// <param name="count">位数</param>
    public void EncodeBypassBits(UInt32 value, Int32 count)
    {
        while (count > 8)
        {
            count -= 8;
            var pattern = value >> count;
            _low <<= 8;
            _low += _range * pattern;
            value -= pattern << count;
            _bitsLeft -= 8;
            FlushPending();
        }

        _low <<= count;
        _low += _range * value;
        _bitsLeft -= count;
        FlushPending();
    }

    /// <summary>编码终止符号 end_of_slice_segment_flag</summary>
    /// <param name="last">是否为最后一个 CTU</param>
    public void EncodeTerminate(Boolean last)
    {
        _range -= 2;
        if (last)
        {
            _low += _range;
            _low <<= 7;
            _range = 2 << 7;
            _bitsLeft -= 7;
        }
        else if (_range >= 256)
        {
            return;
        }
        else
        {
            _low <<= 1;
            _range <<= 1;
            _bitsLeft--;
        }

        FlushPending();
    }

    /// <summary>结束算术编码并补齐到字节边界</summary>
    public void Finish()
    {
        if ((_low >> (32 - _bitsLeft)) != 0)
        {
            Emit(_cachedByte + 1);
            while (_cachedCount > 1)
            {
                Emit(0x00);
                _cachedCount--;
            }

            _low -= 1u << (32 - _bitsLeft);
        }
        else
        {
            if (_cachedCount > 0) Emit(_cachedByte);

            while (_cachedCount > 1)
            {
                Emit(0xff);
                _cachedCount--;
            }
        }

        AppendBits(_low >> 8, 24 - _bitsLeft);
        AppendBits(1, 1);
        while (_partialCount != 0) AppendBits(0, 1);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_buffer == null) return;

        ArrayPool<Byte>.Shared.Return(_buffer);
        _buffer = null;
    }

    private void FlushPending()
    {
        if (_bitsLeft >= 12) return;

        var lead = _low >> (24 - _bitsLeft);
        _bitsLeft += 8;
        _low &= 0xffffffffu >> _bitsLeft;
        if (lead == 0xff)
        {
            _cachedCount++;
        }
        else if (_cachedCount > 0)
        {
            var carry = lead >> 8;
            var value = _cachedByte + carry;
            _cachedByte = lead & 0xff;
            Emit(value);
            value = (0xff + carry) & 0xff;
            while (_cachedCount > 1)
            {
                Emit(value);
                _cachedCount--;
            }
        }
        else
        {
            _cachedCount = 1;
            _cachedByte = lead;
        }
    }

    private void AppendBits(UInt32 value, Int32 count)
    {
        for (var i = count - 1; i >= 0; i--)
        {
            _partialBits = (_partialBits << 1) | ((value >> i) & 1u);
            if (++_partialCount != 8) continue;

            Emit(_partialBits);
            _partialBits = 0;
            _partialCount = 0;
        }
    }

    private void Emit(UInt32 value)
    {
        if (_length == _buffer.Length)
        {
            var next = ArrayPool<Byte>.Shared.Rent(_buffer.Length << 1);
            Array.Copy(_buffer, next, _length);
            ArrayPool<Byte>.Shared.Return(_buffer);
            _buffer = next;
        }

        _buffer[_length++] = (Byte)value;
    }
}
