using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>JBIG2 Huffman 位读取器</summary>
/// <remarks>按 T.88 §6.2 从高位到低位读取；越界视为数据损坏。</remarks>
internal ref struct Jbig2Bits
{
    private readonly ReadOnlySpan<Byte> _data;
    private Int64 _position;

    public Jbig2Bits(ReadOnlySpan<Byte> data)
    {
        _data = data;
        _position = 0;
    }

    /// <summary>当前数据</summary>
    public readonly ReadOnlySpan<Byte> Data => _data;

    /// <summary>当前字节位置</summary>
    public readonly Int32 BytePosition => (Int32)((_position + 7) >> 3);

    /// <summary>剩余位数</summary>
    public readonly Int64 RemainingBits => (Int64)_data.Length * 8 - _position;

    /// <summary>读取一位</summary>
    /// <returns>0 或 1</returns>
    public Int32 ReadBit()
    {
        var index = _position >> 3;
        if (index >= _data.Length) throw new InvalidDataException("JBIG2 Huffman 数据提前结束。");

        var bit = (_data[(Int32)index] >> (7 - (Int32)(_position & 7))) & 1;
        _position++;
        return bit;
    }

    /// <summary>读取若干位</summary>
    /// <param name="count">位数，0 到 32</param>
    /// <returns>无符号值</returns>
    public UInt32 ReadBits(Int32 count)
    {
        if (count is < 0 or > 32) throw new ArgumentOutOfRangeException(nameof(count));
        if (_position + count > (Int64)_data.Length * 8) throw new InvalidDataException("JBIG2 Huffman 数据提前结束。");

        var value = 0u;
        for (var i = 0; i < count; i++) value = (value << 1) | (UInt32)ReadBit();
        return value;
    }

    /// <summary>对齐到下一个字节</summary>
    public void AlignToByte() => _position = (_position + 7) & ~7L;

    /// <summary>跳转到指定字节位置</summary>
    /// <param name="position">字节位置</param>
    public void SeekToByte(Int64 position)
    {
        if (position < 0 || position > _data.Length) throw new InvalidDataException("JBIG2 Huffman 数据提前结束。");
        _position = position * 8;
    }
}

/// <summary>Huffman 表行的取值类型</summary>
internal enum Jbig2HuffmanKind : byte
{
    /// <summary>从 RANGELOW 向上取值</summary>
    Normal,

    /// <summary>从 RANGELOW 向下取值</summary>
    Lower,

    /// <summary>从 RANGELOW 向上取值</summary>
    Upper,

    /// <summary>越界值</summary>
    OutOfBand,
}

/// <summary>Huffman 表行</summary>
internal readonly struct Jbig2HuffmanLine
{
    /// <summary>前缀码长度</summary>
    public readonly Byte PrefixLength;

    /// <summary>取值范围位数</summary>
    public readonly Byte RangeLength;

    /// <summary>取值范围下界</summary>
    public readonly Int32 RangeLow;

    /// <summary>取值类型</summary>
    public readonly Jbig2HuffmanKind Kind;

    /// <summary>实例化表行</summary>
    /// <param name="prefixLength">前缀码长度</param>
    /// <param name="rangeLength">取值范围位数</param>
    /// <param name="rangeLow">取值范围下界</param>
    /// <param name="kind">取值类型</param>
    public Jbig2HuffmanLine(Int32 prefixLength, Int32 rangeLength, Int32 rangeLow, Jbig2HuffmanKind kind = Jbig2HuffmanKind.Normal)
    {
        PrefixLength = (Byte)prefixLength;
        RangeLength = (Byte)rangeLength;
        RangeLow = rangeLow;
        Kind = kind;
    }
}

/// <summary>JBIG2 Huffman 表</summary>
/// <remarks>
/// 按 T.88 Annex B 的规范构造前缀码：同一长度的码字按表行顺序递增分配。
/// 标准表 B.1 到 B.15 用于没有自定义表的段。
/// </remarks>
internal sealed class Jbig2HuffmanTable
{
    /// <summary>越界值哨兵，与算术整数解码器保持一致</summary>
    public const Int32 OutOfBand = Jbig2IntDecoder.OutOfBand;

