namespace NewLife.Imaging.Codecs.Heif.Hevc;

/// <summary>H.265 二进制算术解码器</summary>
/// <remarks>
/// 按 H.265 9.3.4.3 实现 9 位区间解码：上下文 bin 走 rangeTabLPS 查表并按重归一化位数
/// 同步左移 offset 与 range；旁路 bin 直接二分；终止符用于 end_of_slice_segment_flag。
/// 与 <see cref="ArithmeticEncoder"/> 互为逆过程，状态字节低 1 位为 MPS。
/// </remarks>
internal sealed class ArithmeticDecoder
{
    /// <summary>初始化时预读的位数，与编码器 low 的有效位宽一致</summary>
    private const Int32 PreloadBits = 9;

    private readonly Byte[] _data;
    private readonly Int32 _endByte;
    private readonly Int32 _startByte;
    private Int32 _bytePosition;
    private Int32 _bitsLeft;
    private Byte _currentByte;
    private UInt32 _offset;
    private UInt32 _range;

    /// <summary>以码流片段构造解码器</summary>
    /// <param name="data">算术编码码流</param>
    /// <param name="offset">起始偏移</param>
    /// <param name="length">可用长度</param>
    public ArithmeticDecoder(Byte[] data, Int32 offset, Int32 length)
    {
        _data = data;
        _startByte = offset;
        _bytePosition = offset;
        _endByte = offset + Math.Min(length, data.Length - offset);
        Reset();
    }

    /// <summary>当前字节位置</summary>
    public Int32 BytePosition => _bytePosition;

    /// <summary>相对起始偏移已读取的位数</summary>
    public Int32 BitPosition => ((_bytePosition - _startByte) * 8) - _bitsLeft;

    /// <summary>重新开始一个条带片段的解码</summary>
    public void Reset()
    {
        _range = 510;
        _bitsLeft = 0;
        _offset = 0;
        for (var i = 0; i < PreloadBits; i++) _offset = (_offset << 1) | NextBit();
    }

    /// <summary>在指定字节位置重新开始解码（WPP 子流与瓦片）</summary>
    /// <param name="byteOffset">相对起始偏移的字节位置</param>
    public void Restart(Int32 byteOffset)
    {
        _bytePosition = _startByte + Math.Max(byteOffset, 0);
        Reset();
    }

    /// <summary>跳过一个字节（CABAC 零字对齐）</summary>
    public void SkipByte() => _bytePosition++;

    /// <summary>解码一个带上下文的二进制符号</summary>
    /// <param name="state">上下文状态，低 1 位为 MPS</param>
    /// <returns>符号值</returns>
    public Boolean DecodeBin(ref Byte state)
    {
        var lps = CabacTables.RangeLps[((state >> 1) << 2) + (Int32)((_range >> 6) & 3)];
        _range -= lps;

        if (_offset < _range)
        {
            var bin = (state & 1) != 0;
            state = CabacTables.NextMps[state];
            if (_range < 256)
            {
                _range <<= 1;
                ShiftOffset(1);
            }

            return bin;
        }

        var shift = CabacTables.RenormShift[lps >> 3];
        _offset -= _range;
        _range = (UInt32)lps << shift;
        ShiftOffset(shift);

        var result = (state & 1) == 0;
        state = CabacTables.NextLps[state];

        return result;
    }

    /// <summary>解码一个旁路符号</summary>
    /// <returns>符号值</returns>
    public Boolean DecodeBypass()
    {
        _offset = (_offset << 1) | NextBit();
        if (_offset < _range) return false;

        _offset -= _range;

        return true;
    }

    /// <summary>解码固定长度的旁路位</summary>
    /// <param name="count">位数</param>
    /// <returns>右对齐的值</returns>
    public UInt32 DecodeBypassBits(Int32 count)
    {
        var value = 0u;
        for (var i = 0; i < count; i++) value = (value << 1) | (DecodeBypass() ? 1u : 0u);

        return value;
    }

    /// <summary>解码终止符号 end_of_slice_segment_flag</summary>
    /// <returns>为 true 表示条带结束</returns>
    public Boolean DecodeTerminate()
    {
        _range -= 2;
        if (_offset >= _range) return true;

        if (_range < 256)
        {
            _range <<= 1;
            ShiftOffset(1);
        }

        return false;
    }

    private void ShiftOffset(Int32 count)
    {
        for (var i = 0; i < count; i++) _offset = (_offset << 1) | NextBit();
    }

    

    

    private UInt32 NextBit()
    {
        if (_bitsLeft == 0)
        {
            _currentByte = _bytePosition < _endByte ? _data[_bytePosition] : (Byte)0;
            _bytePosition++;
            _bitsLeft = 8;
        }

        _bitsLeft--;

        return (UInt32)((_currentByte >> _bitsLeft) & 1);
    }
}


