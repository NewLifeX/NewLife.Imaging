using System.Buffers;

using NewLife.Imaging.Codecs.WebP;

namespace NewLife.Imaging.Codecs;

/// <summary>WebP 编解码器</summary>
/// <remarks>
/// 纯托管 VP8L 无损编码与解码；编码使用 Literal 模式，解码支持标准 VP8L 变换、LZ77、颜色缓存与多组 Huffman。
/// 同时支持 VP8 有损关键帧解码（帧内预测、WHT/DCT、环路滤波），动画支持 VP8X/ANIM/ANMF 容器与 VP8/VP8L 帧。
/// </remarks>
public sealed partial class WebPCodec : ImageCodec, IImageFrameDecoder, IImageFrameEncoder
{
    #region 属性
    /// <summary>编解码器名称</summary>
    public override String Name => "WebP";

    /// <summary>支持的扩展名列表</summary>
    public override IReadOnlyList<String> Extensions { get; } = ["webp"];

    /// <summary>能力标志</summary>
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Frames;
    #endregion

    #region 识别
    /// <summary>检查数据是否为可解码的 WebP</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>是 VP8/VP8L WebP 数据时返回 true</returns>
    public Boolean CanDecode(ReadOnlySpan<Byte> data) => WebPDecoder.IsLossless(data) || WebPDecoder.IsLossy(data) || WebPDecoder.IsAnimation(data);

    /// <summary>识别实际格式</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <param name="format">识别出的实际格式</param>
    /// <returns>可识别时返回 true</returns>
    public override Boolean TryDetectFormat(ReadOnlySpan<Byte> data, out String format)
    {
        if (WebPDecoder.IsLossless(data) || WebPDecoder.IsLossy(data) || WebPDecoder.IsAnimation(data))
        {
            format = "WEBP";
            return true;
        }

        format = null;
        return false;
    }
    #endregion

    #region 解码
    /// <summary>将 WebP 数据解码为图像帧</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="options">解码选项</param>
    /// <returns>解码得到的图像帧</returns>
    public override ImageFrame Decode(ReadOnlyMemory<Byte> data, ImageDecodeOptions options = null)
    {
        if (WebPDecoder.IsAnimation(data.Span))
        {
            var animation = WebPAnimation.Decode(data);
            return ApplyOptions(animation.Frames[0], options);
        }

        return ApplyOptions(WebPDecoder.Decode(data), options);
    }

    /// <summary>读取 WebP 文件头信息</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="info">解析得到的文件头信息</param>
    /// <returns>解析成功时返回 true</returns>
    public override Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        if (WebPDecoder.IsAnimation(data)) return WebPAnimation.TryReadInfo(data, out info);