    private const Int32 MaxPrefixLength = 32;

    private readonly Int64[] _firstCode;
    private readonly Jbig2HuffmanLine[][] _lines;

    /// <summary>按表行构造</summary>
    /// <param name="lines">表行</param>
    public Jbig2HuffmanTable(IReadOnlyList<Jbig2HuffmanLine> lines)
    {
        if (lines == null) throw new ArgumentNullException(nameof(lines));

        var maxLength = 0;
        foreach (var line in lines)
        {
            if (line.PrefixLength > MaxPrefixLength)
                throw new InvalidDataException($"JBIG2 Huffman 表的前缀长度 {line.PrefixLength} 超出上限。");
            if (line.RangeLength > 32)
                throw new InvalidDataException($"JBIG2 Huffman 表的取值范围位数 {line.RangeLength} 非法。");
            if (line.PrefixLength > maxLength) maxLength = line.PrefixLength;
        }

        var counts = new Int32[maxLength + 1];
        foreach (var line in lines)
        {
            if (line.PrefixLength > 0) counts[line.PrefixLength]++;
        }

        var groups = new List<Jbig2HuffmanLine>[maxLength + 1];
        for (var i = 0; i <= maxLength; i++) groups[i] = [];
        foreach (var line in lines)
        {
            if (line.PrefixLength > 0) groups[line.PrefixLength].Add(line);
        }

        _firstCode = new Int64[maxLength + 1];
        _lines = new Jbig2HuffmanLine[maxLength + 1][];
        _lines[0] = [];
        var first = 0L;
        var previous = 0;
        for (var length = 1; length <= maxLength; length++)
        {
            first = (first + previous) << 1;
            if (first + counts[length] > 1L << length)
                throw new InvalidDataException("JBIG2 Huffman 表的前缀码长度不构成前缀码。");

            _firstCode[length] = first;
            _lines[length] = [.. groups[length]];
            previous = counts[length];
        }
    }

    /// <summary>解码一个值</summary>
    /// <param name="bits">位读取器</param>
    /// <returns>解码值，越界时返回 <see cref="OutOfBand"/></returns>
    public Int32 Decode(ref Jbig2Bits bits)
    {
        var code = 0L;
        for (var length = 1; length < _firstCode.Length; length++)
        {
            code = (code << 1) | (UInt32)bits.ReadBit();

            var index = code - _firstCode[length];
            var lines = _lines[length];
            if (index < 0 || index >= lines.Length) continue;

            var line = lines[(Int32)index];
            if (line.Kind == Jbig2HuffmanKind.OutOfBand) return OutOfBand;

            var offset = (Int64)bits.ReadBits(line.RangeLength);
            var value = line.Kind == Jbig2HuffmanKind.Lower ? line.RangeLow - offset : line.RangeLow + offset;
            if (value is < Int32.MinValue or > Int32.MaxValue)
                throw new InvalidDataException("JBIG2 Huffman 解码值超出 32 位整数范围。");

            return (Int32)value;
        }

        throw new InvalidDataException("JBIG2 Huffman 码字不在表中。");
    }

    /// <summary>按码长构造符号编号表</summary>
    /// <param name="lengths">每个符号的码长</param>
    /// <returns>Huffman 表</returns>
    public static Jbig2HuffmanTable FromLengths(ReadOnlySpan<Int32> lengths)
    {
        var lines = new Jbig2HuffmanLine[lengths.Length];
        for (var i = 0; i < lengths.Length; i++) lines[i] = new Jbig2HuffmanLine(lengths[i], 0, i);

        return new Jbig2HuffmanTable(lines);
    }

    /// <summary>解析自定义 Huffman 表段</summary>
    /// <param name="data">段数据</param>
    /// <returns>Huffman 表</returns>
    public static Jbig2HuffmanTable ReadSegment(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 9) throw new InvalidDataException("JBIG2 Huffman 表段被截断。");

