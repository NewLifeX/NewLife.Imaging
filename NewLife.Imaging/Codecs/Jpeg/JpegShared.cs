using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif
using System.Runtime.InteropServices;

namespace NewLife.Imaging.Codecs.Jpeg;

/// <summary>JPEG 公共表、DCT 与熵编码辅助</summary>
internal static class JpegShared
{
    /// <summary>之字形扫描顺序</summary>
    public static readonly Byte[] ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    /// <summary>标准亮度量化表（自然顺序）</summary>
    public static readonly Int32[] LuminanceQuant =
    [
        16, 11, 10, 16, 24, 40, 51, 61,
        12, 12, 14, 19, 26, 58, 60, 55,
        14, 13, 16, 24, 40, 57, 69, 56,
        14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77,
        24, 35, 55, 64, 81, 104, 113, 92,
        49, 64, 78, 87, 103, 121, 120, 101,
        72, 92, 95, 98, 112, 100, 103, 99,
    ];

    /// <summary>标准色度量化表（自然顺序）</summary>
    public static readonly Int32[] ChrominanceQuant =
    [
        17, 18, 24, 47, 99, 99, 99, 99,
        18, 21, 26, 66, 99, 99, 99, 99,
        24, 26, 56, 99, 99, 99, 99, 99,
        47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
    ];

    /// <summary>标准亮度 DC Huffman 码长表</summary>
    public static readonly Byte[] LuminanceDcBits = [0, 0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0];

    /// <summary>标准亮度 DC 符号表</summary>
    public static readonly Byte[] LuminanceDcValues = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];

    /// <summary>标准亮度 AC Huffman 码长表</summary>
    public static readonly Byte[] LuminanceAcBits = [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7D];

    /// <summary>标准亮度 AC 符号表</summary>
    public static readonly Byte[] LuminanceAcValues =
    [
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
        0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xA1, 0x08, 0x23, 0x42, 0xB1, 0xC1, 0x15, 0x52, 0xD1, 0xF0,
        0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0A, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2A, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
        0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
        0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7,
        0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5,
        0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE1, 0xE2,
        0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8,
        0xF9, 0xFA,
    ];

    /// <summary>标准色度 DC Huffman 码长表</summary>
    public static readonly Byte[] ChrominanceDcBits = [0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];

    /// <summary>标准色度 DC 符号表</summary>
    public static readonly Byte[] ChrominanceDcValues = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];

    /// <summary>标准色度 AC Huffman 码长表</summary>
    public static readonly Byte[] ChrominanceAcBits = [0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77];

    /// <summary>标准色度 AC 符号表</summary>
    public static readonly Byte[] ChrominanceAcValues =
    [
        0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71,
        0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xA1, 0xB1, 0xC1, 0x09, 0x23, 0x33, 0x52, 0xF0,
        0x15, 0x62, 0x72, 0xD1, 0x0A, 0x16, 0x24, 0x34, 0xE1, 0x25, 0xF1, 0x17, 0x18, 0x19, 0x1A, 0x26,
        0x27, 0x28, 0x29, 0x2A, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48,
        0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68,
        0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
        0x88, 0x89, 0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5,
        0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3,
        0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA,
        0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8,
        0xF9, 0xFA,
    ];
}

/// <summary>JPEG Huffman 解码表</summary>
internal sealed class JpegHuffmanTable
{
    private readonly Int32[] _left = new Int32[2048];
    private readonly Int32[] _right = new Int32[2048];
    private readonly Int32[] _symbol = new Int32[2048];
    private readonly Int32[] _lookup = new Int32[512];
    private Int32 _nodes = 1;

    /// <summary>9 位查表首元素引用，供熵解码热点直接查表</summary>
    public ref Int32 Lookup => ref _lookup[0];

    /// <summary>由码长数量表与符号表构建解码树</summary>
    public JpegHuffmanTable(Byte[] bits, Byte[] values)
    {
        for (var i = 0; i < _symbol.Length; i++) _symbol[i] = -1;

        var code = 0;
        var index = 0;
        for (var length = 1; length <= 16; length++)
        {
            for (var i = 0; i < bits[length - 1]; i++)
            {
                Insert(code, length, values[index++]);
                code++;
            }
            code <<= 1;
        }
    }

    private void Insert(Int32 code, Int32 length, Int32 symbol)
    {
        var node = 0;
        for (var bit = length - 1; bit >= 0; bit--)
        {
            var value = (code >> bit) & 1;
            if (value == 0)
            {
                if (_left[node] == 0) _left[node] = _nodes++;
                node = _left[node];
            }
            else
            {
                if (_right[node] == 0) _right[node] = _nodes++;
                node = _right[node];
            }
        }

        _symbol[node] = symbol;

        // 9 位以内的码走查表快路径，长码回退到树遍历
        if (length <= 9)
        {
            var shift = 9 - length;
            var start = code << shift;
            var end = (code + 1) << shift;
            var entry = (symbol << 8) | length;
            for (var i = start; i < end; i++) _lookup[i] = entry;
        }
    }

    /// <summary>从比特流解码一个符号</summary>
    public Int32 Decode(ref JpegBitReader reader)
    {
        var entry = _lookup[reader.PeekBits(9)];
        if (entry != 0)
        {
            reader.ConsumeBits(entry & 0xFF);
            return entry >> 8;
        }

        var node = 0;
        for (var i = 0; i < 16; i++)
        {
            var bit = reader.ReadBit();
            node = bit == 0 ? _left[node] : _right[node];
            if (node == 0) throw new InvalidDataException("Invalid JPEG Huffman code.");
            if (_symbol[node] >= 0) return _symbol[node];
        }

        throw new InvalidDataException("Invalid JPEG Huffman code.");
    }
}

