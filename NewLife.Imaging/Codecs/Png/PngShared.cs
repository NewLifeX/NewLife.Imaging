using System.Buffers;
using System.IO.Compression;
using System.Text;

namespace NewLife.Imaging.Codecs.Png;

/// <summary>PNG 公共辅助：签名、块读写、zlib 压缩与校验</summary>
internal static class PngShared
{
    /// <summary>PNG 文件签名</summary>
    public static readonly Byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    private static readonly Byte[] _ihdrType = [(Byte)'I', (Byte)'H', (Byte)'D', (Byte)'R'];
    private static readonly Byte[] _idatType = [(Byte)'I', (Byte)'D', (Byte)'A', (Byte)'T'];
    private static readonly Byte[] _iendType = [(Byte)'I', (Byte)'E', (Byte)'N', (Byte)'D'];

    /// <summary>IHDR 块类型</summary>
    public static ReadOnlySpan<Byte> IhdrType => _ihdrType;

    /// <summary>IDAT 块类型</summary>
    public static ReadOnlySpan<Byte> IdatType => _idatType;

    /// <summary>IEND 块类型</summary>
    public static ReadOnlySpan<Byte> IendType => _iendType;

    /// <summary>判断数据是否以 PNG 签名开头</summary>
    public static Boolean HasSignature(ReadOnlySpan<Byte> data)
    {
        if (data.Length < Signature.Length) return false;

        for (var i = 0; i < Signature.Length; i++)
        {
            if (data[i] != Signature[i]) return false;
        }

        return true;
    }

    #region 大缓冲池
    // ArrayPool.Shared 的上限约 1 MB，PNG 解压缓冲动辄数 MB，会每次新分配；这里单独池化常见大图尺寸
    private static readonly ArrayPool<Byte> _largePool = ArrayPool<Byte>.Create(64 * 1024 * 1024, 6);

    /// <summary>租用解压缓冲，大于 1 MB 时走独立大缓冲池</summary>
    public static Byte[] RentLarge(Int32 size) => size > 1024 * 1024 ? _largePool.Rent(size) : ArrayPool<Byte>.Shared.Rent(size);

    /// <summary>归还解压缓冲</summary>
    public static void ReturnLarge(Byte[] buffer)
    {
        if (buffer == null) return;

        if (buffer.Length > 1024 * 1024)
            _largePool.Return(buffer);
        else
            ArrayPool<Byte>.Shared.Return(buffer);
    }
    #endregion

