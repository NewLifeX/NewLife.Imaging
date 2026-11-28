using System;
using System.Runtime.CompilerServices;

namespace NewLife.Imaging.Codecs.Png;

/// <summary>纯托管 zlib 解压器</summary>
/// <remarks>
/// 只做解压，支持存储块、固定 Huffman 与动态 Huffman 三种块类型，直接写入调用方目标跨度。
/// 与 <c>System.IO.Compression</c> 相比省掉了流对象、中间缓冲与输出复制，适合 PNG 这类"输出长度已知"的场景。
/// 位序遵循 RFC 1951：字节内低位在前，Huffman 码高位在前；解码先查 10 位快表，未命中再按码长逐位回退。
/// </remarks>
internal ref struct ZlibInflate
{
    /// <summary>快表位数，命中率与表体积的折中</summary>
    private const Int32 FastBits = 10;

    /// <summary>快表索引掩码</summary>
    private const UInt64 FastMask = (1UL << FastBits) - 1;

    /// <summary>Huffman 最大码长</summary>
    private const Int32 MaxBits = 15;

    private static readonly Int32[] _lengthBase =
    [
        3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31,
        35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258,
    ];

    private static readonly Int32[] _lengthExtra =
    [
        0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2,
        3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0,
    ];

    private static readonly Int32[] _distanceBase =
    [
        1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193,
        257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577,
    ];

    private static readonly Int32[] _distanceExtra =
    [
        0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6,
        7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13,
    ];

    private static readonly Byte[] _lengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private ReadOnlySpan<Byte> _source;
    private Span<Byte> _dest;
    private Int32 _position;
    private Int32 _written;
    private UInt64 _bitBuffer;
    private Int32 _bitCount;
    private Boolean _final;

    /// <summary>解压 deflate 数据流</summary>
    /// <param name="source">deflate 数据；<paramref name="rawDeflate"/> 为 false 时含 2 字节 zlib 头，尾部校验由调用方去掉</param>
    /// <param name="dest">解压目标缓冲区</param>
    /// <param name="rawDeflate">是否为不含 zlib 头的原始 deflate 流</param>
    /// <returns>实际解压字节数</returns>
    public Int32 Run(ReadOnlySpan<Byte> source, Span<Byte> dest, Boolean rawDeflate = false)
    {
        var start = 0;
        if (!rawDeflate)
        {
            if (source.Length < 2) throw new InvalidDataException("The PNG zlib stream is truncated.");

            var cmf = source[0];
            var flg = source[1];
            if ((cmf & 0x0F) != 8) throw new InvalidDataException("Unsupported PNG compression method.");
            if (((cmf << 8) | flg) % 31 != 0) throw new InvalidDataException("Invalid PNG zlib header.");
            if ((flg & 0x20) != 0) throw new InvalidDataException("PNG zlib preset dictionaries are not supported.");
            start = 2;
        }
        else if (source.Length < 1)
            throw new InvalidDataException("The deflate stream is truncated.");

        _source = source;
        _dest = dest;
        _position = start;
        _written = 0;
        _bitBuffer = 0;
        _bitCount = 0;

        var literal = Huffman.Rent(288);
        var distance = Huffman.Rent(30);
        var codeLength = Huffman.Rent(19);

        do
        {
            _final = ReadBits(1) != 0;
            var type = ReadBits(2);
            switch (type)
            {
                case 0:
                    StoredBlock();
                    break;
                case 1:
                    BuildFixedTables(out literal, out distance);
                    InflateBlock(literal, distance);
                    break;
                case 2:
                    BuildDynamicTables(literal, distance, codeLength);
                    InflateBlock(literal, distance);
                    break;
                default:
                    throw new InvalidDataException("The PNG deflate block type is invalid.");
            }
        }
        while (!_final);

        return _written;
    }

    #region 位读取
    private void Refill()
    {
        while (_bitCount <= 56 && _position < _source.Length)
        {
            _bitBuffer |= (UInt64)_source[_position++] << _bitCount;
            _bitCount += 8;
        }
    }

    private Int32 PeekBits(Int32 count)
    {
        if (_bitCount < count) Refill();

        return (Int32)(_bitBuffer & ((1UL << count) - 1));
    }

    private void SkipBits(Int32 count)
    {
        if (_bitCount < count) Refill();

        _bitBuffer >>= count;
        _bitCount -= count;
        // 数据被截断时无法回退，按已耗尽处理，后续读取会自然走进错误分支
        if (_bitCount < 0) _bitCount = 0;
    }

    private Int32 ReadBits(Int32 count)
    {
        if (count == 0) return 0;

        // 取位与跳位合并，省掉 PeekBits/SkipBits 各一次位缓冲检查
        if (_bitCount < count) Refill();

        var value = (Int32)(_bitBuffer & ((1UL << count) - 1));
        _bitBuffer >>= count;
        _bitCount -= count;
        if (_bitCount < 0) _bitCount = 0;

        return value;
    }

    /// <summary>对齐到字节边界后读取一个字节，优先消耗位缓冲里已读入的整字节</summary>
    private Int32 ReadAlignedByte()
    {
        var drop = _bitCount & 7;
        if (drop > 0) SkipBits(drop);

        if (_bitCount >= 8)
        {
            var value = (Int32)(_bitBuffer & 0xFF);
            _bitBuffer >>= 8;
            _bitCount -= 8;

            return value;
        }

        return _position < _source.Length ? _source[_position++] : -1;
    }
    #endregion

    #region 块解码
    private void StoredBlock()
    {
        var len = ReadAlignedByte();
        var lenHigh = ReadAlignedByte();
        var nlen = ReadAlignedByte();
        var nlenHigh = ReadAlignedByte();
        if (len < 0 || lenHigh < 0 || nlen < 0 || nlenHigh < 0) throw new InvalidDataException("The PNG deflate stream is truncated.");

        var length = len | (lenHigh << 8);
        var complement = nlen | (nlenHigh << 8);
        if ((length ^ 0xFFFF) != complement) throw new InvalidDataException("The PNG deflate stored block length is invalid.");

        // 先排空位缓冲中已读入的整字节，再整块复制源数据，避免逐字节走位读取
        var buffered = _bitCount >> 3;
        if (buffered > length) buffered = length;
        var bits = _bitBuffer;
        for (var i = 0; i < buffered; i++)
        {
            if (_written < _dest.Length) _dest[_written++] = (Byte)(bits & 0xFF);
            bits >>= 8;
        }
        _bitBuffer = bits;
        _bitCount -= buffered * 8;

        var remain = length - buffered;
        if (remain > _source.Length - _position) throw new InvalidDataException("The PNG deflate stream is truncated.");

        var take = Math.Min(remain, _dest.Length - _written);
        if (take > 0)
        {
            _source.Slice(_position, take).CopyTo(_dest.Slice(_written, take));
            _written += take;
        }
        _position += remain;
    }

    private void InflateBlock(Huffman literal, Huffman distance)
    {
        while (true)
        {
            var symbol = DecodeSymbol(literal);
            if (symbol < 256)
            {
                if (_written < _dest.Length) _dest[_written++] = (Byte)symbol;
                continue;
            }

            if (symbol == 256) return;

            var index = symbol - 257;
            if (index >= _lengthBase.Length) throw new InvalidDataException("The PNG deflate length code is invalid.");

            var length = _lengthBase[index] + ReadBits(_lengthExtra[index]);

            var distanceSymbol = DecodeSymbol(distance);
            if (distanceSymbol >= _distanceBase.Length) throw new InvalidDataException("The PNG deflate distance code is invalid.");

            var offset = _distanceBase[distanceSymbol] + ReadBits(_distanceExtra[distanceSymbol]);
            if (offset > _written) throw new InvalidDataException("The PNG deflate distance exceeds the decompressed data.");

            CopyMatch(offset, length);
        }
    }

    private void CopyMatch(Int32 distance, Int32 length)
    {
        var room = _dest.Length - _written;
        if (room <= 0) return;

        if (length > room) length = room;

        var sourceIndex = _written - distance;

        // 短匹配一次 8 字节读写，比调用 memmove 更划算；写超出的字节会被后续输出覆盖
        if (length <= 8 && distance >= length && _written + 8 <= _dest.Length)
        {
            var value = Unsafe.ReadUnaligned<UInt64>(ref _dest[sourceIndex]);
            Unsafe.WriteUnaligned(ref _dest[_written], value);
            _written += length;

            return;
        }

        // 不重叠：整块复制（memmove）
        if (length <= distance)
        {
            _dest.Slice(sourceIndex, length).CopyTo(_dest.Slice(_written, length));
            _written += length;

            return;
        }

        // 距离为 1 等于重复填充同一个字节
        if (distance == 1)
        {
            _dest.Slice(_written, length).Fill(_dest[sourceIndex]);
            _written += length;

            return;
        }

        // 重叠匹配：先复制一个周期，再按已复制长度翻倍扩展，避免逐字节拷贝
        var copied = distance;
        _dest.Slice(sourceIndex, copied).CopyTo(_dest.Slice(_written, copied));
        var total = copied;
        while (total < length)
        {
            var chunk = Math.Min(total, length - total);
            _dest.Slice(_written, chunk).CopyTo(_dest.Slice(_written + total, chunk));
            total += chunk;
        }

        _written += length;
    }

    private Int32 DecodeSymbol(Huffman table)
    {
        // 快表路径直接操作位缓冲：一次检查、一次查表、一次移位
        if (_bitCount < FastBits) Refill();
        var entry = table.Fast[(Int32)(_bitBuffer & FastMask)];
        if (entry != 0)
        {
            var length = entry >> 16;
            _bitBuffer >>= length;
            _bitCount -= length;

            return entry & 0xFFFF;
        }

        // 快表未命中：按码长逐位累加，覆盖最长 15 位码
        var code = 0;
        var first = 0;
        var index = 0;
        for (var length = 1; length <= MaxBits; length++)
        {
            code |= ReadBits(1);
            var count = table.Count[length];
            if (code - first < count) return table.Symbol[index + (code - first)];

            index += count;
            first += count;
            first <<= 1;
            code <<= 1;
        }

        throw new InvalidDataException("The PNG deflate Huffman code is invalid.");
    }
    #endregion

    #region 建表
    private static void BuildFixedTables(out Huffman literal, out Huffman distance) => Huffman.GetFixedTables(out literal, out distance);

    private void BuildDynamicTables(Huffman literal, Huffman distance, Huffman codeLength)
    {
        var literalCount = ReadBits(5) + 257;
        var distanceCount = ReadBits(5) + 1;
        var codeCount = ReadBits(4) + 4;
        if (literalCount > 286 || distanceCount > 30) throw new InvalidDataException("The PNG deflate table sizes are invalid.");

        Span<Byte> codeLengths = stackalloc Byte[19];
        codeLengths.Clear();
        for (var i = 0; i < codeCount; i++)
        {
            codeLengths[_lengthOrder[i]] = (Byte)ReadBits(3);
        }

        codeLength.Build(codeLengths, 19);

        Span<Byte> lengths = stackalloc Byte[288 + 30];
        var total = literalCount + distanceCount;
        var index = 0;
        while (index < total)
        {
            var symbol = DecodeSymbol(codeLength);
            if (symbol < 16)
            {
                lengths[index++] = (Byte)symbol;
                continue;
            }

            Byte value = 0;
            Int32 repeat;
            if (symbol == 16)
            {
                if (index == 0) throw new InvalidDataException("The PNG deflate repeat code has no previous length.");

                value = lengths[index - 1];
                repeat = 3 + ReadBits(2);
            }
            else if (symbol == 17)
                repeat = 3 + ReadBits(3);
            else if (symbol == 18)
                repeat = 11 + ReadBits(7);
            else
                throw new InvalidDataException("The PNG deflate code length symbol is invalid.");

            if (index + repeat > total) throw new InvalidDataException("The PNG deflate code lengths overflow.");

            for (var i = 0; i < repeat; i++) lengths[index++] = value;
        }

        literal.Build(lengths.Slice(0, literalCount), literalCount);
        distance.Build(lengths.Slice(literalCount, distanceCount), distanceCount);
    }
    #endregion

    /// <summary>Huffman 解码表：一级快表 + 逐位回退所需的码长计数</summary>
    /// <remarks>表结构按线程复用，每次 <see cref="Build"/> 会先清空，避免每次解码都分配。</remarks>
    private sealed class Huffman
    {
        [ThreadStatic]
        private static Huffman _cache288;
        [ThreadStatic]
        private static Huffman _cache30;
        [ThreadStatic]
        private static Huffman _cache19;

        /// <summary>各码长的符号个数，索引就是码长</summary>
        public readonly Int32[] Count = new Int32[MaxBits + 1];

        /// <summary>按码长与码值排序后的符号表</summary>
        public readonly Int32[] Symbol;

        /// <summary>快表项：(码长 &lt;&lt; 16) | 符号，0 表示未命中</summary>
        public readonly Int32[] Fast = new Int32[1 << FastBits];

        private Huffman(Int32 symbolCount) => Symbol = new Int32[symbolCount];

        /// <summary>借出指定符号数量的表结构，同线程内复用</summary>
        public static Huffman Rent(Int32 symbolCount) => symbolCount switch
        {
            288 => _cache288 ??= new Huffman(288),
            30 => _cache30 ??= new Huffman(30),
            _ => _cache19 ??= new Huffman(19),
        };

        [ThreadStatic]
        private static Huffman _fixedLiteral;
        [ThreadStatic]
        private static Huffman _fixedDistance;

        /// <summary>固定 Huffman 表在所有块之间完全相同，按线程建一次即可，省掉每个块的整表清零</summary>
        /// <param name="literal">字面量/长度表</param>
        /// <param name="distance">距离表</param>
        public static void GetFixedTables(out Huffman literal, out Huffman distance)
        {
            if (_fixedLiteral == null)
            {
                Span<Byte> lengths = stackalloc Byte[288];
                for (var i = 0; i < 144; i++) lengths[i] = 8;
                for (var i = 144; i < 256; i++) lengths[i] = 9;
                for (var i = 256; i < 280; i++) lengths[i] = 7;
                for (var i = 280; i < 288; i++) lengths[i] = 8;

                var table = new Huffman(288);
                table.Build(lengths, 288);
                _fixedLiteral = table;

                lengths.Slice(0, 30).Fill(5);
                var dist = new Huffman(30);
                dist.Build(lengths.Slice(0, 30), 30);
                _fixedDistance = dist;
            }

            literal = _fixedLiteral;
            distance = _fixedDistance;
        }

        public void Build(ReadOnlySpan<Byte> lengths, Int32 count)
        {
            Array.Clear(Count, 0, Count.Length);
            Array.Clear(Fast, 0, Fast.Length);
            Array.Clear(Symbol, 0, Symbol.Length);

            for (var i = 0; i < count; i++)
            {
                var length = lengths[i];
                if (length > 0) Count[length]++;
            }

            // 按码长分配符号起始位置，保证 Symbol 内是规范 Huffman 顺序
            Span<Int32> offsets = stackalloc Int32[MaxBits + 1];
            var offset = 0;
            for (var length = 1; length <= MaxBits; length++)
            {
                offsets[length] = offset;
                offset += Count[length];
            }

            Span<Int32> nextCode = stackalloc Int32[MaxBits + 1];
            nextCode.Clear();
            var code = 0;
            for (var length = 1; length <= MaxBits; length++)
            {
                code = (code + Count[length - 1]) << 1;
                nextCode[length] = code;
            }

            for (var i = 0; i < count; i++)
            {
                var length = lengths[i];
                if (length == 0) continue;

                Symbol[offsets[length]++] = i;

                if (length > FastBits) continue;

                // 解压读取是低位优先，快表索引要先做位反转
                var reversed = Reverse(nextCode[length]++, length);
                var step = 1 << length;
                for (var slot = reversed; slot < Fast.Length; slot += step) Fast[slot] = (length << 16) | i;
            }
        }

        private static Int32 Reverse(Int32 code, Int32 length)
        {
            var result = 0;
            for (var i = 0; i < length; i++)
            {
                result = (result << 1) | (code & 1);
                code >>= 1;
            }

            return result;
        }
    }
}