/// <summary>JPEG 熵编码比特读取器</summary>
internal ref struct JpegBitReader
{
    private readonly ReadOnlySpan<Byte> _data;
    private readonly Int32 _end;
    private Int32 _position;
    private UInt64 _buffer;
    private Int32 _count;

    public JpegBitReader(ReadOnlySpan<Byte> data, Int32 start, Int32 end)
    {
        _data = data;
        _position = start;
        _end = end;
    }

    private void FillByte()
    {
        if (_position >= _end)
        {
            _buffer <<= 8;
            _count += 8;
            return;
        }

        var value = _data[_position++];
        if (value == 0xFF)
        {
            if (_position < _end && _data[_position] == 0x00)
            {
                _position++;
            }
            else
            {
                _position--;
                _buffer <<= 8;
                _count += 8;
                return;
            }
        }

        _buffer = (_buffer << 8) | (UInt32)value;
        _count += 8;
    }

    /// <summary>读取一位；数据耗尽时返回 0</summary>
    public Int32 ReadBit()
    {
        if (_count == 0) FillByte();

        _count--;
        return (Int32)((_buffer >> _count) & 1);
    }

    /// <summary>读取指定位数</summary>
    public Int32 ReadBits(Int32 count)
    {
        var value = PeekBits(count);
        ConsumeBits(count);

        return value;
    }

    /// <summary>查看指定位数但不消费</summary>
    public Int32 PeekBits(Int32 count)
    {
        if (_count < count)
        {
            FillWord();
            while (_count < count) FillByte();
        }

        return (Int32)((_buffer >> (_count - count)) & ((1UL << count) - 1));
    }

    /// <summary>一次补入 32 位；遇到 0xFF 填充字节时留给逐字节路径处理</summary>
    private void FillWord()
    {
        while (_count <= 24 && _position + 4 <= _end)
        {
            var word = Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref MemoryMarshal.GetReference(_data), _position));

            // 四字节中只要有 0xFF 就退出，避免破坏 FF00 填充语义
            var inverse = ~word;
            if (((inverse - 0x01010101u) & ~inverse & 0x80808080u) != 0) break;

            _buffer = (_buffer << 32) | BinaryPrimitives.ReverseEndianness(word);
            _position += 4;
            _count += 32;
        }
    }

    /// <summary>消费指定位数</summary>
    public void ConsumeBits(Int32 count)
    {
        _count -= count;
        if (_count < 0) _count = 0;
    }

    /// <summary>按 JPEG 规则接收并扩展差值</summary>
    public Int32 ReceiveExtend(Int32 size)
    {
        if (size == 0) return 0;

        var value = ReadBits(size);
        if (value < 1 << (size - 1)) value -= (1 << size) - 1;

        return value;
    }

    /// <summary>丢弃当前比特缓冲，准备读取重启标记</summary>
    public void Align()
    {
        _buffer = 0;
        _count = 0;
    }

    /// <summary>跳过重启标记</summary>
    public Boolean TrySkipRestart()
    {
        Align();
        if (_position + 1 < _end && _data[_position] == 0xFF && _data[_position + 1] is >= 0xD0 and <= 0xD7)
        {
            _position += 2;
            return true;
        }

        return false;
    }
}

/// <summary>JPEG 熵编码比特写入器</summary>
/// <remarks>64 位累加器攒够 32 位整字冲刷，并整字探测 0xFF 决定是否走逐字节的填充慢路径。</remarks>
internal sealed class JpegBitWriter
{
    private readonly IBufferWriter<Byte> _output;
    private readonly Byte[] _buffer = new Byte[4096];
    private Int32 _position;
    private UInt64 _bufferBits;
    private Int32 _count;

    public JpegBitWriter(IBufferWriter<Byte> output) => _output = output;

    /// <summary>写入指定位数的码字</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteBits(Int32 code, Int32 count)
    {
        if (count <= 0) return;

        _bufferBits = (_bufferBits << count) | (UInt32)code;
        _count += count;

        if (_count >= 32)
        {
            _count -= 32;
            var word = (UInt32)(_bufferBits >> _count);
            _bufferBits &= (1UL << _count) - 1;
            EmitWord(word);
        }
    }

    /// <summary>把 32 位整字冲刷到输出缓冲</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmitWord(UInt32 word)
    {
        if (_position > _buffer.Length - 8) Drain();

        // SWAR 探测四字节里是否含 0xFF，没有就整字写出，避免逐字节分支
        var check = ~word;
        if (((check - 0x01010101U) & ~check & 0x80808080U) == 0)
        {
            ref var destination = ref Unsafe.Add(ref MemoryMarshal.GetReference(_buffer.AsSpan()), _position);
            Unsafe.WriteUnaligned(ref destination, BinaryPrimitives.ReverseEndianness(word));
            _position += 4;
        }
        else
        {
            Emit((Byte)(word >> 24));
            Emit((Byte)(word >> 16));
            Emit((Byte)(word >> 8));
            Emit((Byte)word);
        }
    }

    /// <summary>刷新剩余比特并写出缓冲</summary>
    public void Flush()
    {
        while (_count >= 8)
        {
            _count -= 8;
            Emit((Byte)(_bufferBits >> _count));
        }
        if (_count > 0)
        {
            Emit((Byte)(_bufferBits << (8 - _count)));
            _count = 0;
        }
        _bufferBits = 0;

        Drain();
    }

    /// <summary>写入一个字节，0xFF 后自动补 0x00 防止被当作标记</summary>
    private void Emit(Byte value)
    {
        if (_position == _buffer.Length) Drain();
        _buffer[_position++] = value;
        if (value == 0xFF)
        {
            if (_position == _buffer.Length) Drain();
            _buffer[_position++] = 0x00;
        }
    }

    private void Drain()
    {
        if (_position == 0) return;

        _output.WriteBytes(_buffer.AsSpan(0, _position));
        _position = 0;
    }
}

/// <summary>JPEG Huffman 编码表</summary>
internal sealed class JpegHuffmanEncoder
{
    private readonly UInt32[] _packed = new UInt32[256];