    /// <summary>读取大端 32 位无符号整数</summary>
    public static UInt32 ReadBE32(ReadOnlySpan<Byte> data, Int32 offset) =>
        (UInt32)(data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3]);

    /// <summary>读取大端 32 位有符号整数</summary>
    public static Int32 ReadInt32BE(ReadOnlySpan<Byte> data, Int32 offset) => (Int32)ReadBE32(data, offset);

    /// <summary>写入大端 32 位无符号整数</summary>
    public static void WriteBE32(Stream stream, UInt32 value)
    {
        stream.WriteByte((Byte)(value >> 24));
        stream.WriteByte((Byte)(value >> 16));
        stream.WriteByte((Byte)(value >> 8));
        stream.WriteByte((Byte)value);
    }

    /// <summary>写入 PNG 块：长度 + 类型 + 数据 + CRC</summary>
    public static void WriteChunk(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> type, ReadOnlySpan<Byte> data)
    {
        var length = data.Length;
        var span = writer.GetSpan(12 + length);

        span[0] = (Byte)(length >> 24);
        span[1] = (Byte)(length >> 16);
        span[2] = (Byte)(length >> 8);
        span[3] = (Byte)length;
        type.CopyTo(span[4..8]);
        data.CopyTo(span[8..]);

        var crc = Crc32(type, data);
        span[8 + length] = (Byte)(crc >> 24);
        span[9 + length] = (Byte)(crc >> 16);
        span[10 + length] = (Byte)(crc >> 8);
        span[11 + length] = (Byte)crc;

        writer.Advance(12 + length);
    }

    /// <summary>读取一个 PNG 块</summary>
    /// <param name="data">完整 PNG 数据</param>
    /// <param name="offset">当前偏移，读取后移动到下一块</param>
    /// <param name="type">块类型</param>
    /// <param name="payload">块数据</param>
    /// <returns>读取成功时返回 true；数据不足时返回 false</returns>
    public static Boolean TryReadChunk(ReadOnlySpan<Byte> data, ref Int32 offset, out String type, out Byte[] payload)
    {
        type = null;
        payload = null;

        if (offset < 0 || offset + 12 > data.Length) return false;

        var length = ReadInt32BE(data, offset);
        if (length < 0 || offset + 12 + length > data.Length) return false;

        type = Encoding.ASCII.GetString(data.Slice(offset + 4, 4).ToArray());
        payload = data.Slice(offset + 8, length).ToArray();
        offset += 12 + length;

        return true;
    }

    /// <summary>读取块头与载荷，载荷以只读跨度返回，不做拷贝</summary>
    /// <param name="data">PNG 数据</param>
    /// <param name="offset">当前偏移，返回时指向下一块</param>
    /// <param name="type">块类型</param>
    /// <param name="payload">载荷视图</param>
    /// <returns>是否读取成功</returns>
    public static Boolean TryReadChunkSpan(ReadOnlySpan<Byte> data, ref Int32 offset, out String type, out ReadOnlySpan<Byte> payload)
    {
        type = null;
        payload = default;

        if (offset < 0 || offset + 12 > data.Length) return false;

        var length = ReadInt32BE(data, offset);
        if (length < 0 || offset + 12 + length > data.Length) return false;

        type = Encoding.ASCII.GetString(data.Slice(offset + 4, 4).ToArray());
        payload = data.Slice(offset + 8, length);
        offset += 12 + length;

        return true;
    }

    /// <summary>解压 PNG 的 zlib 数据流到指定缓冲区</summary>
    /// <param name="data">zlib 数据</param>
    /// <param name="dest">解压目标缓冲区，长度必须等于期望的解压长度</param>
    /// <returns>实际解压字节数，等于缓冲区长度</returns>
    public static Int32 InflateZlib(ReadOnlySpan<Byte> data, Span<Byte> dest)
    {
        if (data.Length < 6) throw new InvalidDataException("The PNG zlib stream is truncated.");
        ValidateZlibHeader(data);

#if NET8_0_OR_GREATER
        // 输入跨度可能来自任意缓冲区，复制一次到池化数组后交给 ZLibStream，成本约几十微秒
        var buffer = ArrayPool<Byte>.Shared.Rent(data.Length);
        try
        {
            data.CopyTo(buffer);

            return InflateZlibCore(new ReadOnlyMemory<Byte>(buffer, 0, data.Length), dest);
        }
        finally
        {
            ArrayPool<Byte>.Shared.Return(buffer);
        }
#else
        var total = new ZlibInflate().Run(data.Slice(0, data.Length - 4), dest);
        if (total < dest.Length) throw new InvalidDataException("The PNG pixel stream is shorter than expected.");

        var expectedAdler = ReadBE32(data, data.Length - 4);
        if (Adler32(dest.Slice(0, total)) != expectedAdler) throw new InvalidDataException("The PNG zlib checksum does not match.");

        return total;
#endif
    }

    /// <summary>解压原始 deflate 数据流（不含 zlib 头，也不做 Adler-32 校验）</summary>
    /// <param name="data">原始 deflate 数据</param>
    /// <param name="dest">解压目标缓冲区</param>
    /// <returns>实际解压字节数</returns>
    public static Int32 InflateRaw(ReadOnlySpan<Byte> data, Span<Byte> dest)
    {
#if NET8_0_OR_GREATER
        var buffer = ArrayPool<Byte>.Shared.Rent(data.Length);
        try
        {
            data.CopyTo(buffer);

            return InflateRawCore(new ReadOnlyMemory<Byte>(buffer, 0, data.Length), dest);
        }
        finally
        {
            ArrayPool<Byte>.Shared.Return(buffer);
        }
#else
        return new ZlibInflate().Run(data, dest, true);
#endif
    }