        var flags = data[0];
        var hasOutOfBand = (flags & 0x01) != 0;
        var prefixBits = ((flags >> 1) & 0x07) + 1;
        var rangeBits = ((flags >> 4) & 0x07) + 1;
        var low = BinaryPrimitives.ReadInt32BigEndian(data.Slice(1));
        var high = BinaryPrimitives.ReadInt32BigEndian(data.Slice(5));
        if (low >= high) throw new InvalidDataException($"JBIG2 Huffman 表段的下界 {low} 不小于上界 {high}。");

        var bits = new Jbig2Bits(data.Slice(9));
        var lines = new List<Jbig2HuffmanLine>();

        var current = (Int64)low;
        while (current < high)
        {
            var prefix = (Int32)bits.ReadBits(prefixBits);
            var range = (Int32)bits.ReadBits(rangeBits);
            if (range > 32) throw new InvalidDataException($"JBIG2 Huffman 表行的取值范围位数 {range} 非法。");

            lines.Add(new Jbig2HuffmanLine(prefix, range, (Int32)current));
            current += 1L << range;
        }

        lines.Add(new Jbig2HuffmanLine((Int32)bits.ReadBits(prefixBits), 32, low - 1, Jbig2HuffmanKind.Lower));
        lines.Add(new Jbig2HuffmanLine((Int32)bits.ReadBits(prefixBits), 32, high, Jbig2HuffmanKind.Upper));
        if (hasOutOfBand) lines.Add(new Jbig2HuffmanLine((Int32)bits.ReadBits(prefixBits), 0, 0, Jbig2HuffmanKind.OutOfBand));

