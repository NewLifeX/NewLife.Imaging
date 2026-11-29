using System.Buffers;
using System.Runtime.CompilerServices;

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
    public override ImageCodecCapabilities Capabilities => ImageCodecCapabilities.Decode | ImageCodecCapabilities.Encode | ImageCodecCapabilities.Info | ImageCodecCapabilities.Metadata | ImageCodecCapabilities.DecodeToBuffer | ImageCodecCapabilities.Frames;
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
                width, height, writer, ImageEncoder.ApplyPreservePolicy(options?.Metadata, options), GetEffort(options));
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

    /// <summary>取压缩投入程度，限制在 0~9</summary>
    private static Int32 GetEffort(ImageEncodeOptions options)
    {
        var effort = options is WebpEncodeOptions webp ? (Int32)Math.Round(webp.Effort) : 4;

        return effort < 0 ? 0 : effort > 9 ? 9 : effort;
    }

    /// <summary>LZ77 最小匹配长度，低于该长度直接用字面量更省</summary>
    private const Int32 MinMatch = 4;

    /// <summary>LZ77 最大匹配长度，受长度码只有 24 个符号限制</summary>
    private const Int32 MaxMatchLength = 4096;

    /// <summary>预测变换的块大小位数：16×16 像素一块</summary>
    private const Int32 PredictorBits = 4;

    /// <summary>写出一幅 VP8L 图像数据：缓存标志、单组 Huffman、LZ77 令牌</summary>
    /// <param name="bw">位流写入器</param>
    /// <param name="green">绿色通道平面（也是字面量/长度码通道）</param>
    /// <param name="redGreen">红-绿通道平面</param>
    /// <param name="blueGreen">蓝-绿通道平面</param>
    /// <param name="alpha">Alpha 通道平面</param>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <param name="effort">压缩投入程度</param>
    /// <param name="topLevel">是否顶层图像；只有顶层才写 meta Huffman 标志位</param>
    private static void WriteImageData(Vp8LBitWriter bw, ReadOnlySpan<Byte> green, ReadOnlySpan<Byte> redGreen, ReadOnlySpan<Byte> blueGreen, ReadOnlySpan<Byte> alpha, Int32 width, Int32 height, Int32 effort, Boolean topLevel)
    {
        var pixelCount = width * height;

        // 绿色字母表 = 256 个字面量 + 24 个长度码 + 0 个缓存项
        var greenFreq = new Int32[280];
        var redFreq = new Int32[256];
        var blueFreq = new Int32[256];
        var alphaFreq = new Int32[256];
        var distFreq = new Int32[40];

        var head = new Int32[1 << 16];
        var chain = new Int32[pixelCount];
        var distanceCodes = BuildDistanceCodes(width);

        // 四个平面打包成 32 位像素，匹配比较一次一对像素（64 位），比逐平面逐字节比较快数倍
        var packed = ArrayPool<UInt32>.Shared.Rent(pixelCount);
        try
        {
            for (var i = 0; i < pixelCount; i++)
                packed[i] = (UInt32)(green[i] | redGreen[i] << 8 | blueGreen[i] << 16 | alpha[i] << 24);

            // 第一遍：贪心匹配，统计符号频率
            Walk(packed, pixelCount, effort, null, greenFreq, redFreq, blueFreq, alphaFreq, distFreq, head, chain, distanceCodes);

            var greenTree = BuildTree(greenFreq);
            var redTree = BuildTree(redFreq);
            var blueTree = BuildTree(blueFreq);
            var alphaTree = BuildTree(alphaFreq);
            var distTree = BuildTree(distFreq);

            // 不使用颜色缓存
            bw.WriteBits(0, 1);

            // 只有顶层图像才有 meta Huffman 标志位，子图像（预测图）不写
            if (topLevel) bw.WriteBits(0, 1);

            WritePrefixCode(bw, greenTree);
            WritePrefixCode(bw, redTree);
            WritePrefixCode(bw, blueTree);
            WritePrefixCode(bw, alphaTree);
            WritePrefixCode(bw, distTree);

            // 第二遍：与第一遍完全相同的贪心路径，按频率表输出比特
            var emit = new Emission(bw, greenTree, redTree, blueTree, alphaTree, distTree, distanceCodes);
            Walk(packed, pixelCount, effort, emit, null, null, null, null, null, head, chain, distanceCodes);
        }
        finally
        {
            ArrayPool<UInt32>.Shared.Return(packed);
        }
    }

    private static void EncodePlanes(ReadOnlySpan<Byte> green, ReadOnlySpan<Byte> redGreen, ReadOnlySpan<Byte> blueGreen, ReadOnlySpan<Byte> alpha, Int32 width, Int32 height, IBufferWriter<Byte> writer, ImageMetadata metadata, Int32 effort)
    {
        var pixelCount = width * height;

        // 预测变换：对足够大的图像始终启用；投入程度只影响候选模式数量，
        // 最低档也保留 1/2/12 三个最便宜的候选，避免"最快档"体积暴涨两三倍
        var predictor = pixelCount >= 256 ? BuildPredictor(green, redGreen, blueGreen, alpha, width, height, effort) : null;

        using var vp8l = new CodecBufferWriter(pixelCount / 2 + 1024);
        using (var bw = new Vp8LBitWriter(vp8l))
        {
            // 5 字节头
            bw.WriteBits(0x2F, 8);                  // 签名
            bw.WriteBits((UInt32)(width - 1), 14);  // 宽度 - 1
            bw.WriteBits((UInt32)(height - 1), 14); // 高度 - 1
            bw.WriteBits(1, 1);                     // alpha hint
            bw.WriteBits(0, 3);                     // version

            // 变换链：Subtract-Green（类型 2），可选的预测变换（类型 0）
            bw.WriteBits(1, 1);
            bw.WriteBits(2, 2); // Subtract-Green

            if (predictor != null)
            {
                bw.WriteBits(1, 1);
                bw.WriteBits(0, 2);                 // Predictor
                bw.WriteBits(PredictorBits - 2, 3); // size_bits
                WriteImageData(bw, predictor.Modes, predictor.ModeZero, predictor.ModeZero, predictor.ModeZero, predictor.TilesWide, predictor.TilesHigh, effort, false);
            }
            bw.WriteBits(0, 1);

            if (predictor != null)
                WriteImageData(bw, predictor.Green, predictor.Red, predictor.Blue, predictor.Alpha, width, height, effort, true);
            else
                WriteImageData(bw, green, redGreen, blueGreen, alpha, width, height, effort, true);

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

    #region LZ77 编码
    /// <summary>LZ77 符号统计与比特输出</summary>
    private sealed class Emission
    {
        private readonly Vp8LBitWriter _bw;
        private readonly HuffmanTree _green;
        private readonly HuffmanTree _red;
        private readonly HuffmanTree _blue;
        private readonly HuffmanTree _alpha;
        private readonly HuffmanTree _dist;
        private readonly Int32[] _distanceCodes;

        public Emission(Vp8LBitWriter bw, HuffmanTree green, HuffmanTree red, HuffmanTree blue, HuffmanTree alpha, HuffmanTree dist, Int32[] distanceCodes)
        {
            _bw = bw;
            _green = green;
            _red = red;
            _blue = blue;
            _alpha = alpha;
            _dist = dist;
            _distanceCodes = distanceCodes;
        }

        public void Literal(UInt32 packed)
        {
            WriteSymbol(_bw, _green, (Int32)(packed & 0xFF));
            WriteSymbol(_bw, _red, (Int32)(packed >> 8) & 0xFF);
            WriteSymbol(_bw, _blue, (Int32)(packed >> 16) & 0xFF);
            WriteSymbol(_bw, _alpha, (Int32)(packed >> 24));
        }

        public void Match(Int32 length, Int32 distance)
        {
            WriteSymbol(_bw, _green, 256 + LengthToSymbol(length, 24, out var lengthBits, out var lengthExtra));
            if (lengthBits > 0) _bw.WriteBits((UInt32)lengthExtra, lengthBits);

            WriteSymbol(_bw, _dist, DistanceToSymbol(distance, _distanceCodes, out var distanceBits, out var distanceExtra));
            if (distanceBits > 0) _bw.WriteBits((UInt32)distanceExtra, distanceBits);
        }
    }

    /// <summary>把匹配距离转换为 VP8L 距离码：优先用二维平面码，命中不到才退回"距离 + 120"</summary>
    private static Int32 DistanceToSymbol(Int32 distance, Int32[] distanceCodes, out Int32 extraBits, out Int32 extraValue)
    {
        var planeCode = distance < distanceCodes.Length ? distanceCodes[distance] : 0;
        if (planeCode <= 0) planeCode = distance + 120;

        return LengthToSymbol(planeCode, 40, out extraBits, out extraValue);
    }

    /// <summary>建立距离到二维平面码的查找表</summary>
    /// <remarks>相邻行距离（等于图像宽度）恰好命中 1 号码，比"距离 + 120"省下大量附加位。</remarks>
    private static Int32[] BuildDistanceCodes(Int32 width)
    {
        var codes = new Int32[7 * width + 16];
        for (var code = 1; code <= 120; code++)
        {
            var packed = WebPDecoder.DistanceMap[code - 1];
            var distance = (packed >> 4) * width + (8 - (packed & 0xf));
            if (distance >= 1 && distance < codes.Length && codes[distance] == 0) codes[distance] = code;
        }

        return codes;
    }

    /// <summary>把长度或距离值转换为 VP8L 的 LZ77 符号与附加位</summary>
    /// <param name="value">长度或距离/平面码的值</param>
    /// <param name="symbolCount">可用符号数：长度 24，距离 40</param>
    /// <param name="extraBits">附加位数</param>
    /// <param name="extraValue">附加位取值</param>
    /// <returns>符号编号</returns>
    private static Int32 LengthToSymbol(Int32 value, Int32 symbolCount, out Int32 extraBits, out Int32 extraValue)
    {
        // 规范：值 = offset + 附加位 + 1；符号 0~3 直接表示值 1~4
        if (value <= 4 && symbolCount > 4)
        {
            extraBits = 0;
            extraValue = 0;

            return value - 1;
        }

        var target = value - 1;
        for (var symbol = 4; symbol < symbolCount; symbol++)
        {
            var bits = (symbol - 2) >> 1;
            var offset = (2 + (symbol & 1)) << bits;
            if (target < offset || target >= offset + (1 << bits)) continue;

            extraBits = bits;
            extraValue = target - offset;

            return symbol;
        }

        throw new ArgumentOutOfRangeException(nameof(value), value, "The VP8L LZ77 value is too large.");
    }

    /// <summary>单次贪心 LZ77 遍历；<paramref name="emit"/> 为空时只做频率统计</summary>
    private static void Walk(UInt32[] pixels, Int32 pixelCount, Int32 effort, Emission emit, Int32[] greenFreq, Int32[] redFreq, Int32[] blueFreq, Int32[] alphaFreq, Int32[] distFreq, Int32[] head, Int32[] chain, Int32[] distanceCodes)
    {
        // 投入程度决定哈希链最多尝试几个候选
        var probes = 4 + effort * 8;
        for (var i = 0; i < head.Length; i++) head[i] = -1;

        var position = 0;
        while (position < pixelCount)
        {
            var bestLength = FindMatch(pixels, position, pixelCount, probes, head, chain, out var bestDistance);
            if (bestLength >= MinMatch && position + 1 < pixelCount)
            {
                // 惰性匹配：下一个位置有更长的匹配时，先发字面量把位置让给更长的匹配
                var nextLength = FindMatch(pixels, position + 1, pixelCount, probes, head, chain, out _);
                if (nextLength > bestLength)
                {
                    bestLength = 0;
                    bestDistance = 0;
                }
            }

            var px = pixels[position];
            if (bestLength >= MinMatch)
            {
                if (emit != null) emit.Match(bestLength, bestDistance);
                else
                {
                    greenFreq[256 + LengthToSymbol(bestLength, 24, out _, out _)]++;
                    distFreq[DistanceToSymbol(bestDistance, distanceCodes, out _, out _)]++;
                }

                for (var i = 0; i < bestLength; i++) Insert(pixels, position + i, head, chain);
                position += bestLength;
            }
            else
            {
                if (emit != null) emit.Literal(px);
                else
                {
                   greenFreq[px & 0xFF]++;
                   redFreq[(Int32)(px >> 8) & 0xFF]++;
                   blueFreq[(Int32)(px >> 16) & 0xFF]++;
                   alphaFreq[(Int32)(px >> 24)]++;
                }

                Insert(pixels, position, head, chain);
                position++;
            }
        }
    }

    /// <summary>在哈希链上找当前位置的最佳匹配</summary>
    private static Int32 FindMatch(UInt32[] pixels, Int32 position, Int32 pixelCount, Int32 probes, Int32[] head, Int32[] chain, out Int32 distance)
    {
        distance = 0;
        if (pixelCount - position < MinMatch) return 0;

        var bestLength = 0;
        var px = pixels[position];
        var hash = Hash4((Byte)px, (Byte)(px >> 8), (Byte)(px >> 16), (Byte)(px >> 24));
        var candidate = head[hash];
        var remaining = pixelCount - position;
        ref var origin = ref pixels[0];
        for (var probe = 0; probe < probes && candidate >= 0; probe++)
        {
            var length = 0;
            var limit = Math.Min(remaining, Math.Min(pixelCount - candidate, MaxMatchLength));

            // 一次比较两个像素（64 位），不匹配再逐像素收尾
            while (length + 2 <= limit &&
                   Unsafe.ReadUnaligned<UInt64>(ref Unsafe.As<UInt32, Byte>(ref Unsafe.Add(ref origin, candidate + length))) ==
                   Unsafe.ReadUnaligned<UInt64>(ref Unsafe.As<UInt32, Byte>(ref Unsafe.Add(ref origin, position + length)))) length += 2;
            while (length < limit && Unsafe.Add(ref origin, candidate + length) == Unsafe.Add(ref origin, position + length)) length++;

            if (length > bestLength)
            {
                bestLength = length;
                distance = position - candidate;
                if (length == remaining || length == MaxMatchLength) break;
            }

            candidate = chain[candidate];
        }

        return bestLength;
    }

    private static void Insert(UInt32[] pixels, Int32 position, Int32[] head, Int32[] chain)
    {
        var px = pixels[position];
        var hash = Hash4((Byte)px, (Byte)(px >> 8), (Byte)(px >> 16), (Byte)(px >> 24));
        chain[position] = head[hash];
        head[hash] = position;
    }

    private static Int32 Hash4(Byte g, Byte r, Byte b, Byte a) =>
        (Int32)((g * 0x1e35a7bdU + r * 0x9e3779b1U + b * 0x85ebca6bU + a * 0xc2b2ae35U) >> 16) & 0xFFFF;
    #endregion

    #region 预测变换
    /// <summary>预测变换结果：逐块预测模式与残差平面</summary>
    private sealed class PredictorMap
    {
        public Int32 TilesWide;
        public Int32 TilesHigh;
        public Byte[] Modes;
        public Byte[] ModeZero;
        public Byte[] Green;
        public Byte[] Red;
        public Byte[] Blue;
        public Byte[] Alpha;
    }

    /// <summary>构建预测变换：逐块挑选代价最小的直接邻居预测，输出残差</summary>
    private static PredictorMap BuildPredictor(ReadOnlySpan<Byte> green, ReadOnlySpan<Byte> redGreen, ReadOnlySpan<Byte> blueGreen, ReadOnlySpan<Byte> alpha, Int32 width, Int32 height, Int32 effort)
    {
        var pixelCount = width * height;
        var mask = (1 << PredictorBits) - 1;
        var tilesWide = (width + mask) >> PredictorBits;
        var tilesHigh = (height + mask) >> PredictorBits;

        var modes = new Byte[tilesWide * tilesHigh];
        var resGreen = new Byte[pixelCount];
        var resRed = new Byte[pixelCount];
        var resBlue = new Byte[pixelCount];
        var resAlpha = new Byte[pixelCount];

        // 候选模式按性价比排序：先试便宜且常用的，投入程度越高启用越多
        ReadOnlySpan<Int32> candidates = effort >= 7
            ? [12, 11, 7, 13, 5, 1, 2, 10, 6, 8, 9, 3, 4, 0]
            : effort >= 4
                ? [12, 11, 7, 1, 2]
                : [1, 2, 12];

        // 逐块挑选模式；首行与首列由规范固定为左/上差分，不参与选择
        for (var tileY = 0; tileY < tilesHigh; tileY++)
        {
            for (var tileX = 0; tileX < tilesWide; tileX++)
            {
                var bestCost = Int64.MaxValue;
                var bestMode = 1;
                for (var c = 0; c < candidates.Length; c++)
                {
                    var cost = 0L;
                    var yEnd = Math.Min(height, (tileY + 1) << PredictorBits);
                    var xEnd = Math.Min(width, (tileX + 1) << PredictorBits);
                    for (var y = Math.Max(1, tileY << PredictorBits); y < yEnd; y++)
                    {
                        for (var x = Math.Max(1, tileX << PredictorBits); x < xEnd; x++)
                        {
                            cost += PredictCost(green, redGreen, blueGreen, alpha, y * width + x, width, candidates[c]);
                        }
                    }

                    if (cost >= bestCost) continue;

                    bestCost = cost;
                    bestMode = candidates[c];
                }

                modes[tileY * tilesWide + tileX] = (Byte)bestMode;
            }
        }

        // 计算残差：完全镜像解码端 InversePredictor 的顺序
        var totalCost = 0L;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var position = y * width + x;
                Byte pg, pr, pb, pa;
                if (y == 0)
                {
                    if (x == 0)
                    {
                        // 首像素直接输出，Alpha 减 255（解码端会加回 255）
                        resGreen[0] = green[0];
                        resRed[0] = redGreen[0];
                        resBlue[0] = blueGreen[0];
                        resAlpha[0] = (Byte)(alpha[0] - 255);
                        continue;
                    }

                    Predict(green, redGreen, blueGreen, alpha, position, width, 1, out pg, out pr, out pb, out pa);
                }
                else if (x == 0)
                {
                    Predict(green, redGreen, blueGreen, alpha, position, width, 2, out pg, out pr, out pb, out pa);
                }
                else
                {
                    var mode = modes[(y >> PredictorBits) * tilesWide + (x >> PredictorBits)];
                    Predict(green, redGreen, blueGreen, alpha, position, width, mode, out pg, out pr, out pb, out pa);
                }

                resGreen[position] = (Byte)(green[position] - pg);
                resRed[position] = (Byte)(redGreen[position] - pr);
                resBlue[position] = (Byte)(blueGreen[position] - pb);
                resAlpha[position] = (Byte)(alpha[position] - pa);
                totalCost += AbsDiff(green[position], pg) + AbsDiff(redGreen[position], pr) +
                             AbsDiff(blueGreen[position], pb) + AbsDiff(alpha[position], pa);
            }
        }

        // 噪声等不可预测内容上预测只会白增开销，收益不足时放弃；两侧都按有符号幅度比较
        var plainCost = 0L;
        for (var i = 0; i < pixelCount; i++)
        {
            plainCost += Math.Abs((Int32)unchecked((SByte)green[i])) + Math.Abs((Int32)unchecked((SByte)redGreen[i])) +
                         Math.Abs((Int32)unchecked((SByte)blueGreen[i])) + Math.Abs((Int32)unchecked((SByte)alpha[i]));
        }
        if (totalCost * 10 >= plainCost) return null;

        return new PredictorMap
        {
            TilesWide = tilesWide,
            TilesHigh = tilesHigh,
            Modes = modes,
            ModeZero = new Byte[tilesWide * tilesHigh],
            Green = resGreen,
            Red = resRed,
            Blue = resBlue,
            Alpha = resAlpha,
        };
    }

    /// <summary>按预测模式取出预测值</summary>
    private static void Predict(ReadOnlySpan<Byte> green, ReadOnlySpan<Byte> redGreen, ReadOnlySpan<Byte> blueGreen, ReadOnlySpan<Byte> alpha, Int32 position, Int32 width, Int32 mode, out Byte g, out Byte r, out Byte b, out Byte a)
    {
        if (mode == 0)
        {
            g = 0;
            r = 0;
            b = 0;
            a = 255;
            return;
        }

        var left = position - 1;
        var top = position - width;
        var topLeft = top - 1;
        var topRight = top + 1;

        // 1~4 只取单个邻居
        if (mode <= 4)
        {
            var index = mode switch
            {
                1 => left,
                2 => top,
                3 => topRight,
                _ => topLeft,
            };
            g = green[index];
            r = redGreen[index];
            b = blueGreen[index];
            a = alpha[index];
            return;
        }

        // 11 号模式要按四通道合计投票，单独处理
        if (mode == 11)
        {
            var score = Math.Abs(green[left] - green[topLeft]) - Math.Abs(green[top] - green[topLeft]) +
                        (Math.Abs(redGreen[left] - redGreen[topLeft]) - Math.Abs(redGreen[top] - redGreen[topLeft])) +
                        (Math.Abs(blueGreen[left] - blueGreen[topLeft]) - Math.Abs(blueGreen[top] - blueGreen[topLeft])) +
                        (Math.Abs(alpha[left] - alpha[topLeft]) - Math.Abs(alpha[top] - alpha[topLeft]));
            var source = score <= 0 ? top : left;
            g = green[source];
            r = redGreen[source];
            b = blueGreen[source];
            a = alpha[source];
            return;
        }

        g = PredictChannel(mode, green[left], green[top], green[topLeft], green[topRight]);
        r = PredictChannel(mode, redGreen[left], redGreen[top], redGreen[topLeft], redGreen[topRight]);
        b = PredictChannel(mode, blueGreen[left], blueGreen[top], blueGreen[topLeft], blueGreen[topRight]);
        a = PredictChannel(mode, alpha[left], alpha[top], alpha[topLeft], alpha[topRight]);
    }

    /// <summary>单通道的 5~13 号预测模式，逐位对齐解码端 AddComponent* 的整数运算</summary>
    private static Byte PredictChannel(Int32 mode, Byte l, Byte t, Byte tl, Byte tr)
    {
        switch (mode)
        {
            case 5:
                return (Byte)((((l + tr) >> 1) + t) >> 1);
            case 6:
                return (Byte)((l + tl) >> 1);
            case 7:
                return (Byte)((l + t) >> 1);
            case 8:
                return (Byte)((tl + t) >> 1);
            case 9:
                return (Byte)((t + tr) >> 1);
            case 10:
                return (Byte)((((l + tl) >> 1) + ((t + tr) >> 1)) >> 1);
            case 12:
                var full = l + t - tl;
                return (Byte)(full < 0 ? 0 : full > 255 ? 255 : full);
            default:
                var average = (l + t) >> 1;
                var half = average + ((average - tl) / 2);
                return (Byte)(half < 0 ? 0 : half > 255 ? 255 : half);
        }
    }

    private static Int64 PredictCost(ReadOnlySpan<Byte> green, ReadOnlySpan<Byte> redGreen, ReadOnlySpan<Byte> blueGreen, ReadOnlySpan<Byte> alpha, Int32 position, Int32 width, Int32 mode)
    {
        Predict(green, redGreen, blueGreen, alpha, position, width, mode, out var pg, out var pr, out var pb, out var pa);

        return AbsDiff(green[position], pg) + AbsDiff(redGreen[position], pr) +
               AbsDiff(blueGreen[position], pb) + AbsDiff(alpha[position], pa);
    }

    /// <summary>残差绝对值：残差按有符号字节解释，255 视为 -1，这样匹配 VP8L 的字节回绕语义</summary>
    private static Int32 AbsDiff(Byte a, Byte b) => Math.Abs((Int32)unchecked((SByte)(Byte)(a - b)));
    #endregion

    #region Huffman 编码
    /// <summary>码长码符号的读取顺序（VP8L 规范）</summary>
    private static readonly Byte[] _codeLengthCodeOrder = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    /// <summary>构建通道的 Huffman 码表（按字节统计）</summary>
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

    /// <summary>按符号频率构建 Huffman 码表</summary>
    private static HuffmanTree BuildTree(Int32[] freq)
    {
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

        // 码长超限：极端稀疏的长尾会把树压得超过 15 位，原先直接退化成定长码代价太大（照片上相当于每通道 7 位）。
        // 这里按 zlib 的做法，只对码长表做溢出修正，再按频率从低到高重新分配，不再重建整棵树。
        var maxLength = 0;
        foreach (var len in lengths)
        {
            if (len > maxLength) maxLength = len;
        }

        if (maxLength > maxBits)
        {
            var blCount = new Int32[maxLength + 1];
            foreach (var s in symbols) blCount[lengths[s]]++;

            var overflow = 0;
            for (var b = maxBits + 1; b <= maxLength; b++) overflow += blCount[b];

            while (overflow > 0)
            {
                var bits = maxLength - 1;
                while (bits > 0 && blCount[bits] == 0) bits--;
                if (bits == 0) break;

                // 一个叶子下沉一层、另一处补回两个叶子，叶子总数不变
                blCount[bits]--;
                blCount[bits + 1] += 2;
                blCount[maxLength]--;
                overflow -= 2;
            }

            var ordered = new List<Int32>(symbols);
            ordered.Sort((a, b) => freq[a] != freq[b] ? freq[a].CompareTo(freq[b]) : a.CompareTo(b));

            Array.Clear(lengths, 0, n);
            var index = 0;
            for (var bits = maxLength; bits >= 1 && index < ordered.Count; bits--)
            {
                var length = bits > maxBits ? maxBits : bits;
                for (var k = 0; k < blCount[bits] && index < ordered.Count; k++) lengths[ordered[index++]] = length;
            }

            // 校验 Kraft 和是否恰好为 1，不满足时往下退化定长码
            var kraft = 0L;
            foreach (var s in symbols) kraft += 1L << (maxBits - Math.Min(lengths[s] == 0 ? maxBits : lengths[s], maxBits));
            if (kraft != 1L << maxBits) maxLength = Int32.MaxValue;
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
    /// <remarks>在最后一个非零码长处截断，并用 17/18 折叠零游程、用 16 折叠重复码长，避免为 280 个符号逐个写零。</remarks>
    private static void WritePrefixCode(Vp8LBitWriter bw, HuffmanTree tree)
    {
        var lengths = tree.Lengths;

        var last = -1;
        for (var i = 0; i < lengths.Length; i++)
        {
            if (lengths[i] != 0) last = i;
        }

        bw.WriteBits(0, 1); // 普通码表

        // 先在最后一个非零码长处截断，用尽量少的码长表条目
        var content = EncodeCodeLengths(lengths, last + 1);
        var truncated = content.Count >= 2 && content.Count < lengths.Length;
        if (!truncated) content = EncodeCodeLengths(lengths, lengths.Length);

        var hist = new Int32[19];
        foreach (var item in content) hist[item.Symbol]++;

        var clLengths = BuildCodeLengths(hist, 7);

        var numCodes = 19;
        while (numCodes > 4 && clLengths[_codeLengthCodeOrder[numCodes - 1]] == 0) numCodes--;

        bw.WriteBits((UInt32)(numCodes - 4), 4);
        for (var i = 0; i < numCodes; i++)
        {
            bw.WriteBits((UInt32)clLengths[_codeLengthCodeOrder[i]], 3);
        }

        // max_symbol 是"码长表条目数"，不是展开后的符号数
        if (truncated)
        {
            var count = content.Count;
            var value = count - 2;
            var lengthBits = 2;
            while (value >= 1 << lengthBits) lengthBits += 2;
            bw.WriteBits(1, 1);
            bw.WriteBits((UInt32)((lengthBits - 2) / 2), 3);
            bw.WriteBits((UInt32)value, lengthBits);
        }
        else
        {
            bw.WriteBits(0, 1);
        }

        var clCodes = BuildCanonicalCodes(clLengths);
        foreach (var item in content)
        {
            bw.WriteBits((UInt32)clCodes[item.Symbol], clLengths[item.Symbol]);
            if (item.Bits > 0) bw.WriteBits((UInt32)item.Value, item.Bits);
        }
    }

    /// <summary>把码长序列压成码长码表符号序列（含 16/17/18 折叠）</summary>
    private static List<(Int32 Symbol, Int32 Bits, Int32 Value)> EncodeCodeLengths(Int32[] lengths, Int32 maxSymbol)
    {
        var content = new List<(Int32 Symbol, Int32 Bits, Int32 Value)>();
        var position = 0;
        while (position < maxSymbol)
        {
            var len = lengths[position];
            if (len == 0)
            {
                var run = 0;
                while (position + run < maxSymbol && lengths[position + run] == 0) run++;
                while (run >= 11)
                {
                    var n = Math.Min(run, 138);
                    content.Add((18, 7, n - 11));
                    run -= n;
                    position += n;
                }
                while (run >= 3)
                {
                    var n = Math.Min(run, 10);
                    content.Add((17, 3, n - 3));
                    run -= n;
                    position += n;
                }
                for (; run > 0; run--)
                {
                    content.Add((0, 0, 0));
                    position++;
                }
                continue;
            }

            content.Add((len, 0, 0));
            position++;

            var same = 0;
            while (position + same < maxSymbol && lengths[position + same] == len) same++;
            while (same >= 3)
            {
                var n = Math.Min(same, 6);
                content.Add((16, 2, n - 3));
                same -= n;
                position += n;
            }
            for (; same > 0; same--)
            {
                content.Add((len, 0, 0));
                position++;
            }
        }

        return content;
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

