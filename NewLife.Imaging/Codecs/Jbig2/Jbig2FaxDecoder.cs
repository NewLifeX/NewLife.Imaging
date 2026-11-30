using System;

namespace NewLife.Imaging.Codecs.Jbig2;

/// <summary>T.6 MMR 传真解码器</summary>
/// <remarks>
/// 逐行重建双值位图。参考行用变化点数组表示，当前行解码完成后与参考行交换，
/// 避免每行复制整张位图。
/// </remarks>
internal static class Jbig2FaxDecoder
{
    private readonly struct RunCode
    {
        public readonly Int32 Run;
        public readonly Byte Bits;

        public RunCode(Int32 run, Byte bits)
        {
            Run = run;
            Bits = bits;
        }
    }

    private readonly struct ModeCode
    {
        public const Int32 Pass = 1;
        public const Int32 Horizontal = 2;
        public const Int32 Vertical = 3;
        public const Int32 Extension = 4;

        public readonly Int32 Kind;
        public readonly Byte Bits;
        public readonly Int32 Delta;

        public ModeCode(Int32 kind, Byte bits, Int32 delta)
        {
            Kind = kind;
            Bits = bits;
            Delta = delta;
        }
    }

    private const Int32 WhiteBits = 12;
    private const Int32 BlackBits = 13;
    private const Int32 ModeBits = 7;

    private static readonly RunCode[] WhiteLookup = BuildRunLookup(Jbig2FaxCodes.White, WhiteBits);
    private static readonly RunCode[] BlackLookup = BuildRunLookup(Jbig2FaxCodes.Black, BlackBits);
    private static readonly ModeCode[] ModeLookup = BuildModeLookup();

    /// <summary>解码 MMR 位图</summary>
    /// <param name="data">MMR 数据</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="budget">像素预算</param>
    /// <param name="consumed">消耗的字节数</param>
    /// <returns>位图</returns>
    public static Jbig2BitMap Decode(ReadOnlySpan<Byte> data, Int32 width, Int32 height, Jbig2Budget budget, out Int32 consumed)
    {
        budget.Charge(width, height);

        var bitmap = new Jbig2BitMap(width, height);
        var bits = new FaxBits(data);
        var reference = new Int32[width + 2];
        var current = new Int32[width + 2];
        var referenceCount = 0;

        for (var y = 0; y < height; y++)
        {
            var count = DecodeLine(ref bits, reference, referenceCount, current, width);
            PaintLine(bitmap.Data.AsSpan(y * width, width), current, count);
            (reference, current) = (current, reference);
            referenceCount = count;
        }

        // T.6 §2.4：EOFB 为两个 EOL，占 24 位；区域高度已知时它可以缺省。
        if (bits.Peek(24) == 0x001001) bits.Skip(24);
        consumed = Math.Min((bits.Position + 7) >> 3, data.Length);

        return bitmap;
    }

    private static Int32 DecodeLine(ref FaxBits bits, Int32[] reference, Int32 referenceCount, Int32[] current, Int32 width)
    {
        // a0 从 -1 开始，使“行首就是黑色”的零长度白色游程也可表达。
        var a0 = -1;
        var color = 0;
        var count = 0;
        var scan = 0;

        while (a0 < width)
        {
            while (scan < referenceCount && reference[scan] <= a0) scan++;

            // b1 是参考行上严格位于 a0 右侧、且“变为当前颜色反色”的变化点。
            // 变化点从白色开始交替，所以下标奇偶性等于颜色即可。
            var index = scan;
            if (((index ^ color) & 1) != 0) index++;

            var b1 = index < referenceCount ? reference[index] : width;
            var b2 = index + 1 < referenceCount ? reference[index + 1] : width;

            var mode = ReadMode(ref bits);
            var next = a0;
            switch (mode.Kind)
            {
                case ModeCode.Pass:
                    next = b2;
                    break;

                case ModeCode.Horizontal:
                    var start = a0 < 0 ? 0 : a0;
                    var first = ReadRun(ref bits, color);
                    var second = ReadRun(ref bits, color ^ 1);
                    var a1 = Math.Min(start + first, width);
                    var a2 = Math.Min(a1 + second, width);
                    AddChange(current, ref count, width, a1);
                    AddChange(current, ref count, width, a2);
                    next = a2;
                    break;

                case ModeCode.Vertical:
                    var position = b1 + mode.Delta;
                    if (position < 0 || position > width)
                        throw new InvalidDataException($"JBIG2 MMR 垂直模式变化点 {position} 超出 {width} 像素行宽。");

                    AddChange(current, ref count, width, position);
                    next = position;
                    color ^= 1;
                    break;

                case ModeCode.Extension:
                    throw new NotSupportedException("JBIG2 MMR 2D 扩展编码（含 T.6 未压缩模式）尚未实现。");

                default:
                    throw new InvalidDataException("JBIG2 MMR 数据在区域完成前结束或失去同步。");
            }

            if (next <= a0) throw new InvalidDataException($"JBIG2 MMR {mode.Kind} 模式在位置 {a0} 没有前进。");
            a0 = next;
        }

        return count;
    }

