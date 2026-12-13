using System;

namespace NewLife.Imaging.Codecs.Avif;

/// <summary>AV1 位写出器，与 <see cref="Av1BitReader"/> 对称</summary>
/// <remarks>
/// 按高位在前写出比特，用于构造 AV1 序列头、帧头与 OBU 包装。
/// 写出与读取严格互为逆运算，便于用现有解析器验证编码产物。
/// </remarks>
internal sealed class Av1BitWriter
{
    #region 字段
    private Byte[] _buffer;
    private Int32 _bit;

    private const Int32 InitialCapacity = 64;
    #endregion

    #region 属性
    /// <summary>已写出的位数</summary>
    public Int32 Position => _bit;

    /// <summary>当前已写出的完整字节数（向下取整）</summary>
    public Int32 Length => _bit >> 3;
    #endregion

    #region 构造
    /// <summary>创建位写出器</summary>
    /// <param name="capacity">初始字节容量</param>
    public Av1BitWriter(Int32 capacity = InitialCapacity)
    {
        _buffer = new Byte[capacity > 0 ? capacity : InitialCapacity];
    }
    #endregion

    #region 写出
    /// <summary>写出指定位数，最多 32 位</summary>
    /// <param name="value">待写值，高位对齐</param>
    /// <param name="count">位数</param>
    public void WriteBits(UInt32 value, Int32 count)
    {
        if (count is < 0 or > 32) throw new ArgumentOutOfRangeException(nameof(count));

        for (var i = count - 1; i >= 0; i--) WriteBit(((value >> i) & 1) != 0);
    }

    /// <summary>写出一个比特</summary>
    /// <param name="value">位值</param>
    public void WriteBit(Boolean value)
    {
        var index = _bit >> 3;
        if (index >= _buffer.Length)
        {
            var next = new Byte[_buffer.Length << 1];
            Array.Copy(_buffer, next, _buffer.Length);
            _buffer = next;
        }

        if (value) _buffer[index] |= (Byte)(0x80 >> (_bit & 7));
        _bit++;
    }

    /// <summary>按 AV1 的 uvlc 写出无符号变长整数</summary>
    /// <param name="value">待写值</param>
    public void WriteUvlc(UInt32 value)
    {
        // 与 Av1BitReader.ReadUvlc 对称：value = (1<<leading)-1 + remainder
        // 因此 leading 是满足 value < (1<<(leading+1))-1 的最小值，等价于 bitLength(value+1)-1
        if (value == 0)
        {
            WriteBit(true);

            return;
        }

        var n = value + 1;
        var leading = 0;
        while ((n >> (leading + 1)) != 0) leading++;

        for (var i = 0; i < leading; i++) WriteBit(false);
        WriteBit(true);

        var remainder = value - (UInt32)((1 << leading) - 1);
        WriteBits(remainder, leading);
    }

    /// <summary>写出 leb128 变长整数</summary>
    /// <param name="value">待写值</param>
    /// <remarks>只在字节对齐时调用：OBU 长度字段位于字节边界。</remarks>
    public void WriteLeb128(UInt32 value)
    {
        if ((_bit & 7) != 0) throw new InvalidOperationException("leb128 只能在字节对齐位置写出。");

        do
        {
            var b = (Byte)(value & 0x7F);
            value >>= 7;
            if (value != 0) b |= 0x80;

            var index = _bit >> 3;
            if (index >= _buffer.Length)
            {
                var next = new Byte[_buffer.Length << 1];
                Array.Copy(_buffer, next, _buffer.Length);
                _buffer = next;
            }

            _buffer[index] = b;
            _bit += 8;
        } while (value != 0);
    }

    /// <summary>补齐到字节边界（补 0）</summary>
    public void ByteAlign()
    {
        while ((_bit & 7) != 0) WriteBit(false);
    }

    /// <summary>取写出结果</summary>
    /// <returns>已写出的字节；最后不足一字节的部分按 0 补齐</returns>
    public Byte[] ToArray()
    {
        var length = (_bit + 7) >> 3;
        var result = new Byte[length];
        Array.Copy(_buffer, result, length);

        return result;
    }
    #endregion
}
