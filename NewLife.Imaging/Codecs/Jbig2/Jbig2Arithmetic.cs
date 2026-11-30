using System;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>MQ 算术解码器概率状态</summary>
internal readonly struct Jbig2MqState
{
    /// <summary>LPS 子区间大小</summary>
    public readonly UInt16 Qe;

    /// <summary>MPS 重归一化后的下一个状态</summary>
    public readonly Byte NextMps;

    /// <summary>LPS 重归一化后的下一个状态</summary>
    public readonly Byte NextLps;

    /// <summary>LPS 重归一化时是否交换 MPS</summary>
    public readonly Boolean Swap;

    /// <summary>实例化状态</summary>
    /// <param name="qe">LPS 子区间大小</param>
    /// <param name="nextMps">MPS 下一个状态</param>
    /// <param name="nextLps">LPS 下一个状态</param>
    /// <param name="swap">是否交换 MPS</param>
    public Jbig2MqState(UInt16 qe, Byte nextMps, Byte nextLps, Boolean swap)
    {
        Qe = qe;
        NextMps = nextMps;
        NextLps = nextLps;
        Swap = swap;
    }
}

/// <summary>MQ 算术解码器</summary>
/// <remarks>
/// ITU-T T.88 附录 E 规定的二进制算术解码器。上下文状态由调用方提供，
/// 每字节打包为 <c>(状态索引 &lt;&lt; 1) | MPS</c>。
/// </remarks>
internal ref struct Jbig2MqDecoder
{
    private static readonly Jbig2MqState[] States =
    [
        new(0x5601, 1, 1, true), new(0x3401, 2, 6, false), new(0x1801, 3, 9, false), new(0x0AC1, 4, 12, false),
        new(0x0521, 5, 29, false), new(0x0221, 38, 33, false), new(0x5601, 7, 6, true), new(0x5401, 8, 14, false),
        new(0x4801, 9, 14, false), new(0x3801, 10, 14, false), new(0x3001, 11, 17, false), new(0x2401, 12, 18, false),
        new(0x1C01, 13, 20, false), new(0x1601, 29, 21, false), new(0x5601, 15, 14, true), new(0x5401, 16, 14, false),
        new(0x5101, 17, 15, false), new(0x4801, 18, 16, false), new(0x3801, 19, 17, false), new(0x3401, 20, 18, false),
        new(0x3001, 21, 19, false), new(0x2801, 22, 19, false), new(0x2401, 23, 20, false), new(0x2201, 24, 21, false),
        new(0x1C01, 25, 22, false), new(0x1801, 26, 23, false), new(0x1601, 27, 24, false), new(0x1401, 28, 25, false),
        new(0x1201, 29, 26, false), new(0x1101, 30, 27, false), new(0x0AC1, 31, 28, false), new(0x09C1, 32, 29, false),
        new(0x08A1, 33, 30, false), new(0x0521, 34, 31, false), new(0x0441, 35, 32, false), new(0x02A1, 36, 33, false),
        new(0x0221, 37, 34, false), new(0x0141, 38, 35, false), new(0x0111, 39, 36, false), new(0x0085, 40, 37, false),
        new(0x0049, 41, 38, false), new(0x0025, 42, 39, false), new(0x0015, 43, 40, false), new(0x0009, 44, 41, false),
        new(0x0005, 45, 42, false), new(0x0001, 45, 43, false), new(0x5601, 46, 46, false),
    ];

    private readonly ReadOnlySpan<Byte> _data;
    private Int32 _offset;
    private UInt32 _code;
    private UInt32 _range;
    private Int32 _bitsLeft;

    /// <summary>实例化解码器</summary>
    /// <param name="data">算术编码数据</param>
    public Jbig2MqDecoder(ReadOnlySpan<Byte> data)
    {
        _data = data;
        _offset = 0;
        _code = (UInt32)ByteAt(0) << 16;
        Refill();
        _code <<= 7;
        _bitsLeft -= 7;
        _range = 0x8000;
    }

    /// <summary>解码一个二进制决策</summary>
    /// <param name="contexts">上下文状态数组</param>
    /// <param name="index">上下文索引</param>
    /// <returns>0 或 1</returns>
    public Int32 Decode(Span<Byte> contexts, Int32 index)
    {
        var packed = contexts[index];
        var state = States[packed >> 1];
        var mps = (UInt32)(packed & 1);
        var qe = (UInt32)state.Qe;

        _range -= qe;

        if ((_code >> 16) < qe)
        {
            if (_range < qe)
            {
                contexts[index] = (Byte)(state.NextMps * 2 + mps);
                _range = qe;
                Renormalize();
                return (Int32)mps;
            }

            var decision = 1 - mps;
            if (state.Swap) mps = 1 - mps;
            contexts[index] = (Byte)(state.NextLps * 2 + mps);
            _range = qe;
            Renormalize();
            return (Int32)decision;
        }

        _code -= qe << 16;
        if ((_range & 0x8000) != 0) return (Int32)mps;

        if (_range < qe)
        {
            var decision = 1 - mps;
            if (state.Swap) mps = 1 - mps;
            contexts[index] = (Byte)(state.NextLps * 2 + mps);
            Renormalize();
            return (Int32)decision;
        }

        contexts[index] = (Byte)(state.NextMps * 2 + mps);
        Renormalize();
        return (Int32)mps;
    }

    private void Renormalize()
    {
        do
        {
            if (_bitsLeft == 0) Refill();
            _range <<= 1;
            _code <<= 1;
            _bitsLeft--;
        }
        while ((_range & 0x8000) == 0);
    }

    private void Refill()
    {
        if (ByteAt(_offset) == 0xFF)
        {
            if (ByteAt(_offset + 1) > 0x8F)
            {
                _code += 0xFF00;
                _bitsLeft = 8;
                return;
            }

            _offset++;
            _code += (UInt32)ByteAt(_offset) << 9;
            _bitsLeft = 7;
            return;
        }

        _offset++;
        _code += (UInt32)ByteAt(_offset) << 8;
        _bitsLeft = 8;
    }

    private readonly Byte ByteAt(Int32 index) => (UInt32)index < (UInt32)_data.Length ? _data[index] : (Byte)0xFF;
}