        return new Jbig2HuffmanTable(lines);
    }

    private static readonly Jbig2HuffmanTable[] _standard = new Jbig2HuffmanTable[16];

    /// <summary>获取标准表 B.1 到 B.15</summary>
    /// <param name="number">表号</param>
    /// <returns>Huffman 表</returns>
    public static Jbig2HuffmanTable Standard(Int32 number)
    {
        if (number is < 1 or > 15) throw new ArgumentOutOfRangeException(nameof(number));

        var table = _standard[number];
        if (table != null) return table;

        lock (_standard)
        {
            return _standard[number] ??= new Jbig2HuffmanTable(CreateStandardLines(number));
        }
    }

    private static Jbig2HuffmanLine[] CreateStandardLines(Int32 number) => number switch
    {
        1 => [N(1, 4, 0), N(2, 8, 16), N(3, 16, 272), U(3, 65808)],
        2 => [N(1, 0, 0), N(2, 0, 1), N(3, 0, 2), N(4, 3, 3), N(5, 6, 11), U(6, 75), O(6)],
        3 => [N(8, 8, -256), N(1, 0, 0), N(2, 0, 1), N(3, 0, 2), N(4, 3, 3), N(5, 6, 11), L(8, -257), U(7, 75), O(6)],
        4 => [N(1, 0, 1), N(2, 0, 2), N(3, 0, 3), N(4, 3, 4), N(5, 6, 12), U(5, 76)],
        5 => [N(7, 8, -255), N(1, 0, 1), N(2, 0, 2), N(3, 0, 3), N(4, 3, 4), N(5, 6, 12), L(7, -256), U(6, 76)],
        6 =>
        [
            N(5, 10, -2048), N(4, 9, -1024), N(4, 8, -512), N(4, 7, -256), N(5, 6, -128), N(5, 5, -64), N(4, 5, -32),
            N(2, 7, 0), N(3, 7, 128), N(3, 8, 256), N(4, 9, 512), N(4, 10, 1024), L(6, -2049), U(6, 2048),
        ],
        7 =>
        [
            N(4, 9, -1024), N(3, 8, -512), N(4, 7, -256), N(5, 6, -128), N(5, 5, -64), N(4, 5, -32), N(4, 5, 0),
            N(5, 5, 32), N(5, 6, 64), N(4, 7, 128), N(3, 8, 256), N(3, 9, 512), N(4, 10, 1024), L(5, -1025), U(5, 2048),
        ],
        8 =>
        [
            N(8, 3, -15), N(9, 1, -7), N(8, 1, -5), N(9, 0, -3), N(7, 0, -2), N(4, 0, -1), N(2, 1, 0), N(5, 0, 2),
            N(6, 0, 3), N(3, 4, 4), N(6, 1, 20), N(4, 4, 22), N(4, 5, 38), N(5, 6, 70), N(5, 7, 134), N(6, 7, 262),
            N(7, 8, 390), N(6, 10, 646), L(9, -16), U(9, 1670), O(2),
        ],
        9 =>
        [
            N(8, 4, -31), N(9, 2, -15), N(8, 2, -11), N(9, 1, -7), N(7, 1, -5), N(4, 1, -3), N(3, 1, -1), N(3, 1, 1),
            N(5, 1, 3), N(6, 1, 5), N(3, 5, 7), N(6, 2, 39), N(4, 5, 43), N(4, 6, 75), N(5, 7, 139), N(5, 8, 267),
            N(6, 8, 523), N(7, 9, 779), N(6, 11, 1291), L(9, -32), U(9, 3339), O(2),
        ],
        10 =>
        [
            N(7, 4, -21), N(8, 0, -5), N(7, 0, -4), N(5, 0, -3), N(2, 2, -2), N(5, 0, 2), N(6, 0, 3), N(7, 0, 4),
            N(8, 0, 5), N(2, 6, 6), N(5, 5, 70), N(6, 5, 102), N(6, 6, 134), N(6, 7, 198), N(6, 8, 326),
            N(6, 9, 582), N(6, 10, 1094), N(7, 11, 2118), L(8, -22), U(8, 4166), O(2),
        ],
        11 =>
        [
            N(1, 0, 1), N(2, 1, 2), N(4, 0, 4), N(4, 1, 5), N(5, 1, 7), N(5, 2, 9), N(6, 2, 13), N(7, 2, 17),
            N(7, 3, 21), N(7, 4, 29), N(7, 5, 45), N(7, 6, 77), U(7, 141),
        ],
        12 =>
        [
            N(1, 0, 1), N(2, 0, 2), N(3, 1, 3), N(5, 0, 5), N(5, 1, 6), N(6, 1, 8), N(7, 0, 10), N(7, 1, 11),
            N(7, 2, 13), N(7, 3, 17), N(7, 4, 25), N(8, 5, 41), U(8, 73),
        ],
        13 =>
        [
            N(1, 0, 1), N(3, 0, 2), N(4, 0, 3), N(5, 0, 4), N(4, 1, 5), N(3, 3, 7), N(6, 1, 15), N(6, 2, 17),
            N(6, 3, 21), N(6, 4, 29), N(6, 5, 45), N(7, 6, 77), U(7, 141),
        ],
        14 => [N(3, 0, -2), N(3, 0, -1), N(1, 0, 0), N(3, 0, 1), N(3, 0, 2)],
        15 =>
        [
            N(7, 4, -24), N(6, 2, -8), N(5, 1, -4), N(4, 0, -2), N(3, 0, -1), N(1, 0, 0), N(3, 0, 1), N(4, 0, 2),
            N(5, 1, 3), N(6, 2, 5), N(7, 4, 9), L(7, -25), U(7, 25),
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(number)),
    };

    private static Jbig2HuffmanLine N(Int32 prefix, Int32 range, Int32 low) => new(prefix, range, low);
    private static Jbig2HuffmanLine L(Int32 prefix, Int32 low) => new(prefix, 32, low, Jbig2HuffmanKind.Lower);
    private static Jbig2HuffmanLine U(Int32 prefix, Int32 low) => new(prefix, 32, low, Jbig2HuffmanKind.Upper);
    private static Jbig2HuffmanLine O(Int32 prefix) => new(prefix, 0, 0, Jbig2HuffmanKind.OutOfBand);
}