    public JpegHuffmanEncoder(Byte[] bits, Byte[] values)
    {
        var code = 0;
        var index = 0;
        for (var length = 1; length <= 16; length++)
        {
            for (var i = 0; i < bits[length - 1]; i++)
            {
                var symbol = values[index++];
                _packed[symbol] = (UInt32)length << 16 | (UInt32)code;
                code++;
            }
            code <<= 1;
        }
    }

    /// <summary>符号码表首元素引用，供热点循环免边界检查取用</summary>
    public ref UInt32 Codes => ref _packed[0];

    /// <summary>写入一个符号</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(JpegBitWriter writer, Int32 symbol)
    {
        var packed = _packed[symbol];
        writer.WriteBits((Int32)(packed & 0xFFFF), (Int32)(packed >> 16));
    }

    /// <summary>写入符号及其附加位，码字与附加位合并成一次累加</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteSymbol(JpegBitWriter writer, Int32 symbol, Int32 value, Int32 category)
    {
        var packed = _packed[symbol];
        var length = (Int32)(packed >> 16);
        if (category == 0)
        {
            writer.WriteBits((Int32)(packed & 0xFFFF), length);
            return;
        }

        // 负值按 JPEG 规则取反码，直接拼到码字低位
        if (value < 0) value += (1 << category) - 1;
        writer.WriteBits((Int32)(packed & 0xFFFF) << category | value, length + category);
    }
}

/// <summary>JPEG 8x8 DCT</summary>
internal static class JpegDct
{
    private static readonly Double[] _basis2 = BuildBasis(2);
    private static readonly Double[] _basis4 = BuildBasis(4);
    private static readonly Double[] _cosine = [1 / Math.Sqrt(2), 1, 1, 1, 1, 1, 1, 1];

    private static Double[] BuildBasis(Int32 size)
    {
        var basis = new Double[size * size];
        for (var x = 0; x < size; x++)
        {
            for (var u = 0; u < size; u++)
                basis[x * size + u] = Math.Cos((2 * x + 1) * u * Math.PI / (2 * size));
        }

        return basis;
    }

    /// <summary>按 1/2、1/4、1/8 的分辨率做 DCT 域反变换</summary>
    public static void InverseScaled(ReadOnlySpan<Int32> coefficients, Byte[] plane, Int32 planeWidth, Int32 planeHeight, Int32 blockX, Int32 blockY, Int32 scale)
    {
        if (scale <= 1)
        {
            Inverse(coefficients, plane, planeWidth, planeHeight, blockX, blockY);
            return;
        }

        var size = 8 / scale;
        if (size == 1)
        {
            var originX = blockX;
            var originY = blockY;
            if (originX >= planeWidth || originY >= planeHeight) return;

            var value = (coefficients[0] + 4) / 8 + 128;
            plane[originY * planeWidth + originX] = (Byte)(value < 0 ? 0 : value > 255 ? 255 : value);
            return;
        }

        var basis = size == 2 ? _basis2 : _basis4;
        var left = blockX * size;
        var top = blockY * size;
        if (left >= planeWidth || top >= planeHeight) return;

        var maxX = Math.Min(size, planeWidth - left);
        var maxY = Math.Min(size, planeHeight - top);
        for (var y = 0; y < maxY; y++)
        {
            var row = (top + y) * planeWidth;
            for (var x = 0; x < maxX; x++)
            {
                var sum = 0.0;
                for (var v = 0; v < size; v++)
                {
                    var bv = basis[y * size + v] * _cosine[v];
                    for (var u = 0; u < size; u++)
                    {
                        var coefficient = coefficients[v * 8 + u];
                        if (coefficient != 0) sum += coefficient * bv * basis[x * size + u] * _cosine[u];
                    }
                }

                var value = (Int32)Math.Round(sum * 0.25 + 128);
                plane[row + left + x] = (Byte)(value < 0 ? 0 : value > 255 ? 255 : value);
            }
        }
    }