/// <summary>JBIG2 算术整数解码器</summary>
/// <remarks>用于符号字典与文本区域中的数值字段，见 ITU-T T.88 附录 A。</remarks>
internal sealed class Jbig2IntDecoder
{
    private const Int32 ContextCount = 512;

    private readonly Byte[] _contexts = new Byte[ContextCount];

    /// <summary>越界值，表示当前字段序列结束</summary>
    public const Int32 OutOfBand = Int32.MinValue;

    /// <summary>清空上下文</summary>
    public void Reset() => Array.Clear(_contexts, 0, _contexts.Length);

    /// <summary>解码一个整数</summary>
    /// <param name="mq">算术解码器</param>
    /// <returns>整数；越界时返回 <see cref="OutOfBand"/></returns>
    public Int32 Decode(ref Jbig2MqDecoder mq)
    {
        var previous = 1;
        var negative = ReadBit(ref mq, ref previous);

        Int32 value;
        Int64 offset;
        if (ReadBit(ref mq, ref previous) == 0)
        {
            value = ReadBits(ref mq, ref previous, 2);
            offset = 0;
        }
        else if (ReadBit(ref mq, ref previous) == 0)
        {
            value = ReadBits(ref mq, ref previous, 4);
            offset = 4;
        }
        else if (ReadBit(ref mq, ref previous) == 0)
        {
            value = ReadBits(ref mq, ref previous, 6);
            offset = 20;
        }
        else if (ReadBit(ref mq, ref previous) == 0)
        {
            value = ReadBits(ref mq, ref previous, 8);
            offset = 84;
        }
        else if (ReadBit(ref mq, ref previous) == 0)
        {
            value = ReadBits(ref mq, ref previous, 12);
            offset = 340;
        }
        else
        {
            value = ReadBits(ref mq, ref previous, 32);
            offset = 4436;
        }

        var magnitude = (Int64)(UInt32)value + offset;
        if (negative != 0 && magnitude == 0) return OutOfBand;
        if (magnitude > Int32.MaxValue) throw new InvalidDataException("JBIG2 算术整数超出 32 位范围。");

        return negative != 0 ? (Int32)(-magnitude) : (Int32)magnitude;
    }

    /// <summary>解码符号编号</summary>
    /// <param name="mq">算术解码器</param>
    /// <param name="contexts">上下文状态数组</param>
    /// <param name="codeLength">编号位宽</param>
    /// <returns>符号编号</returns>
    public static Int32 DecodeId(ref Jbig2MqDecoder mq, Span<Byte> contexts, Int32 codeLength)
    {
        var previous = 1;
        for (var i = 0; i < codeLength; i++) previous = (previous << 1) | mq.Decode(contexts, previous);

        return previous - (1 << codeLength);
    }

    /// <summary>计算符号编号上下文数组大小</summary>
    /// <param name="codeLength">编号位宽</param>
    /// <returns>数组大小</returns>
    public static Int32 IdContextSize(Int32 codeLength) => 1 << (codeLength + 1);

    private Int32 ReadBit(ref Jbig2MqDecoder mq, ref Int32 previous)
    {
        var bit = mq.Decode(_contexts, previous);
        previous = previous < 256 ? (previous << 1) | bit : (((previous << 1) | bit) & 511) | 256;
        return bit;
    }

    private Int32 ReadBits(ref Jbig2MqDecoder mq, ref Int32 previous, Int32 count)
    {
        var value = 0;
        for (var i = 0; i < count; i++) value = (value << 1) | ReadBit(ref mq, ref previous);
        return value;
    }
}