    private static void AddChange(Int32[] changes, ref Int32 count, Int32 width, Int32 position)
    {
        if (count > width) throw new InvalidDataException($"JBIG2 MMR 行的变化点数量超过 {width} 像素行上限。");

        changes[count++] = position;
    }

    private static void PaintLine(Span<Byte> row, Int32[] changes, Int32 count)
    {
        row.Clear();

        for (var i = 0; i < count; i += 2)
        {
            var start = changes[i];
            if (start >= row.Length) break;

            var end = i + 1 < count ? Math.Min(changes[i + 1], row.Length) : row.Length;
            if (end > start) row.Slice(start, end - start).Fill(1);
        }
    }

    private static ModeCode ReadMode(ref FaxBits bits)
    {
        var code = ModeLookup[bits.Peek(ModeBits)];
        if (code.Bits != 0) bits.Skip(code.Bits);
        return code;
    }

    private static Int32 ReadRun(ref FaxBits bits, Int32 color)
    {
        var lookup = color == 0 ? WhiteLookup : BlackLookup;
        var total = 0;

        while (true)
        {
            var code = lookup[bits.Peek(color == 0 ? WhiteBits : BlackBits)];
            if (code.Bits == 0) throw new InvalidDataException("JBIG2 MMR 游程编码无效。");
            bits.Skip(code.Bits);
            total += code.Run;

            // 小于 64 的是终止码，可以结束本次游程；否则继续读补偿码。
            if (code.Run < 64) return total;
        }
    }

    private static RunCode[] BuildRunLookup((UInt32 Code, Byte Bits, Int32 Run)[] codes, Int32 width)
    {
        var lookup = new RunCode[1 << width];
        foreach (var (code, bits, run) in codes)
        {
            var shift = width - bits;
            var start = (Int32)(code << shift);
            var end = start + (1 << shift);
            for (var i = start; i < end; i++) lookup[i] = new RunCode(run, bits);
        }

        return lookup;
    }

    private static ModeCode[] BuildModeLookup()
    {
        var lookup = new ModeCode[1 << ModeBits];
        AddMode(lookup, 0b1, 1, ModeCode.Vertical, 0);
        AddMode(lookup, 0b011, 3, ModeCode.Vertical, 1);
        AddMode(lookup, 0b010, 3, ModeCode.Vertical, -1);
        AddMode(lookup, 0b000011, 6, ModeCode.Vertical, 2);
        AddMode(lookup, 0b000010, 6, ModeCode.Vertical, -2);
        AddMode(lookup, 0b0000011, 7, ModeCode.Vertical, 3);
        AddMode(lookup, 0b0000010, 7, ModeCode.Vertical, -3);
        AddMode(lookup, 0b001, 3, ModeCode.Horizontal, 0);
        AddMode(lookup, 0b0001, 4, ModeCode.Pass, 0);
        AddMode(lookup, 0b0000001, 7, ModeCode.Extension, 0);

        return lookup;
    }

    private static void AddMode(ModeCode[] lookup, Int32 code, Int32 bits, Int32 kind, Int32 delta)
    {
        var shift = ModeBits - bits;
        var start = code << shift;
        var end = start + (1 << shift);
        for (var i = start; i < end; i++) lookup[i] = new ModeCode(kind, (Byte)bits, delta);
    }

    private ref struct FaxBits
    {
        private readonly ReadOnlySpan<Byte> _data;
        private Int32 _offset;
        private UInt64 _buffer;
        private Int32 _count;

        public FaxBits(ReadOnlySpan<Byte> data)
        {
            _data = data;
            _offset = 0;
            _buffer = 0;
            _count = 0;
        }

        public readonly Int32 Position
        {
            get
            {
                var consumed = _offset * 8 - _count;
                return consumed;
            }
        }

        public UInt32 Peek(Int32 bits)
        {
            Ensure(bits);
            return (UInt32)(_buffer >> (_count - bits)) & (UInt32)((1UL << bits) - 1);
        }

        public void Skip(Int32 bits)
        {
            if (bits <= _count)
            {
                _count -= bits;
                return;
            }

            Ensure(bits);
            _count -= bits;
        }

        private void Ensure(Int32 bits)
        {
            while (_count < bits && _offset < _data.Length)
            {
                _buffer = (_buffer << 8) | _data[_offset++];
                _count += 8;
            }

            if (_count < bits)
            {
                _buffer <<= bits - _count;
                _count = bits;
            }
        }
    }
}