        return WebPDecoder.TryReadInfo(data, out info);
    }

    /// <summary>读取 WebP 元数据</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="metadata">解析得到的元数据</param>
    /// <returns>是 WebP 数据时返回 true</returns>
    public override Boolean TryReadMetadata(ReadOnlySpan<Byte> data, out ImageMetadata metadata)
    {
        metadata = null;
        if (!WebPDecoder.IsLossless(data) && !WebPDecoder.IsLossy(data) && !WebPDecoder.IsAnimation(data)) return false;

        if (WebPDecoder.IsAnimation(data))
        {
            WebPAnimation.TryReadMetadata(data, out metadata);
        }
        metadata ??= new ImageMetadata();

        if (WebPDecoder.TryGetChunk(data, "ICCP", out var iccp)) metadata.IccProfile = iccp.ToArray();
        if (WebPDecoder.TryGetChunk(data, "EXIF", out var exif))
        {
            if (exif.Length >= 6 && exif[0] == 'E' && exif[1] == 'x' && exif[2] == 'i' && exif[3] == 'f' && exif[4] == 0 && exif[5] == 0) exif = exif.Slice(6);
            metadata.Exif = exif.ToArray();
        }
        if (WebPDecoder.TryGetChunk(data, "XMP ", out var xmp)) metadata.Xmp = xmp.ToArray();

        return true;
    }
    #endregion

    #region 编码
    /// <summary>将图像帧编码为 WebP Lossless 数据</summary>
    /// <param name="frame">图像帧，支持 Gray8/Rgb24/Bgr24/Rgba32/Bgra32</param>
    /// <param name="quality">编码质量，无损模式下无效</param>
    /// <returns>WebP 文件字节数组</returns>
    public Byte[] Encode(ImageFrame frame, Int32 quality = 90)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(EstimateCapacity(frame));
        Encode(frame, writer);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public override void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        // 只有 VP8L 无损编码一条路径，显式要求有损时直接报错，避免静默输出无损大文件
        if (options is WebpEncodeOptions { Lossless: false })
            throw new NotSupportedException("Lossy WebP encoding is not supported yet; use Lossless = true.");

        var width = frame.Width;
        var height = frame.Height;
        var pixelCount = width * height;

        var pool = ArrayPool<Byte>.Shared;
        var green = pool.Rent(pixelCount);
        var redGreen = pool.Rent(pixelCount);
        var blueGreen = pool.Rent(pixelCount);
        var alpha = pool.Rent(pixelCount);
        var row = pool.Rent(width * 4);
        try
        {
            // Subtract-Green 变换：R' = R - G，B' = B - G（按字节回绕），G' = G，A' = A
            for (var y = 0; y < height; y++)
            {
                ImageFrameRgb.ReadRowRgba(frame, y, row);

                var offset = y * width;
                for (var x = 0; x < width; x++)
                {
                    var i = x * 4;
                    var r = row[i];
                    var g = row[i + 1];
                    var b = row[i + 2];

                    green[offset + x] = g;
                    redGreen[offset + x] = (Byte)(r - g);
                    blueGreen[offset + x] = (Byte)(b - g);
                    alpha[offset + x] = row[i + 3];
                }
            }

            EncodePlanes(
                green.AsSpan(0, pixelCount),
                redGreen.AsSpan(0, pixelCount),
                blueGreen.AsSpan(0, pixelCount),
                alpha.AsSpan(0, pixelCount),
                width, height, writer, ImageEncoder.ApplyPreservePolicy(options?.Metadata, options));
        }
        finally
        {
            pool.Return(row);
            pool.Return(alpha);
            pool.Return(blueGreen);
            pool.Return(redGreen);
            pool.Return(green);
        }
    }

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var length = (Int64)frame.Width * frame.Height * 2 + 1024;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }

    private static void EncodePlanes(ReadOnlySpan<Byte> green, ReadOnlySpan<Byte> redGreen, ReadOnlySpan<Byte> blueGreen, ReadOnlySpan<Byte> alpha, Int32 width, Int32 height, IBufferWriter<Byte> writer, ImageMetadata metadata)
    {
        var pixelCount = width * height;

        // 绿色字母表 = 256 个字面量 + 24 个长度码 + 0 个缓存项，另外附加图像结束符 256
        var greenTree = BuildTree(green, 280, 256);
        var redTree = BuildTree(redGreen, 256, -1);
        var blueTree = BuildTree(blueGreen, 256, -1);
        var alphaTree = BuildTree(alpha, 256, -1);
        var distTree = BuildTree(default, 40, -1);

        using var vp8l = new CodecBufferWriter(pixelCount / 2 + 1024);
        using (var bw = new Vp8LBitWriter(vp8l))
        {
            // 5 字节头
            bw.WriteBits(0x2F, 8);                  // 签名
            bw.WriteBits((UInt32)(width - 1), 14);  // 宽度 - 1
            bw.WriteBits((UInt32)(height - 1), 14); // 高度 - 1
            bw.WriteBits(1, 1);                     // alpha hint
            bw.WriteBits(0, 3);                     // version

            // 变换链：Subtract-Green（类型 2），随后结束
            bw.WriteBits(1, 1);
            bw.WriteBits(2, 2); // Subtract-Green
            bw.WriteBits(0, 1);

            // 不使用颜色缓存
            bw.WriteBits(0, 1);

            // 单个 meta Huffman 组
            bw.WriteBits(0, 1);

            WritePrefixCode(bw, greenTree);
            WritePrefixCode(bw, redTree);
            WritePrefixCode(bw, blueTree);
            WritePrefixCode(bw, alphaTree);
            WritePrefixCode(bw, distTree);

            // 像素数据：每个像素依次写 Green/Red/Blue/Alpha
            for (var i = 0; i < pixelCount; i++)
            {
                WriteSymbol(bw, greenTree, green[i]);
                WriteSymbol(bw, redTree, redGreen[i]);
                WriteSymbol(bw, blueTree, blueGreen[i]);
                WriteSymbol(bw, alphaTree, alpha[i]);
            }

            // 图像结束符
            WriteSymbol(bw, greenTree, 256);

            bw.Flush();
        }

        // 组装 RIFF 容器，VP8L 负载长度为奇数时补一个填充字节
        var payload = vp8l.Length;
        var padded = (payload + 1) & ~1;

        using var extra = BuildMetadataChunks(metadata);
        var extended = extra != null && extra.Length > 0;
        var vp8xLength = extended ? 18 : 0;
        var extraLength = extra?.Length ?? 0;

        var header = writer.GetSpan(12);
        header[0] = (Byte)'R'; header[1] = (Byte)'I'; header[2] = (Byte)'F'; header[3] = (Byte)'F';
        WriteLE32(header, 4, 4 + vp8xLength + 8 + padded + extraLength);
        header[8] = (Byte)'W'; header[9] = (Byte)'E'; header[10] = (Byte)'B'; header[11] = (Byte)'P';
        writer.Advance(12);

        if (extended)
        {
            var extendedHeader = new Byte[18];
            extendedHeader[0] = (Byte)'V'; extendedHeader[1] = (Byte)'P'; extendedHeader[2] = (Byte)'8'; extendedHeader[3] = (Byte)'X';
            WriteLE32(extendedHeader, 4, 10);
            extendedHeader[8] = 0x10;
            if (metadata?.IccProfile is { Length: > 0 }) extendedHeader[8] |= 0x20;
            if (metadata?.Exif is { Length: > 0 }) extendedHeader[8] |= 0x08;
            if (metadata?.Xmp is { Length: > 0 }) extendedHeader[8] |= 0x04;
            WriteU24(extendedHeader, 12, width - 1);
            WriteU24(extendedHeader, 15, height - 1);
            writer.WriteBytes(extendedHeader);
        }

        var vp8lHeader = writer.GetSpan(8);
        vp8lHeader[0] = (Byte)'V'; vp8lHeader[1] = (Byte)'P'; vp8lHeader[2] = (Byte)'8'; vp8lHeader[3] = (Byte)'L';
        WriteLE32(vp8lHeader, 4, payload);
        writer.Advance(8);
        writer.WriteBytes(vp8l.WrittenSpan);
        if ((payload & 1) == 1) writer.WriteByteValue(0);
        if (extra != null) writer.WriteBytes(extra.WrittenSpan);
    }

    internal static CodecBufferWriter BuildMetadataChunks(ImageMetadata metadata)
    {
        if (metadata == null) return null;
        if ((metadata.IccProfile == null || metadata.IccProfile.Length == 0) &&
            (metadata.Exif == null || metadata.Exif.Length == 0) &&
            (metadata.Xmp == null || metadata.Xmp.Length == 0)) return null;

        var writer = new CodecBufferWriter();
        if (metadata.IccProfile is { Length: > 0 }) WriteChunk(writer, "ICCP", metadata.IccProfile);
        if (metadata.Exif is { Length: > 0 }) WriteChunk(writer, "EXIF", metadata.Exif);
        if (metadata.Xmp is { Length: > 0 }) WriteChunk(writer, "XMP ", metadata.Xmp);

        return writer;
    }

    internal static void WriteChunk(CodecBufferWriter writer, String id, Byte[] data)
    {
        var header = writer.GetSpan(8);
        header[0] = (Byte)id[0];
        header[1] = (Byte)id[1];
        header[2] = (Byte)id[2];
        header[3] = (Byte)id[3];
        WriteLE32(header, 4, data.Length);
        writer.Advance(8);
        writer.Write(data);
        if ((data.Length & 1) == 1) writer.WriteByte(0);
    }

    private static void WriteU24(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)value;
        buffer[offset + 1] = (Byte)(value >> 8);
        buffer[offset + 2] = (Byte)(value >> 16);
    }
    #endregion

    #region Huffman 编码
    /// <summary>码长码符号的读取顺序（VP8L 规范）</summary>
    private static readonly Byte[] _codeLengthCodeOrder = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    /// <summary>构建通道的 Huffman 码表</summary>
    private static HuffmanTree BuildTree(ReadOnlySpan<Byte> data, Int32 alphabetSize, Int32 eolSymbol)
    {
        var freq = new Int32[alphabetSize];
        if (!data.IsEmpty)
        {
            foreach (var b in data) freq[b]++;
        }

        if (eolSymbol >= 0 && eolSymbol < alphabetSize) freq[eolSymbol]++;

        var lengths = BuildCodeLengths(freq, 15);

        return new HuffmanTree(lengths, BuildCanonicalCodes(lengths));
    }

    /// <summary>根据频率表生成满足长度上限的完整 Huffman 码长表</summary>
    private static Int32[] BuildCodeLengths(Int32[] freq, Int32 maxBits)
    {
        var n = freq.Length;
        var lengths = new Int32[n];

        var symbols = new List<Int32>();
        for (var i = 0; i < n; i++)
        {
            if (freq[i] > 0) symbols.Add(i);
        }
        if (symbols.Count == 0) symbols.Add(0);

        // 至少两个符号，保证生成完整的码表
        if (symbols.Count == 1)
        {
            for (var i = 0; i < n; i++)
            {
                if (i == symbols[0] || freq[i] > 0) continue;

                freq[i] = 1;
                symbols.Add(i);
                break;
            }
        }

        var nodes = new List<HuffNode>();
        foreach (var s in symbols)
        {
            nodes.Add(new HuffNode { Weight = Math.Max(1, freq[s]), Symbols = [s] });
        }

        while (nodes.Count > 1)
        {
            nodes.Sort((a, b) => a.Weight != b.Weight ? a.Weight.CompareTo(b.Weight) : a.Symbols[0].CompareTo(b.Symbols[0]));

            var first = nodes[0];
            var second = nodes[1];
            nodes.RemoveRange(0, 2);

            foreach (var s in first.Symbols) lengths[s]++;
            foreach (var s in second.Symbols) lengths[s]++;

            var merged = new List<Int32>(first.Symbols);
            merged.AddRange(second.Symbols);
            nodes.Add(new HuffNode { Weight = first.Weight + second.Weight, Symbols = merged });
        }

        // 码长超限时退化为定长码，必要时补齐空符号以保持码表完整
        var maxLength = 0;
        foreach (var len in lengths)
        {
            if (len > maxLength) maxLength = len;
        }

        if (maxLength > maxBits)
        {
            var bits = 1;
            while ((1 << bits) < symbols.Count) bits++;

            Array.Clear(lengths, 0, n);
            foreach (var s in symbols)
            {
                lengths[s] = bits;
            }

            var padding = (1 << bits) - symbols.Count;
            for (var i = 0; i < n && padding > 0; i++)
            {
                if (lengths[i] != 0) continue;

                lengths[i] = bits;
                padding--;
            }
        }

        return lengths;
    }

    /// <summary>由码长表生成 Canonical Huffman 码字，并按位反转以便按低位优先写入</summary>
    private static Int32[] BuildCanonicalCodes(Int32[] lengths)
    {
        var maxLength = 0;
        foreach (var len in lengths)
        {
            if (len > maxLength) maxLength = len;
        }

        var counts = new Int32[maxLength + 1];
        foreach (var len in lengths)
        {
            if (len > 0) counts[len]++;
        }

        var nextCode = new Int32[maxLength + 1];
        var code = 0;
        for (var len = 1; len <= maxLength; len++)
        {
            code = (code + counts[len - 1]) << 1;
            nextCode[len] = code;
        }

        var codes = new Int32[lengths.Length];
        for (var s = 0; s < lengths.Length; s++)
        {
            var len = lengths[s];
            if (len > 0) codes[s] = ReverseBits(nextCode[len]++, len);
        }

        return codes;
    }

    private static Int32 ReverseBits(Int32 value, Int32 bits)
    {
        var result = 0;
        for (var i = 0; i < bits; i++)
        {
            result = (result << 1) | (value & 1);
            value >>= 1;
        }

        return result;
    }

    /// <summary>写入一个前缀码（normal-prefix-code）</summary>
    private static void WritePrefixCode(Vp8LBitWriter bw, HuffmanTree tree)
    {
        var lengths = tree.Lengths;

        bw.WriteBits(0, 1); // 使用普通码表

        // 码长码表：统计各码长的出现次数（含 0，未使用的符号也要写码长），码长本身用 3 bit 表示，故上限为 7
        var hist = new Int32[19];
        foreach (var len in lengths) hist[len]++;

        var clLengths = BuildCodeLengths(hist, 7);

        var numCodes = 19;
        while (numCodes > 4 && clLengths[_codeLengthCodeOrder[numCodes - 1]] == 0) numCodes--;

        bw.WriteBits((UInt32)(numCodes - 4), 4);
        for (var i = 0; i < numCodes; i++)
        {
            bw.WriteBits((UInt32)clLengths[_codeLengthCodeOrder[i]], 3);
        }

        // 不使用 max_symbol 截断，随后按字母表完整写出每个符号的码长
        bw.WriteBits(0, 1);

        var clCodes = BuildCanonicalCodes(clLengths);
        for (var s = 0; s < lengths.Length; s++)
        {
            var len = lengths[s];
            bw.WriteBits((UInt32)clCodes[len], clLengths[len]);
        }
    }

    private static void WriteSymbol(Vp8LBitWriter bw, HuffmanTree tree, Int32 symbol)
    {
        var len = tree.Lengths[symbol];
        if (len > 0) bw.WriteBits((UInt32)tree.Codes[symbol], len);
    }

    private sealed class HuffmanTree
    {
        public Int32[] Lengths { get; }
        public Int32[] Codes { get; }

        public HuffmanTree(Int32[] lengths, Int32[] codes)
        {
            Lengths = lengths;
            Codes = codes;
        }
    }

    private sealed class HuffNode
    {
        public Int32 Weight;
        public List<Int32> Symbols;
    }
    #endregion

    #region VP8L 位流写入器
    private sealed class Vp8LBitWriter : IDisposable
    {
        private readonly IBufferWriter<Byte> _output;
        private readonly Byte[] _buffer = new Byte[4096];
        private Int32 _index;
        private UInt64 _bits;
        private Int32 _count;

        public Vp8LBitWriter(IBufferWriter<Byte> output) => _output = output;

        public void WriteBits(UInt32 value, Int32 nBits)
        {
            _bits |= ((UInt64)value) << _count;
            _count += nBits;
            while (_count >= 8)
            {
                Add((Byte)(_bits & 0xFF));
                _bits >>= 8;
                _count -= 8;
            }
        }

        public void Flush()
        {
            if (_count > 0)
            {
                Add((Byte)(_bits & 0xFF));
                _bits = 0;
                _count = 0;
            }

            FlushBuffer();
        }

        public void Dispose() => Flush();

        private void Add(Byte value)
        {
            if (_index == _buffer.Length) FlushBuffer();

            _buffer[_index++] = value;
        }

        private void FlushBuffer()
        {
            if (_index == 0) return;

            _output.WriteBytes(new ReadOnlySpan<Byte>(_buffer, 0, _index));
            _index = 0;
        }
    }
    #endregion

    #region 辅助
    private static void WriteLE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value & 0xFF);
        buffer[offset + 1] = (Byte)((value >> 8) & 0xFF);
        buffer[offset + 2] = (Byte)((value >> 16) & 0xFF);
        buffer[offset + 3] = (Byte)((value >> 24) & 0xFF);
    }
    #endregion
}