    /// <summary>正向 DCT，结果写入自然顺序的系数数组</summary>
    /// <remarks>采用 jpeg-6b jfdctint 的 13 位定点 AAN 算法，输出为真实 DCT 系数的 8 倍，量化时需按 8 倍步长处理。</remarks>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    public static unsafe void Forward(Span<Int32> block)
    {
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported)
        {
            fixed (Int32* pointer = block) ForwardVector(pointer);
            return;
        }
#endif
        ForwardScalar(block);
    }

    /// <summary>标量正向 DCT：先按行、再按列</summary>
    internal static void ForwardScalar(Span<Int32> block)
    {
        const Int32 ConstBits = 13;
        const Int32 Pass1Bits = 2;

        // 第一遍：按行
        for (var row = 0; row < 8; row++)
        {
            var offset = row * 8;

            var tmp0 = block[offset] + block[offset + 7];
            var tmp7 = block[offset] - block[offset + 7];
            var tmp1 = block[offset + 1] + block[offset + 6];
            var tmp6 = block[offset + 1] - block[offset + 6];
            var tmp2 = block[offset + 2] + block[offset + 5];
            var tmp5 = block[offset + 2] - block[offset + 5];
            var tmp3 = block[offset + 3] + block[offset + 4];
            var tmp4 = block[offset + 3] - block[offset + 4];

            // 偶数部分
            var tmp10 = tmp0 + tmp3;
            var tmp13 = tmp0 - tmp3;
            var tmp11 = tmp1 + tmp2;
            var tmp12 = tmp1 - tmp2;

            block[offset] = (tmp10 + tmp11) << Pass1Bits;
            block[offset + 4] = (tmp10 - tmp11) << Pass1Bits;

            var z1 = (tmp12 + tmp13) * Fix_0_541196100;
            block[offset + 2] = Descale(z1 + tmp13 * Fix_0_765366865, ConstBits - Pass1Bits);
            block[offset + 6] = Descale(z1 - tmp12 * Fix_1_847759065, ConstBits - Pass1Bits);

            // 奇数部分
            z1 = tmp4 + tmp7;
            var z2 = tmp5 + tmp6;
            var z3 = tmp4 + tmp6;
            var z4 = tmp5 + tmp7;
            var z5 = (z3 + z4) * Fix_1_175875602;

            tmp4 *= Fix_0_298631336;
            tmp5 *= Fix_2_053119869;
            tmp6 *= Fix_3_072711026;
            tmp7 *= Fix_1_501321110;
            z1 *= -Fix_0_899976223;
            z2 *= -Fix_2_562915447;
            z3 *= -Fix_1_961570560;
            z4 *= -Fix_0_390180644;

            z3 += z5;
            z4 += z5;

            block[offset + 7] = Descale(tmp4 + z1 + z3, ConstBits - Pass1Bits);
            block[offset + 5] = Descale(tmp5 + z2 + z4, ConstBits - Pass1Bits);
            block[offset + 3] = Descale(tmp6 + z2 + z3, ConstBits - Pass1Bits);
            block[offset + 1] = Descale(tmp7 + z1 + z4, ConstBits - Pass1Bits);
        }

        // 第二遍：按列，输出为真实 DCT 的 8 倍（与 libjpeg 的量化步长对齐）
        for (var column = 0; column < 8; column++)
        {
            var tmp0 = block[column] + block[56 + column];
            var tmp7 = block[column] - block[56 + column];
            var tmp1 = block[8 + column] + block[48 + column];
            var tmp6 = block[8 + column] - block[48 + column];
            var tmp2 = block[16 + column] + block[40 + column];
            var tmp5 = block[16 + column] - block[40 + column];
            var tmp3 = block[24 + column] + block[32 + column];
            var tmp4 = block[24 + column] - block[32 + column];

            var tmp10 = tmp0 + tmp3;
            var tmp13 = tmp0 - tmp3;
            var tmp11 = tmp1 + tmp2;
            var tmp12 = tmp1 - tmp2;

            block[column] = Descale(tmp10 + tmp11, Pass1Bits);
            block[32 + column] = Descale(tmp10 - tmp11, Pass1Bits);

            var z1 = (tmp12 + tmp13) * Fix_0_541196100;
            block[16 + column] = Descale(z1 + tmp13 * Fix_0_765366865, ConstBits + Pass1Bits);
            block[48 + column] = Descale(z1 - tmp12 * Fix_1_847759065, ConstBits + Pass1Bits);

            z1 = tmp4 + tmp7;
            var z2 = tmp5 + tmp6;
            var z3 = tmp4 + tmp6;
            var z4 = tmp5 + tmp7;
            var z5 = (z3 + z4) * Fix_1_175875602;

            tmp4 *= Fix_0_298631336;
            tmp5 *= Fix_2_053119869;
            tmp6 *= Fix_3_072711026;
            tmp7 *= Fix_1_501321110;
            z1 *= -Fix_0_899976223;
            z2 *= -Fix_2_562915447;
            z3 *= -Fix_1_961570560;
            z4 *= -Fix_0_390180644;

            z3 += z5;
            z4 += z5;

            block[56 + column] = Descale(tmp4 + z1 + z3, ConstBits + Pass1Bits);
            block[40 + column] = Descale(tmp5 + z2 + z4, ConstBits + Pass1Bits);
            block[24 + column] = Descale(tmp6 + z2 + z3, ConstBits + Pass1Bits);
            block[8 + column] = Descale(tmp7 + z1 + z4, ConstBits + Pass1Bits);
        }
    }

    /// <summary>反向 DCT，把 8x8 系数写入单通道平面</summary>
    /// <remarks>
    /// 采用 jpeg-6b jidctint 的 13 位定点 AAN 算法；系数与平面都走指针访问，去掉跨度索引的边界检查。
    /// 输出与浮点实现相差不超过 1 级。
    /// </remarks>
    public static unsafe void Inverse(ReadOnlySpan<Int32> coefficients, Byte[] plane, Int32 planeWidth, Int32 planeHeight, Int32 blockX, Int32 blockY)    {
        const Int32 ConstBits = 13;
        const Int32 Pass1Bits = 2;

        var originX = blockX * 8;
        var originY = blockY * 8;
        if (originX >= planeWidth || originY >= planeHeight) return;

        var maxX = Math.Min(8, planeWidth - originX);
        var maxY = Math.Min(8, planeHeight - originY);

        var workspace = stackalloc Int32[64];

        fixed (Byte* planePtr = plane)
        fixed (Int32* coefPtr = &MemoryMarshal.GetReference(coefficients))
        {
#if NET8_0_OR_GREATER
            if (Vector256.IsHardwareAccelerated)
                InverseColumnsVector(coefPtr, workspace);
            else
#endif
            {
                // 第一遍：按列做一维 IDCT
                for (var column = 0; column < 8; column++)
                {
                    var src = coefPtr + column;
                    var work = workspace + column;

                if (src[8] == 0 && src[16] == 0 && src[24] == 0 && src[32] == 0 && src[40] == 0 && src[48] == 0 && src[56] == 0)
                {
                    var dc = src[0] << Pass1Bits;
                    for (var row = 0; row < 8; row++) work[row * 8] = dc;
                    continue;
                }

                // 偶数部分
                var z2 = src[16];
                var z3 = src[48];
                var z1 = (z2 + z3) * Fix_0_541196100;
                var tmp2 = z1 - z3 * Fix_1_847759065;
                var tmp3 = z1 + z2 * Fix_0_765366865;

                z2 = src[0];
                z3 = src[32];
                var tmp0 = (z2 + z3) << ConstBits;
                var tmp1 = (z2 - z3) << ConstBits;

                var tmp10 = tmp0 + tmp3;
                var tmp13 = tmp0 - tmp3;
                var tmp11 = tmp1 + tmp2;
                var tmp12 = tmp1 - tmp2;

                // 奇数部分
                tmp0 = src[56];
                tmp1 = src[40];
                tmp2 = src[24];
                tmp3 = src[8];

                z1 = tmp0 + tmp3;
                z2 = tmp1 + tmp2;
                z3 = tmp0 + tmp2;
                var z4 = tmp1 + tmp3;
                var z5 = (z3 + z4) * Fix_1_175875602;

                tmp0 *= Fix_0_298631336;
                tmp1 *= Fix_2_053119869;
                tmp2 *= Fix_3_072711026;
                tmp3 *= Fix_1_501321110;
                z1 *= -Fix_0_899976223;
                z2 *= -Fix_2_562915447;
                z3 *= -Fix_1_961570560;
                z4 *= -Fix_0_390180644;

                z3 += z5;
                z4 += z5;

                tmp0 += z1 + z3;
                tmp1 += z2 + z4;
                tmp2 += z2 + z3;
                tmp3 += z1 + z4;

                work[0] = Descale(tmp10 + tmp3, ConstBits - Pass1Bits);
                work[56] = Descale(tmp10 - tmp3, ConstBits - Pass1Bits);
                work[8] = Descale(tmp11 + tmp2, ConstBits - Pass1Bits);
                work[48] = Descale(tmp11 - tmp2, ConstBits - Pass1Bits);
                work[16] = Descale(tmp12 + tmp1, ConstBits - Pass1Bits);
                work[40] = Descale(tmp12 - tmp1, ConstBits - Pass1Bits);
                work[24] = Descale(tmp13 + tmp0, ConstBits - Pass1Bits);
                work[32] = Descale(tmp13 - tmp0, ConstBits - Pass1Bits);
                }
            }

            // 第二遍：按行做一维 IDCT 并写入平面
            const Int32 shift = ConstBits + Pass1Bits + 3;
#if NET8_0_OR_GREATER
            if (maxX == 8 && maxY == 8 && Vector256.IsHardwareAccelerated)
            {
                InverseRowsVector(workspace, planePtr, planeWidth, originX, originY);
                return;
            }
#endif
            for (var row = 0; row < 8; row++)
            {
                var src = workspace + row * 8;
                var finished = row < maxY;

                if (src[1] == 0 && src[2] == 0 && src[3] == 0 && src[4] == 0 && src[5] == 0 && src[6] == 0 && src[7] == 0)
                {
                    if (!finished) continue;

                    var dc = (Byte)ClampSample(Descale(src[0], Pass1Bits + 3));
                    var dst = planePtr + (originY + row) * planeWidth + originX;
                    for (var x = 0; x < maxX; x++) dst[x] = dc;
                    continue;
                }

                var z2 = src[2];
                var z3 = src[6];
                var z1 = (z2 + z3) * Fix_0_541196100;
                var tmp2 = z1 - z3 * Fix_1_847759065;
                var tmp3 = z1 + z2 * Fix_0_765366865;

                z2 = src[0];
                z3 = src[4];
                var tmp0 = (z2 + z3) << ConstBits;
                var tmp1 = (z2 - z3) << ConstBits;

                var tmp10 = tmp0 + tmp3;
                var tmp13 = tmp0 - tmp3;
                var tmp11 = tmp1 + tmp2;
                var tmp12 = tmp1 - tmp2;

                tmp0 = src[7];
                tmp1 = src[5];
                tmp2 = src[3];
                tmp3 = src[1];

                z1 = tmp0 + tmp3;
                z2 = tmp1 + tmp2;
                z3 = tmp0 + tmp2;
                var z4 = tmp1 + tmp3;
                var z5 = (z3 + z4) * Fix_1_175875602;

                tmp0 *= Fix_0_298631336;
                tmp1 *= Fix_2_053119869;
                tmp2 *= Fix_3_072711026;
                tmp3 *= Fix_1_501321110;
                z1 *= -Fix_0_899976223;
                z2 *= -Fix_2_562915447;
                z3 *= -Fix_1_961570560;
                z4 *= -Fix_0_390180644;

                z3 += z5;
                z4 += z5;

                tmp0 += z1 + z3;
                tmp1 += z2 + z4;
                tmp2 += z2 + z3;
                tmp3 += z1 + z4;

                var v0 = ClampSample(Descale(tmp10 + tmp3, shift));
                var v1 = ClampSample(Descale(tmp11 + tmp2, shift));
                var v2 = ClampSample(Descale(tmp12 + tmp1, shift));
                var v3 = ClampSample(Descale(tmp13 + tmp0, shift));
                var v4 = ClampSample(Descale(tmp13 - tmp0, shift));
                var v5 = ClampSample(Descale(tmp12 - tmp1, shift));
                var v6 = ClampSample(Descale(tmp11 - tmp2, shift));
                var v7 = ClampSample(Descale(tmp10 - tmp3, shift));

                if (!finished) continue;

                var rowStart = planePtr + (originY + row) * planeWidth + originX;
                if (maxX == 8)
                {
                    // 满块时把 8 个像素打包成 64 位一次写入
                    var packed = (UInt64)(Byte)v0
                        | ((UInt64)(Byte)v1 << 8)
                        | ((UInt64)(Byte)v2 << 16)
                        | ((UInt64)(Byte)v3 << 24)
                        | ((UInt64)(Byte)v4 << 32)
                        | ((UInt64)(Byte)v5 << 40)
                        | ((UInt64)(Byte)v6 << 48)
                        | ((UInt64)(Byte)v7 << 56);
                    Unsafe.WriteUnaligned(rowStart, packed);
                    continue;
                }

                rowStart[0] = (Byte)v0;
                if (maxX > 1) rowStart[1] = (Byte)v1;
                if (maxX > 2) rowStart[2] = (Byte)v2;
                if (maxX > 3) rowStart[3] = (Byte)v3;
                if (maxX > 4) rowStart[4] = (Byte)v4;
                if (maxX > 5) rowStart[5] = (Byte)v5;
                if (maxX > 6) rowStart[6] = (Byte)v6;
                if (maxX > 7) rowStart[7] = (Byte)v7;
            }
        }
    }