#if NET8_0_OR_GREATER
    // .NET 8+ 的 ZLibStream 内部是原生 zlib-ng，实测比托管 inflate 快约一倍，且顺带校验 Adler-32
    private static Int32 InflateZlibCore(ReadOnlyMemory<Byte> data, Span<Byte> dest)
    {
        try
        {
            using var input = new ReadOnlySpanStream(data);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);

            zlib.ReadExactly(dest);
            if (zlib.ReadByte() >= 0) throw new InvalidDataException("The PNG pixel stream is longer than expected.");
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("The PNG pixel stream is shorter than expected.", ex);
        }

        return dest.Length;
    }

    private static Int32 InflateRawCore(ReadOnlyMemory<Byte> data, Span<Byte> dest)
    {
        try
        {
            using var input = new ReadOnlySpanStream(data);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress, true);

            deflate.ReadExactly(dest);
            if (deflate.ReadByte() >= 0) throw new InvalidDataException("The deflate stream is longer than expected.");
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("The deflate stream is shorter than expected.", ex);
        }

        return dest.Length;
    }

    /// <summary>只读内存的流包装，避免为解压再复制一份压缩数据</summary>
    private sealed class ReadOnlySpanStream(ReadOnlyMemory<Byte> data) : Stream
    {
        private Int32 _position;

        public override Boolean CanRead => true;

        public override Boolean CanSeek => false;

        public override Boolean CanWrite => false;

        public override Int64 Length => data.Length;

        public override Int64 Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override Int32 Read(Span<Byte> buffer)
        {
            var count = Math.Min(buffer.Length, data.Length - _position);
            if (count <= 0) return 0;

            data.Span.Slice(_position, count).CopyTo(buffer);
            _position += count;

            return count;
        }

        public override Int32 Read(Byte[] buffer, Int32 offset, Int32 count) => Read(buffer.AsSpan(offset, count));

        public override void Flush() { }

        public override Int64 Seek(Int64 offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(Int64 value) => throw new NotSupportedException();

        public override void Write(Byte[] buffer, Int32 offset, Int32 count) => throw new NotSupportedException();
    }
#endif

    private static void ValidateZlibHeader(ReadOnlySpan<Byte> data)
    {
        var cmf = data[0];
        var flg = data[1];
        if ((cmf & 0x0F) != 8) throw new InvalidDataException("Unsupported PNG compression method.");
        if (((cmf << 8) | flg) % 31 != 0) throw new InvalidDataException("Invalid PNG zlib header.");
        if ((flg & 0x20) != 0) throw new InvalidDataException("PNG zlib preset dictionaries are not supported.");
    }

    /// <summary>解压 PNG 的 zlib 数据流</summary>
    /// <param name="data">zlib 数据</param>
    /// <param name="expectedSize">期望的解压后长度，小于等于 0 时不校验</param>
    public static Byte[] DecompressZlib(ReadOnlySpan<Byte> data, Int32 expectedSize)
    {
        if (data.Length < 6) throw new InvalidDataException("The PNG zlib stream is truncated.");
        ValidateZlibHeader(data);

        var compressed = data.Slice(2, data.Length - 6).ToArray();
        using var input = new MemoryStream(compressed, false);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream(expectedSize > 0 ? expectedSize : 0);
        deflate.CopyTo(output);

        var bytes = output.ToArray();
        if (expectedSize > 0 && bytes.Length < expectedSize)
            throw new InvalidDataException("The PNG pixel stream is shorter than expected.");

        var expectedAdler = ReadBE32(data, data.Length - 4);
        if (Adler32(bytes) != expectedAdler) throw new InvalidDataException("The PNG zlib checksum does not match.");

        return bytes;
    }

    /// <summary>压缩为 zlib 数据流</summary>
    public static Byte[] CompressZlib(ReadOnlySpan<Byte> data)
    {
        using var output = new CodecBufferWriter(data.Length / 4 + 1024);
        output.WriteByte(0x78);
        output.WriteByte(0x9C);

        using (var deflate = new DeflateStream(new BufferWriterStream(output), CompressionLevel.Optimal, true))
        {
            StreamCompat.Write(deflate, data);
        }

        var adler = Adler32(data);
        var tail = output.GetSpan(4);
        tail[0] = (Byte)(adler >> 24);
        tail[1] = (Byte)(adler >> 16);
        tail[2] = (Byte)(adler >> 8);
        tail[3] = (Byte)adler;
        output.Advance(4);

        return output.ToArray();
    }

    /// <summary>计算 Adler-32 校验</summary>
    public static UInt32 Adler32(ReadOnlySpan<Byte> data) => Adler32Update(1, data);

    /// <summary>增量累加 Adler-32 校验</summary>
    /// <param name="adler">上一段数据的校验值，首段传 1</param>
    /// <param name="data">本段数据</param>
    /// <returns>累加后的校验值</returns>
    public static UInt32 Adler32Update(UInt32 adler, ReadOnlySpan<Byte> data)
    {
        const UInt32 Mod = 65521;

        var a = adler & 0xFFFF;
        var b = adler >> 16;

        var offset = 0;
        while (offset < data.Length)
        {
            var n = Math.Min(5552, data.Length - offset);
            var i = 0;

            // 16 路展开，减少循环开销与取模次数
            while (i + 16 <= n)
            {
                a += data[offset + i]; b += a;
                a += data[offset + i + 1]; b += a;
                a += data[offset + i + 2]; b += a;
                a += data[offset + i + 3]; b += a;
                a += data[offset + i + 4]; b += a;
                a += data[offset + i + 5]; b += a;
                a += data[offset + i + 6]; b += a;
                a += data[offset + i + 7]; b += a;
                a += data[offset + i + 8]; b += a;
                a += data[offset + i + 9]; b += a;
                a += data[offset + i + 10]; b += a;
                a += data[offset + i + 11]; b += a;
                a += data[offset + i + 12]; b += a;
                a += data[offset + i + 13]; b += a;
                a += data[offset + i + 14]; b += a;
                a += data[offset + i + 15]; b += a;
                i += 16;
            }

            for (; i < n; i++)
            {
                a += data[offset + i];
                b += a;
            }

            a %= Mod;
            b %= Mod;
            offset += n;
        }

        return (b << 16) | a;
    }

    /// <summary>计算 CRC-32（PNG 块校验）</summary>
    public static UInt32 Crc32(ReadOnlySpan<Byte> type, ReadOnlySpan<Byte> data)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < type.Length; i++)
        {
            crc = _crcTable[(crc ^ type[i]) & 0xFF] ^ (crc >> 8);
        }

        return Crc32Update(crc, data) ^ 0xFFFFFFFFu;
    }

    private static UInt32 Crc32Update(UInt32 crc, ReadOnlySpan<Byte> data)
    {
        var i = 0;

        // 一次处理 8 字节，比逐字节查表快 5 到 8 倍
        for (; i + 8 <= data.Length; i += 8)
        {
            crc ^= (UInt32)(data[i] | data[i + 1] << 8 | data[i + 2] << 16 | data[i + 3] << 24);
            crc = _crcTable8[7 * 256 + (crc & 0xFF)] ^
                _crcTable8[6 * 256 + ((crc >> 8) & 0xFF)] ^
                _crcTable8[5 * 256 + ((crc >> 16) & 0xFF)] ^
                _crcTable8[4 * 256 + (crc >> 24)] ^
                _crcTable8[3 * 256 + data[i + 4]] ^
                _crcTable8[2 * 256 + data[i + 5]] ^
                _crcTable8[1 * 256 + data[i + 6]] ^
                _crcTable8[data[i + 7]];
        }

        for (; i < data.Length; i++)
        {
            crc = _crcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    /// <summary>Paeth 预测器</summary>
    public static Byte Paeth(Int32 a, Int32 b, Int32 c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return (Byte)a;
        if (pb <= pc) return (Byte)b;

        return (Byte)c;
    }

    private static readonly UInt32[] _crcTable = CreateCrcTable();
    private static readonly UInt32[] _crcTable8 = CreateCrcTable8();

    private static UInt32[] CreateCrcTable()
    {
        var table = new UInt32[256];
        for (var n = 0; n < 256; n++)
        {
            var c = (UInt32)n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) == 1 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }

        return table;
    }

    private static UInt32[] CreateCrcTable8()
    {
        var table = new UInt32[8 * 256];
        Array.Copy(_crcTable, 0, table, 0, 256);

        for (var slice = 1; slice < 8; slice++)
        {
            for (var n = 0; n < 256; n++)
            {
                var previous = table[(slice - 1) * 256 + n];
                table[slice * 256 + n] = (previous >> 8) ^ _crcTable[previous & 0xFF];
            }
        }

        return table;
    }
}