#if NET8_0_OR_GREATER
    /// <summary>正向 DCT 的向量化实现：先转置让行变换变成逐通道并行，再转置回行序做列变换</summary>
    /// <remarks>算术与标量版完全一致（同样的定点系数、同样的移位与舍入），编码结果逐字节相同。</remarks>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static unsafe void ForwardVector(Int32* block)
    {
        var v0 = Vector256.LoadUnsafe(ref *(block + 0));
        var v1 = Vector256.LoadUnsafe(ref *(block + 8));
        var v2 = Vector256.LoadUnsafe(ref *(block + 16));
        var v3 = Vector256.LoadUnsafe(ref *(block + 24));
        var v4 = Vector256.LoadUnsafe(ref *(block + 32));
        var v5 = Vector256.LoadUnsafe(ref *(block + 40));
        var v6 = Vector256.LoadUnsafe(ref *(block + 48));
        var v7 = Vector256.LoadUnsafe(ref *(block + 56));

        // 行变换：转置后每个向量的通道对应同一列，蝶形运算即逐行独立进行
        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7);
        ForwardPass(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, 13 - 2, false);
        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7);

        // 列变换：数据已回到行序，逐通道并行即按列变换
        ForwardPass(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, 13 + 2, true);

        Vector256.StoreUnsafe(v0, ref *(block + 0));
        Vector256.StoreUnsafe(v1, ref *(block + 8));
        Vector256.StoreUnsafe(v2, ref *(block + 16));
        Vector256.StoreUnsafe(v3, ref *(block + 24));
        Vector256.StoreUnsafe(v4, ref *(block + 32));
        Vector256.StoreUnsafe(v5, ref *(block + 40));
        Vector256.StoreUnsafe(v6, ref *(block + 48));
        Vector256.StoreUnsafe(v7, ref *(block + 56));
    }

    /// <summary>一趟 8 点正向蝶形：second 为 true 时按列变换的移位规则</summary>
    private static void ForwardPass(ref Vector256<Int32> v0, ref Vector256<Int32> v1, ref Vector256<Int32> v2, ref Vector256<Int32> v3, ref Vector256<Int32> v4, ref Vector256<Int32> v5, ref Vector256<Int32> v6, ref Vector256<Int32> v7, Int32 shift, Boolean second)
    {
        var tmp0 = v0 + v7;
        var tmp7 = v0 - v7;
        var tmp1 = v1 + v6;
        var tmp6 = v1 - v6;
        var tmp2 = v2 + v5;
        var tmp5 = v2 - v5;
        var tmp3 = v3 + v4;
        var tmp4 = v3 - v4;

        var tmp10 = tmp0 + tmp3;
        var tmp13 = tmp0 - tmp3;
        var tmp11 = tmp1 + tmp2;
        var tmp12 = tmp1 - tmp2;

        // 偶数部分：第一遍保留 2 位小数，第二遍右移 2 位收回
        Vector256<Int32> r0, r4;
        var round = Vector256.Create(1 << (shift - 1));
        if (second)
        {
            var passBits = Vector256.Create(2);
            r0 = Vector256.ShiftRightArithmetic(tmp10 + tmp11 + passBits, 2);
            r4 = Vector256.ShiftRightArithmetic(tmp10 - tmp11 + passBits, 2);
        }
        else
        {
            r0 = Vector256.ShiftLeft(tmp10 + tmp11, 2);
            r4 = Vector256.ShiftLeft(tmp10 - tmp11, 2);
        }

        var z1 = (tmp12 + tmp13) * Vector256.Create(Fix_0_541196100);
        var r2 = Vector256.ShiftRightArithmetic(z1 + tmp13 * Vector256.Create(Fix_0_765366865) + round, shift);
        var r6 = Vector256.ShiftRightArithmetic(z1 - tmp12 * Vector256.Create(Fix_1_847759065) + round, shift);

        var zz1 = tmp4 + tmp7;
        var zz2 = tmp5 + tmp6;
        var zz3 = tmp4 + tmp6;
        var zz4 = tmp5 + tmp7;
        var zz5 = (zz3 + zz4) * Vector256.Create(Fix_1_175875602);

        var o4 = tmp4 * Vector256.Create(Fix_0_298631336);
        var o5 = tmp5 * Vector256.Create(Fix_2_053119869);
        var o6 = tmp6 * Vector256.Create(Fix_3_072711026);
        var o7 = tmp7 * Vector256.Create(Fix_1_501321110);
        zz1 *= Vector256.Create(-Fix_0_899976223);
        zz2 *= Vector256.Create(-Fix_2_562915447);
        zz3 *= Vector256.Create(-Fix_1_961570560);
        zz4 *= Vector256.Create(-Fix_0_390180644);

        zz3 += zz5;
        zz4 += zz5;

        var r7 = Vector256.ShiftRightArithmetic(o4 + zz1 + zz3 + round, shift);
        var r5 = Vector256.ShiftRightArithmetic(o5 + zz2 + zz4 + round, shift);
        var r3 = Vector256.ShiftRightArithmetic(o6 + zz2 + zz3 + round, shift);
        var r1 = Vector256.ShiftRightArithmetic(o7 + zz1 + zz4 + round, shift);

        v0 = r0;
        v1 = r1;
        v2 = r2;
        v3 = r3;
        v4 = r4;
        v5 = r5;
        v6 = r6;
        v7 = r7;
    }

    /// <summary>第一遍的向量化实现：8 列同时做一维 IDCT，系数每行 8 个正好一个向量</summary>
    private static unsafe void InverseColumnsVector(Int32* coefPtr, Int32* workspace)
    {
        const Int32 ConstBits = 13;
        const Int32 Pass1Bits = 2;
        const Int32 shift = ConstBits - Pass1Bits;

        var v0 = Vector256.LoadUnsafe(ref *(coefPtr + 0));
        var v1 = Vector256.LoadUnsafe(ref *(coefPtr + 8));
        var v2 = Vector256.LoadUnsafe(ref *(coefPtr + 16));
        var v3 = Vector256.LoadUnsafe(ref *(coefPtr + 24));
        var v4 = Vector256.LoadUnsafe(ref *(coefPtr + 32));
        var v5 = Vector256.LoadUnsafe(ref *(coefPtr + 40));
        var v6 = Vector256.LoadUnsafe(ref *(coefPtr + 48));
        var v7 = Vector256.LoadUnsafe(ref *(coefPtr + 56));

        // 偶数部分
        var z1 = (v2 + v6) * Vector256.Create(Fix_0_541196100);
        var tmp2 = z1 - v6 * Vector256.Create(Fix_1_847759065);
        var tmp3 = z1 + v2 * Vector256.Create(Fix_0_765366865);

        var tmp0 = Vector256.ShiftLeft(v0 + v4, ConstBits);
        var tmp1 = Vector256.ShiftLeft(v0 - v4, ConstBits);

        var tmp10 = tmp0 + tmp3;
        var tmp13 = tmp0 - tmp3;
        var tmp11 = tmp1 + tmp2;
        var tmp12 = tmp1 - tmp2;

        // 奇数部分
        var o0 = v7;
        var o1 = v5;
        var o2 = v3;
        var o3 = v1;

        var zz1 = o0 + o3;
        var zz2 = o1 + o2;
        var zz3 = o0 + o2;
        var zz4 = o1 + o3;
        var zz5 = (zz3 + zz4) * Vector256.Create(Fix_1_175875602);

        o0 *= Vector256.Create(Fix_0_298631336);
        o1 *= Vector256.Create(Fix_2_053119869);
        o2 *= Vector256.Create(Fix_3_072711026);
        o3 *= Vector256.Create(Fix_1_501321110);
        zz1 *= Vector256.Create(-Fix_0_899976223);
        zz2 *= Vector256.Create(-Fix_2_562915447);
        zz3 *= Vector256.Create(-Fix_1_961570560);
        zz4 *= Vector256.Create(-Fix_0_390180644);

        zz3 += zz5;
        zz4 += zz5;

        o0 += zz1 + zz3;
        o1 += zz2 + zz4;
        o2 += zz2 + zz3;
        o3 += zz1 + zz4;

        var round = Vector256.Create(1 << (shift - 1));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp10 + o3 + round, shift), ref *(workspace + 0));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp10 - o3 + round, shift), ref *(workspace + 56));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp11 + o2 + round, shift), ref *(workspace + 8));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp11 - o2 + round, shift), ref *(workspace + 48));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp12 + o1 + round, shift), ref *(workspace + 16));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp12 - o1 + round, shift), ref *(workspace + 40));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp13 + o0 + round, shift), ref *(workspace + 24));
        Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(tmp13 - o0 + round, shift), ref *(workspace + 32));
    }

    /// <summary>第二遍的向量化实现：先转置使矢量通道对应 8 个输出行，再按列做一维 IDCT 并写回平面</summary>
    /// <remarks>
    /// 转置后每个向量是工作区的一列（通道即行号），所以逐列蝶形运算等价于“每行各自做横向 IDCT”，
    /// 结果再转置回行序，每行 8 个像素压成 64 位一次写入。只处理完整 8×8 块，边界块走标量路径。
    /// </remarks>
    private static unsafe void InverseRowsVector(Int32* workspace, Byte* planePtr, Int32 planeWidth, Int32 originX, Int32 originY)
    {
        const Int32 ConstBits = 13;
        const Int32 Pass1Bits = 2;
        const Int32 shift = ConstBits + Pass1Bits + 3;

        var v0 = Vector256.LoadUnsafe(ref *(workspace + 0));
        var v1 = Vector256.LoadUnsafe(ref *(workspace + 8));
        var v2 = Vector256.LoadUnsafe(ref *(workspace + 16));
        var v3 = Vector256.LoadUnsafe(ref *(workspace + 24));
        var v4 = Vector256.LoadUnsafe(ref *(workspace + 32));
        var v5 = Vector256.LoadUnsafe(ref *(workspace + 40));
        var v6 = Vector256.LoadUnsafe(ref *(workspace + 48));
        var v7 = Vector256.LoadUnsafe(ref *(workspace + 56));

        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7);

        var z1 = (v2 + v6) * Vector256.Create(Fix_0_541196100);
        var tmp2 = z1 - v6 * Vector256.Create(Fix_1_847759065);
        var tmp3 = z1 + v2 * Vector256.Create(Fix_0_765366865);

        var tmp0 = Vector256.ShiftLeft(v0 + v4, ConstBits);
        var tmp1 = Vector256.ShiftLeft(v0 - v4, ConstBits);

        var tmp10 = tmp0 + tmp3;
        var tmp13 = tmp0 - tmp3;
        var tmp11 = tmp1 + tmp2;
        var tmp12 = tmp1 - tmp2;

        var o0 = v7;
        var o1 = v5;
        var o2 = v3;
        var o3 = v1;

        var zz1 = o0 + o3;
        var zz2 = o1 + o2;
        var zz3 = o0 + o2;
        var zz4 = o1 + o3;
        var zz5 = (zz3 + zz4) * Vector256.Create(Fix_1_175875602);

        o0 *= Vector256.Create(Fix_0_298631336);
        o1 *= Vector256.Create(Fix_2_053119869);
        o2 *= Vector256.Create(Fix_3_072711026);
        o3 *= Vector256.Create(Fix_1_501321110);
        zz1 *= Vector256.Create(-Fix_0_899976223);
        zz2 *= Vector256.Create(-Fix_2_562915447);
        zz3 *= Vector256.Create(-Fix_1_961570560);
        zz4 *= Vector256.Create(-Fix_0_390180644);

        zz3 += zz5;
        zz4 += zz5;

        o0 += zz1 + zz3;
        o1 += zz2 + zz4;
        o2 += zz2 + zz3;
        o3 += zz1 + zz4;

        // ClampSample 会先加 128（电平位移），向量路径保持一致；0~255 裁剪在 PackRow 收窄时完成
        var round = Vector256.Create(1 << (shift - 1));
        var level = Vector256.Create(128);

        v0 = Vector256.ShiftRightArithmetic(tmp10 + o3 + round, shift) + level;
        v1 = Vector256.ShiftRightArithmetic(tmp11 + o2 + round, shift) + level;
        v2 = Vector256.ShiftRightArithmetic(tmp12 + o1 + round, shift) + level;
        v3 = Vector256.ShiftRightArithmetic(tmp13 + o0 + round, shift) + level;
        v4 = Vector256.ShiftRightArithmetic(tmp13 - o0 + round, shift) + level;
        v5 = Vector256.ShiftRightArithmetic(tmp12 - o1 + round, shift) + level;
        v6 = Vector256.ShiftRightArithmetic(tmp11 - o2 + round, shift) + level;
        v7 = Vector256.ShiftRightArithmetic(tmp10 - o3 + round, shift) + level;

        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7);

        var rowStart = planePtr + originY * planeWidth + originX;
        WriteRow(rowStart, v0);
        WriteRow(rowStart + planeWidth, v1);
        WriteRow(rowStart + planeWidth * 2, v2);
        WriteRow(rowStart + planeWidth * 3, v3);
        WriteRow(rowStart + planeWidth * 4, v4);
        WriteRow(rowStart + planeWidth * 5, v5);
        WriteRow(rowStart + planeWidth * 6, v6);
        WriteRow(rowStart + planeWidth * 7, v7);
    }

    private static unsafe void WriteRow(Byte* target, Vector256<Int32> value)
    {
        // 8 个像素打包成一个 64 位值后整块写入，省掉 8 次单字节存储
        Unsafe.WriteUnaligned(target, PackRow(value));
    }

    /// <summary>8 个通道按两级饱和收窄打包成一个 64 位值</summary>
    private static UInt64 PackRow(Vector256<Int32> value)
    {
        // 先 32→16 位（含符号），16 位下裁到 0~255，再按无符号 16→8 位饱和收窄
        var words = Vector128.Narrow(value.GetLower(), value.GetUpper());
        words = Vector128.Max(Vector128.Min(words, Vector128.Create((Int16)255)), Vector128<Int16>.Zero);
        var bytes = Vector128.Narrow(words.AsUInt16(), words.AsUInt16());

        return bytes.AsUInt64().GetElement(0);
    }

    /// <summary>8×8 的 32 位整型矩阵转置，每行一个向量</summary>
    private static void Transpose8x8(ref Vector256<Int32> v0, ref Vector256<Int32> v1, ref Vector256<Int32> v2, ref Vector256<Int32> v3, ref Vector256<Int32> v4, ref Vector256<Int32> v5, ref Vector256<Int32> v6, ref Vector256<Int32> v7)
    {
        var t0 = Avx2.UnpackLow(v0, v1);
        var t1 = Avx2.UnpackHigh(v0, v1);
        var t2 = Avx2.UnpackLow(v2, v3);
        var t3 = Avx2.UnpackHigh(v2, v3);
        var t4 = Avx2.UnpackLow(v4, v5);
        var t5 = Avx2.UnpackHigh(v4, v5);
        var t6 = Avx2.UnpackLow(v6, v7);
        var t7 = Avx2.UnpackHigh(v6, v7);

        var s0 = Avx2.UnpackLow(t0.AsInt64(), t2.AsInt64()).AsInt32();
        var s1 = Avx2.UnpackHigh(t0.AsInt64(), t2.AsInt64()).AsInt32();
        var s2 = Avx2.UnpackLow(t1.AsInt64(), t3.AsInt64()).AsInt32();
        var s3 = Avx2.UnpackHigh(t1.AsInt64(), t3.AsInt64()).AsInt32();
        var s4 = Avx2.UnpackLow(t4.AsInt64(), t6.AsInt64()).AsInt32();
        var s5 = Avx2.UnpackHigh(t4.AsInt64(), t6.AsInt64()).AsInt32();
        var s6 = Avx2.UnpackLow(t5.AsInt64(), t7.AsInt64()).AsInt32();
        var s7 = Avx2.UnpackHigh(t5.AsInt64(), t7.AsInt64()).AsInt32();

        v0 = Avx2.Permute2x128(s0, s4, 0x20);
        v1 = Avx2.Permute2x128(s1, s5, 0x20);
        v2 = Avx2.Permute2x128(s2, s6, 0x20);
        v3 = Avx2.Permute2x128(s3, s7, 0x20);
        v4 = Avx2.Permute2x128(s0, s4, 0x31);
        v5 = Avx2.Permute2x128(s1, s5, 0x31);
        v6 = Avx2.Permute2x128(s2, s6, 0x31);
        v7 = Avx2.Permute2x128(s3, s7, 0x31);
    }
#endif

    private const Int32 Fix_0_298631336 = 2446;    private const Int32 Fix_0_390180644 = 3196;
    private const Int32 Fix_0_541196100 = 4433;
    private const Int32 Fix_0_765366865 = 6270;
    private const Int32 Fix_0_899976223 = 7373;
    private const Int32 Fix_1_175875602 = 9633;
    private const Int32 Fix_1_501321110 = 12299;
    private const Int32 Fix_1_847759065 = 15137;
    private const Int32 Fix_1_961570560 = 16069;
    private const Int32 Fix_2_053119869 = 16819;
    private const Int32 Fix_2_562915447 = 20995;
    private const Int32 Fix_3_072711026 = 25172;

    private static Int32 Descale(Int32 value, Int32 shift) => (value + (1 << (shift - 1))) >> shift;

    /// <summary>分支无关的限幅：先抬升 128 再夹到 0~255，避免渐变图上分支预测失败</summary>
    private static Int32 ClampSample(Int32 value)
    {
        value += 128;
        value &= ~(value >> 31);
        var mask = (255 - value) >> 31;

        return (value & ~mask) | (255 & mask);
    }

}

