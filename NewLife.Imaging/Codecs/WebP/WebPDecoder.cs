using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace NewLife.Imaging.Codecs.WebP;

/// <summary>VP8L 无损解码器</summary>
/// <remarks>
/// 支持 WebP 无损位流的标准特性：多变换链、预测/颜色/调色板/减绿变换、
/// LZ77 回溯引用、颜色缓存和多组 Huffman 编码。VP8 有损位流由独立解码器处理。
/// </remarks>
internal static class WebPDecoder
{
    private static readonly Byte[] _order = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
    private static readonly Byte[] _repeatBits = [2, 3, 7];
    private static readonly Byte[] _repeatOffsets = [3, 3, 11];
    /// <summary>二维距离平面码对应的打包值（高 4 位 yOffset，低 4 位 8 - xOffset）</summary>
    internal static readonly Byte[] DistanceMap =
    [
        0x18, 0x07, 0x17, 0x19, 0x28, 0x06, 0x27, 0x29, 0x16, 0x1a,
        0x26, 0x2a, 0x38, 0x05, 0x37, 0x39, 0x15, 0x1b, 0x36, 0x3a,
        0x25, 0x2b, 0x48, 0x04, 0x47, 0x49, 0x14, 0x1c, 0x35, 0x3b,
        0x46, 0x4a, 0x24, 0x2c, 0x58, 0x45, 0x4b, 0x34, 0x3c, 0x03,
        0x57, 0x59, 0x13, 0x1d, 0x56, 0x5a, 0x23, 0x2d, 0x44, 0x4c,
        0x55, 0x5b, 0x33, 0x3d, 0x68, 0x02, 0x67, 0x69, 0x12, 0x1e,
        0x66, 0x6a, 0x22, 0x2e, 0x54, 0x5c, 0x43, 0x4d, 0x65, 0x6b,
        0x32, 0x3e, 0x78, 0x01, 0x77, 0x79, 0x53, 0x5d, 0x11, 0x1f,
        0x64, 0x6c, 0x42, 0x4e, 0x76, 0x7a, 0x21, 0x2f, 0x75, 0x7b,
        0x31, 0x3f, 0x63, 0x6d, 0x52, 0x5e, 0x00, 0x74, 0x7c, 0x41,
        0x4f, 0x10, 0x20, 0x62, 0x6e, 0x30, 0x73, 0x7d, 0x51, 0x5f,
        0x40, 0x72, 0x7e, 0x61, 0x6f, 0x50, 0x71, 0x7f, 0x60, 0x70,
    ];

    private const Int32 ColorCacheHashMul = 0x1e35a7bd;

    public static ImageFrame Decode(ReadOnlyMemory<Byte> data)
    {
        if (IsDirectLossless(data.Span))
        {
            var payload = GetPayload(data.Span, out _);

            return DecodePayload(payload);
        }

        if (IsDirectLossy(data.Span)) return Vp8Decoder.Decode(GetLossyPayload(data.Span, out _));

        if (TryFindChunk(data.Span, "VP8L", out var chunk, out _)) return DecodeChunk(chunk);

        if (TryFindChunk(data.Span, "VP8 ", out _, out var lossy))
        {
            var frame = Vp8Decoder.Decode(lossy);
            if (TryFindChunk(data.Span, "ALPH", out _, out var alpha)) ApplyAlpha(frame, alpha);

            return frame;
        }

        throw new NotSupportedException("Only VP8 and VP8L WebP images are supported.");
    }

    /// <summary>解码动画中的 VP8L 帧块</summary>
    /// <param name="chunk">以 VP8L 四字符码开头的块，包含长度字段和填充</param>
    /// <returns>解码得到的 RGBA32 帧</returns>
    public static ImageFrame DecodeChunk(ReadOnlySpan<Byte> chunk)
    {
        if (chunk.Length < 8 || chunk[0] != 'V' || chunk[1] != 'P' || chunk[2] != '8' || chunk[3] != 'L')
            throw new InvalidDataException("The animated WebP frame is not a VP8L chunk.");

        var length = chunk[4] | chunk[5] << 8 | chunk[6] << 16 | chunk[7] << 24;
        if (length <= 0 || 8L + length > chunk.Length) throw new InvalidDataException("The WebP VP8L frame chunk is truncated.");

        return DecodePayload(chunk.Slice(8, length));
    }

    private static ImageFrame DecodePayload(ReadOnlySpan<Byte> payload)
    {
        var decoder = new Decoder(payload.ToArray());
        var (width, height, _) = decoder.ReadHeader();
        var pixels = decoder.DecodeStream(width, height, true);

        // 直接包装解码缓冲，省掉 4 MB 中间帧与整图拷贝
        return new ImageFrame(width, height, PixelFormat.Rgba32, 0, pixels);
    }

    /// <summary>解码 ALPH 块中的 VP8L 压缩 Alpha 平面</summary>
    /// <param name="data">压缩数据，不含 ALPH 头字节</param>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    /// <returns>Alpha 平面</returns>
    internal static Byte[] DecodeAlpha(ReadOnlySpan<Byte> data, Int32 width, Int32 height)
    {
        // ALPH 的 VP8L 流省略了 5 字节文件头，这里按图像尺寸补回
        var payload = new Byte[5 + data.Length];
        var bits = 0x2FUL | (UInt64)(width - 1) << 8 | (UInt64)(height - 1) << 22 | 1UL << 36;
        for (var i = 0; i < 5; i++) payload[i] = (Byte)(bits >> (i * 8));
        data.CopyTo(payload.AsSpan(5));

        var frame = DecodePayload(payload);
        var alpha = new Byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) alpha[y * width + x] = row[x * 4 + 1];
        }

        return alpha;
    }

    /// <summary>将 ALPH 块应用到已解码的有损帧</summary>
    /// <param name="frame">已解码的 RGBA32 帧</param>
    /// <param name="chunk">ALPH 块负载</param>
    internal static void ApplyAlpha(ImageFrame frame, ReadOnlySpan<Byte> chunk)
    {
        if (chunk.Length < 1) throw new InvalidDataException("The WebP ALPH chunk is truncated.");

        var header = chunk[0];
        var compression = header & 3;
        var filter = header >> 2 & 3;
        var width = frame.Width;
        var height = frame.Height;
        var body = chunk.Slice(1);
        Byte[] alpha;
        if (compression == 0)
        {
            if (body.Length < width * height) throw new InvalidDataException("The WebP ALPH data is truncated.");
            alpha = body.Slice(0, width * height).ToArray();
        }
        else if (compression == 1)
        {
            alpha = DecodeAlpha(body, width, height);
        }
        else
        {
            throw new NotSupportedException("The WebP ALPH compression method is not supported.");
        }

        UnfilterAlpha(alpha, width, height, filter);

        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) row[x * 4 + 3] = alpha[y * width + x];
        }
    }

    private static void UnfilterAlpha(Byte[] alpha, Int32 width, Int32 height, Int32 filter)
    {
        if (filter == 0) return;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                var value = alpha[index];
                if (filter == 1)
                {
                    if (x > 0) value += alpha[index - 1];
                }
                else if (filter == 2)
                {
                    if (y > 0) value += alpha[index - width];
                }
                else if (x > 0 && y > 0)
                {
                    value += (Byte)Math.Max(0, Math.Min(255, alpha[index - 1] + alpha[index - width] - alpha[index - width - 1]));
                }
                else if (x > 0)
                {
                    value += alpha[index - 1];
                }
                else if (y > 0)
                {
                    value += alpha[index - width];
                }

                alpha[index] = (Byte)value;
            }
        }
    }

    /// <summary>检查数据是否为带 VP8X 头且包含动画的 WebP</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>带 ANIM 块的 WebP 返回 true</returns>
    public static Boolean IsAnimation(ReadOnlySpan<Byte> data)
    {
        if (data.Length < 20) return false;
        if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F') return false;
        if (data[8] != 'W' || data[9] != 'E' || data[10] != 'B' || data[11] != 'P') return false;
        if (data[12] != 'V' || data[13] != 'P' || data[14] != '8' || data[15] != 'X') return false;

        return TryFindChunk(data, "ANIM", out _, out _);
    }

    public static Boolean TryReadInfo(ReadOnlySpan<Byte> data, out ImageFileInfo info)
    {
        info = null;
        try
        {
            if (TryReadExtendedInfo(data, out var width, out var height))
            {
                info = new ImageFileInfo(width, height, "WEBP", 1, 8, 1);
                return true;
            }

            if (IsDirectLossy(data))
            {
                var lossy = GetLossyPayload(data, out _);
                if (!Vp8Decoder.TryReadInfo(lossy, out var lw, out var lh)) return false;

                info = new ImageFileInfo(lw, lh, "WEBP", 1, 8, 1);
                return true;
            }

            var payload = GetPayload(data, out _);
            var header = new Decoder(payload.ToArray()).ReadHeader();
            info = new ImageFileInfo(header.Width, header.Height, "WEBP", 1, 8, 1);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is OverflowException)
        {
            return false;
        }
    }

    /// <summary>检查是否为 RIFF/WEBP 容器，不检查载荷完整性</summary>
    /// <param name="data">图像数据，仅需 RIFF/WEBP 文件头</param>
    /// <returns>具有文件头特征时返回 true</returns>
    public static Boolean HasSignature(ReadOnlySpan<Byte> data) =>
        data.Length >= 12 &&
        data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' &&
        data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P';

    public static Boolean IsLossless(ReadOnlySpan<Byte> data)
    {
        if (IsDirectLossless(data)) return true;

        return TryReadExtendedInfo(data, out _, out _) && TryGetChunk(data, "VP8L", out _);
    }

    /// <summary>检查数据是否为带 VP8 有损关键帧的 WebP</summary>
    /// <param name="data">待检测的图像数据</param>
    /// <returns>包含 VP8 有损帧时返回 true</returns>
    public static Boolean IsLossy(ReadOnlySpan<Byte> data)
    {
        if (IsDirectLossy(data)) return true;

        return TryReadExtendedInfo(data, out _, out _) && TryGetChunk(data, "VP8 ", out _);
    }

    private static Boolean IsDirectLossless(ReadOnlySpan<Byte> data) =>
        data.Length >= 20 &&
        data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' &&
        data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P' &&
        data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == 'L';

    private static Boolean IsDirectLossy(ReadOnlySpan<Byte> data) =>
        data.Length >= 20 &&
        data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' &&
        data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P' &&
        data[12] == 'V' && data[13] == 'P' && data[14] == '8' && data[15] == ' ';

    private static ReadOnlySpan<Byte> GetLossyPayload(ReadOnlySpan<Byte> data, out Int32 payloadLength)
    {
        if (!IsDirectLossy(data)) throw new InvalidDataException("Not a WebP VP8 file.");

        payloadLength = data[16] | data[17] << 8 | data[18] << 16 | data[19] << 24;
        if (payloadLength <= 0 || 20L + payloadLength > data.Length) throw new InvalidDataException("The WebP VP8 payload is truncated.");

        return data.Slice(20, payloadLength);
    }

    private static Boolean TryReadExtendedInfo(ReadOnlySpan<Byte> data, out Int32 width, out Int32 height)
    {
        width = 0;
        height = 0;
        if (data.Length < 20) return false;
        if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F') return false;
        if (data[8] != 'W' || data[9] != 'E' || data[10] != 'B' || data[11] != 'P') return false;
        if (data[12] != 'V' || data[13] != 'P' || data[14] != '8' || data[15] != 'X') return false;

        var length = data[16] | data[17] << 8 | data[18] << 16 | data[19] << 24;
        if (length < 10 || 20L + length > data.Length) return false;

        width = ReadU24(data, 20 + 4) + 1;
        height = ReadU24(data, 20 + 7) + 1;

        return width > 0 && height > 0;
    }

    /// <summary>查找顶层 WebP 块</summary>
    /// <param name="data">WebP 数据</param>
    /// <param name="id">四字符块标识</param>
    /// <param name="payload">块负载</param>
    /// <returns>找到时返回 true</returns>
    public static Boolean TryGetChunk(ReadOnlySpan<Byte> data, String id, out ReadOnlySpan<Byte> payload) => TryFindChunk(data, id, out _, out payload);

    private static Boolean TryFindChunk(ReadOnlySpan<Byte> data, String id, out ReadOnlySpan<Byte> chunk, out ReadOnlySpan<Byte> payload)
    {
        chunk = default;
        payload = default;
        if (data.Length < 20) return false;
        if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F') return false;
        if (data[8] != 'W' || data[9] != 'E' || data[10] != 'B' || data[11] != 'P') return false;

        var riffSize = data[4] | data[5] << 8 | data[6] << 16 | data[7] << 24;
        if (riffSize < 4 || 8L + riffSize > data.Length) return false;
        var end = 8 + riffSize;
        var position = 12;
        while (position + 8 <= end)
        {
            var length = data[position + 4] | data[position + 5] << 8 | data[position + 6] << 16 | data[position + 7] << 24;
            if (length < 0 || position + 8L + length > end) return false;
            if (data[position] == id[0] && data[position + 1] == id[1] && data[position + 2] == id[2] && data[position + 3] == id[3])
            {
                if (length > Int32.MaxValue - 8) return false;
                if ((length & 1) != 0 && position + 8L + length + 1 > end) return false;
                chunk = data.Slice(position, 8 + length + (length & 1));
                payload = data.Slice(position + 8, length);
                return true;
            }

            if (length > Int32.MaxValue - 8) return false;
            position += 8 + length + (length & 1);
        }

        return false;
    }

    private static Int32 ReadU24(ReadOnlySpan<Byte> data, Int32 offset)
    {
        if (offset + 3 > data.Length) throw new InvalidDataException("The WebP data is truncated.");
        return data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16;
    }

    private static ReadOnlySpan<Byte> GetPayload(ReadOnlySpan<Byte> data, out Int32 payloadLength)
    {
        if (!IsDirectLossless(data)) throw new InvalidDataException("Not a WebP VP8L file.");
        if (data.Length < 21) throw new InvalidDataException("The WebP VP8L payload is truncated.");

        payloadLength = data[16] | data[17] << 8 | data[18] << 16 | data[19] << 24;
        if (payloadLength <= 0 || 20L + payloadLength > data.Length) throw new InvalidDataException("The WebP VP8L payload is truncated.");
        if (data[20] != 0x2F) throw new InvalidDataException("The WebP VP8L signature is invalid.");

        return data.Slice(20, payloadLength);
    }

    private sealed class Decoder
    {
        private readonly BitReader _reader;

        public Decoder(ReadOnlyMemory<Byte> payload) => _reader = new BitReader(payload);

        public (Int32 Width, Int32 Height, Boolean Alpha) ReadHeader()
        {
            if (_reader.ReadBits(8) != 0x2F) throw new InvalidDataException("The VP8L signature is invalid.");

            var width = _reader.ReadBits(14) + 1;
            var height = _reader.ReadBits(14) + 1;
            var alpha = _reader.ReadBits(1) != 0;
            var version = _reader.ReadBits(3);
            if (version != 0) throw new NotSupportedException($"VP8L version {version} is not supported.");

            return (width, height, alpha);
        }

        public Byte[] DecodeStream(Int32 width, Int32 height, Boolean topLevel)
        {
            var transforms = new List<Transform>();
            if (topLevel)
            {
                var seen = 0;
                while (_reader.ReadBits(1) != 0)
                {
                    var type = _reader.ReadBits(2);
                    if ((seen & 1 << type) != 0) throw new InvalidDataException("The VP8L transform is repeated.");
                    seen |= 1 << type;

                    var transform = new Transform { Type = type, OldWidth = width };
                    switch (type)
                    {
                        case 0:
                        case 1:
                            transform.Bits = _reader.ReadBits(3) + 2;
                            var tileWidth = SubSample(width, transform.Bits);
                            var tileHeight = SubSample(height, transform.Bits);
                            transform.Data = DecodeStream(tileWidth, tileHeight, false);
                            break;
                        case 2:
                            break;
                        case 3:
                            var numColors = _reader.ReadBits(8) + 1;
                            transform.Bits = numColors > 16 ? 0 : numColors > 4 ? 1 : numColors > 2 ? 2 : 3;
                            width = SubSample(width, transform.Bits);
                            var palette = DecodeStream(numColors, 1, false);
                            transform.Data = ExpandPalette(palette, numColors);
                            break;
                    }
                    transforms.Add(transform);
                }
            }

            var cacheBits = 0;
            if (_reader.ReadBits(1) != 0)
            {
                cacheBits = _reader.ReadBits(4);
                if (cacheBits < 1 || cacheBits > 11) throw new InvalidDataException("The VP8L color cache size is invalid.");
            }

            var huffman = ReadHuffmanCodes(width, height, cacheBits, topLevel);
            var pixels = DecodePixels(width, height, cacheBits, huffman);

            for (var i = transforms.Count - 1; i >= 0; i--) pixels = InverseTransform(transforms[i], pixels, height);

            return pixels;
        }

        private HuffmanInfo ReadHuffmanCodes(Int32 width, Int32 height, Int32 cacheBits, Boolean topLevel)
        {
            Byte[] meta = null;
            var huffmanBits = 0;
            var groupCount = 1;

            if (topLevel && _reader.ReadBits(1) != 0)
            {
                huffmanBits = _reader.ReadBits(3) + 2;
                var metaWidth = SubSample(width, huffmanBits);
                var metaHeight = SubSample(height, huffmanBits);
                meta = DecodeStream(metaWidth, metaHeight, false);

                var maxGroup = 0;
                for (var i = 0; i < meta.Length; i += 4)
                {
                    var group = meta[i] << 8 | meta[i + 1];
                    if (group > maxGroup) maxGroup = group;
                }
                if (maxGroup >= 2600) throw new InvalidDataException("The VP8L Huffman group count is too large.");
                groupCount = maxGroup + 1;
            }

            var groups = new HuffmanGroup[groupCount];
            var greenAlphabet = 280 + (cacheBits > 0 ? 1 << cacheBits : 0);
            for (var i = 0; i < groupCount; i++)
            {
                groups[i] = new HuffmanGroup
                {
                    Green = ReadTree(greenAlphabet),
                    Red = ReadTree(256),
                    Blue = ReadTree(256),
                    Alpha = ReadTree(256),
                    Distance = ReadTree(40),
                };
            }

            return new HuffmanInfo(groups, meta, huffmanBits, SubSample(width, huffmanBits));
        }

        private Byte[] DecodePixels(Int32 width, Int32 height, Int32 cacheBits, HuffmanInfo huffman)
        {
            var count = width * height;
            var pixels = new Byte[count * 4];
            ref var pixelBase = ref pixels[0];
            var cache = cacheBits > 0 ? new UInt32[1 << cacheBits] : null;
            var cacheShift = 32 - cacheBits;
            var groups = huffman.Groups;
            var meta = huffman.Meta;
            var huffmanBits = huffman.Bits;
            var metaWidth = huffman.MetaWidth;
            var reader = _reader;
            var position = 0;
            var x = 0;
            var y = 0;
            var treeGreen = groups[0].Green;
            var treeRed = groups[0].Red;
            var treeBlue = groups[0].Blue;
            var treeAlpha = groups[0].Alpha;
            var treeDistance = groups[0].Distance;
            ref var greenTable = ref treeGreen.Table;
            ref var redTable = ref treeRed.Table;
            ref var blueTable = ref treeBlue.Table;
            ref var alphaTable = ref treeAlpha.Table;
            ref var distanceTable = ref treeDistance.Table;
            ref var fastGreen = ref treeGreen.Fast;
            ref var fastRed = ref treeRed.Fast;
            ref var fastBlue = ref treeBlue.Fast;
            ref var fastAlpha = ref treeAlpha.Fast;
            ref var fastDistance = ref treeDistance.Fast;
            var greenFastMask = treeGreen.FastMask;
            var redFastMask = treeRed.FastMask;
            var blueFastMask = treeBlue.FastMask;
            var alphaFastMask = treeAlpha.FastMask;
            var distanceFastMask = treeDistance.FastMask;
            var greenMask = treeGreen.Mask;
            var redMask = treeRed.Mask;
            var blueMask = treeBlue.Mask;
            var alphaMask = treeAlpha.Mask;
            var distanceMask = treeDistance.Mask;
            var greenBits = treeGreen.Bits;
            var redBits = treeRed.Bits;
            var blueBits = treeBlue.Bits;
            var alphaBits = treeAlpha.Bits;
            var distanceBits = treeDistance.Bits;
            var greenSymbol = treeGreen.Symbol;
            var redSymbol = treeRed.Symbol;
            var blueSymbol = treeBlue.Symbol;
            var alphaSymbol = treeAlpha.Symbol;
            var distanceSymbol = treeDistance.Symbol;
            var lastMetaIndex = -1;

            while (position < count)
            {
                if (huffmanBits != 0)
                {
                    // 熵图索引在每个 1<<bits 方块内不变，只在跨块时重算
                    var metaIndex = 4 * ((y >> huffmanBits) * metaWidth + (x >> huffmanBits));
                    if (metaIndex != lastMetaIndex)
                    {
                        if (metaIndex + 1 >= meta.Length) throw new InvalidDataException("The VP8L Huffman image is truncated.");
                        var groupIndex = meta[metaIndex] << 8 | meta[metaIndex + 1];
                        if (groupIndex >= groups.Length) throw new InvalidDataException("The VP8L Huffman group index is invalid.");
                        var next = groups[groupIndex];
                        treeGreen = next.Green;
                        treeRed = next.Red;
                        treeBlue = next.Blue;
                        treeAlpha = next.Alpha;
                        treeDistance = next.Distance;
                        greenTable = ref treeGreen.Table;
                        redTable = ref treeRed.Table;
                        blueTable = ref treeBlue.Table;
                        alphaTable = ref treeAlpha.Table;
                        distanceTable = ref treeDistance.Table;
                        fastGreen = ref treeGreen.Fast;
                        fastRed = ref treeRed.Fast;
                        fastBlue = ref treeBlue.Fast;
                        fastAlpha = ref treeAlpha.Fast;
                        fastDistance = ref treeDistance.Fast;
                        greenFastMask = treeGreen.FastMask;
                        redFastMask = treeRed.FastMask;
                        blueFastMask = treeBlue.FastMask;
                        alphaFastMask = treeAlpha.FastMask;
                        distanceFastMask = treeDistance.FastMask;
                        greenMask = treeGreen.Mask;
                        redMask = treeRed.Mask;
                        blueMask = treeBlue.Mask;
                        alphaMask = treeAlpha.Mask;
                        distanceMask = treeDistance.Mask;
                        greenBits = treeGreen.Bits;
                        redBits = treeRed.Bits;
                        blueBits = treeBlue.Bits;
                        alphaBits = treeAlpha.Bits;
                        distanceBits = treeDistance.Bits;
                        greenSymbol = treeGreen.Symbol;
                        redSymbol = treeRed.Symbol;
                        blueSymbol = treeBlue.Symbol;
                        alphaSymbol = treeAlpha.Symbol;
                        distanceSymbol = treeDistance.Symbol;
                        lastMetaIndex = metaIndex;
                    }
                }

                var green = greenBits == 0 ? greenSymbol : reader.ReadSymbol(ref fastGreen, greenFastMask, ref greenTable, greenMask, greenBits);
                if (green < 256)
                {
                    var red = redBits == 0 ? redSymbol : reader.ReadSymbol(ref fastRed, redFastMask, ref redTable, redMask, redBits);
                    var blue = blueBits == 0 ? blueSymbol : reader.ReadSymbol(ref fastBlue, blueFastMask, ref blueTable, blueMask, blueBits);
                    var alpha = alphaBits == 0 ? alphaSymbol : reader.ReadSymbol(ref fastAlpha, alphaFastMask, ref alphaTable, alphaMask, alphaBits);
                    // 一次 32 位写入代替四次字节写入，色缓存直接复用打包值
                    var packed = (UInt32)(red | green << 8 | blue << 16 | alpha << 24);
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref pixelBase, position * 4), packed);
                    if (cache != null)
                    {
                        var argb = SwapRedBlue(packed);
                        cache[(argb * ColorCacheHashMul) >> cacheShift] = argb;
                    }
                    position++;
                    if (++x == width)
                    {
                        x = 0;
                        y++;
                    }
                }
                else if (green < 280)
                {
                    var length = ReadLz77Value(green - 256);
                    var symbol = distanceBits == 0 ? distanceSymbol : reader.ReadSymbol(ref fastDistance, distanceFastMask, ref distanceTable, distanceMask, distanceBits);
                    var distanceCode = ReadLz77Value(symbol);
                    var distance = PlaneCodeToDistance(width, distanceCode);
                    if (distance > position || length > count - position) throw new InvalidDataException("The VP8L LZ77 reference is invalid.");

                    for (var i = 0; i < length; i++)
                    {
                        var src = (position - distance + i) * 4;
                        var dst = (position + i) * 4;
                        var packed = Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref pixelBase, src));
                        Unsafe.WriteUnaligned(ref Unsafe.Add(ref pixelBase, dst), packed);
                        if (cache != null)
                        {
                            var argb = SwapRedBlue(packed);
                            cache[(argb * ColorCacheHashMul) >> cacheShift] = argb;
                        }
                    }
                    position += length;
                    x += length;
                    if (x >= width)
                    {
                        y += x / width;
                        x %= width;
                    }
                }
                else
                {
                    var index = green - 280;
                    if (cache == null || index >= cache.Length) throw new InvalidDataException("The VP8L color cache index is invalid.");
                    var argb = cache[index];
                    var packed = SwapRedBlue(argb);
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref pixelBase, position * 4), packed);
                    cache[(argb * ColorCacheHashMul) >> cacheShift] = argb;
                    position++;
                    if (++x == width)
                    {
                        x = 0;
                        y++;
                    }
                }
            }

            return pixels;
        }

        private Int32 ReadLz77Value(Int32 symbol)
        {
            if (symbol < 0 || symbol >= 40) throw new InvalidDataException("The VP8L LZ77 symbol is invalid.");
            if (symbol < 4) return symbol + 1;

            var extraBits = (symbol - 2) >> 1;
            var offset = (2 + (symbol & 1)) << extraBits;

            return offset + _reader.ReadBits(extraBits) + 1;
        }

        private static Int32 PlaneCodeToDistance(Int32 width, Int32 code)
        {
            if (code > 120) return code - 120;

            var distCode = DistanceMap[code - 1];
            var yOffset = distCode >> 4;
            var xOffset = 8 - (distCode & 0xf);
            var distance = yOffset * width + xOffset;

            return distance >= 1 ? distance : 1;
        }

        private HuffmanTree ReadTree(Int32 alphabetSize)
        {
            if (_reader.ReadBits(1) != 0)
            {
                var numSymbols = _reader.ReadBits(1) + 1;
                var firstBits = _reader.ReadBits(1) == 0 ? 1 : 8;
                var first = _reader.ReadBits(firstBits);
                if (first >= alphabetSize) throw new InvalidDataException("The VP8L simple Huffman symbol is invalid.");
                if (numSymbols == 1) return HuffmanTree.Single(first);

                var second = _reader.ReadBits(8);
                if (second >= alphabetSize) throw new InvalidDataException("The VP8L simple Huffman symbol is invalid.");
                var lengths = new Byte[alphabetSize];
                lengths[first] = 1;
                lengths[second] = 1;

                return HuffmanTree.Create(lengths);
            }

            var numCodes = _reader.ReadBits(4) + 4;
            if (numCodes > 19) throw new InvalidDataException("The VP8L code length alphabet is invalid.");
            var codeLengthLengths = new Byte[19];
            for (var i = 0; i < numCodes; i++) codeLengthLengths[_order[i]] = (Byte)_reader.ReadBits(3);

            var codeLengthTree = HuffmanTree.Create(codeLengthLengths);
            var maxSymbol = alphabetSize;
            if (_reader.ReadBits(1) != 0)
            {
                var lengthBits = 2 + 2 * _reader.ReadBits(3);
                maxSymbol = 2 + _reader.ReadBits(lengthBits);
                if (maxSymbol > alphabetSize) throw new InvalidDataException("The VP8L Huffman alphabet is invalid.");
            }

            var lengths2 = new Byte[alphabetSize];
            var prev = 8;
            var symbol = 0;
            while (symbol < alphabetSize && maxSymbol-- > 0)
            {
                var codeLength = codeLengthTree.ReadSymbol(_reader);
                if (codeLength < 16)
                {
                    lengths2[symbol++] = (Byte)codeLength;
                    if (codeLength != 0) prev = codeLength;
                }
                else
                {
                    var slot = codeLength - 16;
                    if (slot > 2) throw new InvalidDataException("The VP8L code length is invalid.");
                    var repeat = _reader.ReadBits(_repeatBits[slot]) + _repeatOffsets[slot];
                    if (symbol + repeat > alphabetSize) throw new InvalidDataException("The VP8L code length repeat is invalid.");
                    var value = codeLength == 16 ? prev : 0;
                    for (var i = 0; i < repeat; i++) lengths2[symbol++] = (Byte)value;
                }
            }

            return HuffmanTree.Create(lengths2);
        }

        private Byte[] InverseTransform(Transform transform, Byte[] pixels, Int32 height)
        {
            switch (transform.Type)
            {
                case 0:
                    InversePredictor(transform, pixels, height);
                    return pixels;
                case 1:
                    InverseColor(transform, pixels, height);
                    return pixels;
                case 2:
                    InverseSubtractGreen(pixels);
                    return pixels;
                case 3:
                    return InverseColorIndex(transform, pixels, height);
                default:
                    throw new InvalidDataException("The VP8L transform type is invalid.");
            }
        }

        private static void InversePredictor(Transform transform, Byte[] pixels, Int32 height)
        {
            var width = transform.OldWidth;
            if (width == 0 || height == 0) return;

            var mask = (1 << transform.Bits) - 1;
            var tilesPerRow = SubSample(width, transform.Bits);
            var p = 4;

            pixels[3] = (Byte)(pixels[3] + 255);
            for (var x = 1; x < width; x++)
            {
                AddPixel(pixels, p, pixels, p - 4);
                p += 4;
            }

            var top = 0;
            for (var y = 1; y < height; y++)
            {
                AddPixel(pixels, p, pixels, top);
                p += 4;
                top += 4;

                var q = 4 * ((y >> transform.Bits) * tilesPerRow);
                var predictor = transform.Data[q + 1] & 0x0f;
                q += 4;
                var x = 1;
                while (x < width)
                {
                    if ((x & mask) == 0)
                    {
                        predictor = transform.Data[q + 1] & 0x0f;
                        q += 4;
                    }

                    // 同一预测模式在方块内连续，按方块走专用循环，省掉逐像素的分支与调用
                    var end = Math.Min(width, (x | mask) + 1);
                    switch (predictor)
                    {
                        case 0:
                            for (; x < end; x++) { pixels[p + 3] = (Byte)(pixels[p + 3] + 255); p += 4; top += 4; }
                            break;
                        case 1:
                            for (; x < end; x++) { AddPixel(pixels, p, pixels, p - 4); p += 4; top += 4; }
                            break;
                        case 2:
                            for (; x < end; x++) { AddPixel(pixels, p, pixels, top); p += 4; top += 4; }
                            break;
                        case 3:
                            for (; x < end; x++) { AddPixel(pixels, p, pixels, top + 4); p += 4; top += 4; }
                            break;
                        case 4:
                            for (; x < end; x++) { AddPixel(pixels, p, pixels, top - 4); p += 4; top += 4; }
                            break;
                        case 5:
                            for (; x < end; x++) { AddComponentAverage3(pixels, p, p - 4, top, top + 4); p += 4; top += 4; }
                            break;
                        case 6:
                            for (; x < end; x++) { AddComponentAverage2(pixels, p, p - 4, top - 4); p += 4; top += 4; }
                            break;
                        case 7:
                            for (; x < end; x++) { AddComponentAverage2(pixels, p, p - 4, top); p += 4; top += 4; }
                            break;
                        case 8:
                            for (; x < end; x++) { AddComponentAverage2(pixels, p, top - 4, top); p += 4; top += 4; }
                            break;
                        case 9:
                            for (; x < end; x++) { AddComponentAverage2(pixels, p, top, top + 4); p += 4; top += 4; }
                            break;
                        case 10:
                            for (; x < end; x++) { AddComponentAverage4(pixels, p, p - 4, top - 4, top, top + 4); p += 4; top += 4; }
                            break;
                        case 11:
                            for (; x < end; x++) { AddComponentSelect(pixels, p, p - 4, top, top - 4); p += 4; top += 4; }
                            break;
                        case 12:
                            for (; x < end; x++) { AddComponentClampFull(pixels, p, p - 4, top, top - 4); p += 4; top += 4; }
                            break;
                        case 13:
                            for (; x < end; x++) { AddComponentClampHalf(pixels, p, p - 4, top, top - 4); p += 4; top += 4; }
                            break;
                        default:
                            throw new InvalidDataException("The VP8L predictor mode is invalid.");
                    }
                }
            }
        }

        private static void InverseColor(Transform transform, Byte[] pixels, Int32 height)
        {
            var width = transform.OldWidth;
            if (width == 0 || height == 0) return;

            var bits = transform.Bits;
            var tileWidth = 1 << bits;
            var tilesPerRow = SubSample(width, bits);
            var data = transform.Data;
            ref var pixelRef = ref pixels[0];
            ref var dataRef = ref data[0];
            var p = 0;
            for (var y = 0; y < height; y++)
            {
                var tile = (y >> bits) * tilesPerRow;
                for (var x = 0; x < width;)
                {
                    // 同一瓦片共用三个变换系数，按瓦片取出后整块处理
                    var q = tile * 4;
                    var redToBlue = unchecked((SByte)Unsafe.Add(ref dataRef, q));
                    var greenToBlue = unchecked((SByte)Unsafe.Add(ref dataRef, q + 1));
                    var greenToRed = unchecked((SByte)Unsafe.Add(ref dataRef, q + 2));
                    var end = Math.Min(width, x + tileWidth);
#if NET8_0_OR_GREATER
                    if (Avx2.IsSupported)
                    {
                        // 8 个像素一批：同一瓦片系数不变，字节先符号扩展成 32 位再按定点乘加
                        var greenToRedWide = Vector256.Create((Int32)greenToRed);
                        var greenToBlueWide = Vector256.Create((Int32)greenToBlue);
                        var redToBlueWide = Vector256.Create((Int32)redToBlue);
                        var byteMask = Vector256.Create(unchecked((Int32)0xFF));
                        var keepAlphaGreen = Vector256.Create(unchecked((Int32)0xFF00FF00));
                        for (; x + 8 <= end; x += 8, p += 32)
                        {
                            ref var block = ref Unsafe.Add(ref pixelRef, p);
                            var value = Unsafe.ReadUnaligned<Vector256<Int32>>(ref block);
                            var green = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(value, 16), 24);
                            var red = (value & byteMask) + Vector256.ShiftRightArithmetic(greenToRedWide * green, 5);
                            var blue = (Vector256.ShiftRightLogical(value, 16) & byteMask) + Vector256.ShiftRightArithmetic(greenToBlueWide * green, 5);
                            var redByte = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(red, 24), 24);
                            blue += Vector256.ShiftRightArithmetic(redToBlueWide * redByte, 5);
                            Vector256.StoreUnsafe((value & keepAlphaGreen) | (red & byteMask) | ((blue & byteMask) << 16), ref Unsafe.As<Byte, Int32>(ref block));
                        }
                    }
#endif
                    for (; x < end; x++)
                    {
                        ref var pixel = ref Unsafe.Add(ref pixelRef, p);
                        var packed = Unsafe.ReadUnaligned<UInt32>(ref pixel);
                        var green = unchecked((SByte)(Byte)(packed >> 8));
                        var red = (Int32)(packed & 0xFF) + ((greenToRed * green) >> 5);
                        var blue = (Int32)((packed >> 16) & 0xFF) + ((greenToBlue * green) >> 5);
                        blue += (redToBlue * unchecked((SByte)(Byte)red)) >> 5;
                        Unsafe.WriteUnaligned(ref pixel, (packed & 0xFF00FF00u) | (UInt32)(Byte)red | (UInt32)(Byte)blue << 16);
                        p += 4;
                    }
                    tile++;
                }
            }
        }

        private static void InverseSubtractGreen(Byte[] pixels)
        {
            var p = 0;
#if NET8_0_OR_GREATER
            if (Avx2.IsSupported)
            {
                // 每 16 字节（4 像素）把 G 广播到 R、B 槽位，再整字节相加
                var shuffle = Vector256.Create(
                    (Byte)1, 0x80, 1, 0x80, 5, 0x80, 5, 0x80, 9, 0x80, 9, 0x80, 13, 0x80, 13, 0x80,
                    (Byte)1, 0x80, 1, 0x80, 5, 0x80, 5, 0x80, 9, 0x80, 9, 0x80, 13, 0x80, 13, 0x80);
                ref var origin = ref pixels[0];
                for (; p + 32 <= pixels.Length; p += 32)
                {
                    var value = Vector256.LoadUnsafe(ref Unsafe.Add(ref origin, p));
                    Vector256.StoreUnsafe(value + Avx2.Shuffle(value, shuffle), ref Unsafe.Add(ref origin, p));
                }
            }
#endif
            for (; p < pixels.Length; p += 4)
            {
                var green = pixels[p + 1];
                pixels[p] = (Byte)(pixels[p] + green);
                pixels[p + 2] = (Byte)(pixels[p + 2] + green);
            }
        }

        private static Byte[] InverseColorIndex(Transform transform, Byte[] pixels, Int32 height)
        {
            var width = transform.OldWidth;
            var palette = transform.Data;
            if (transform.Bits == 0)
            {
                for (var p = 0; p < pixels.Length; p += 4)
                {
                    var index = pixels[p + 1] * 4;
                    pixels[p] = palette[index];
                    pixels[p + 1] = palette[index + 1];
                    pixels[p + 2] = palette[index + 2];
                    pixels[p + 3] = palette[index + 3];
                }
                return pixels;
            }

            var bitsPerPixel = 8 >> transform.Bits;
            var pixelsPerByte = 1 << transform.Bits;
            var valueMask = (1 << bitsPerPixel) - 1;
            var xMask = pixelsPerByte - 1;
            var dst = new Byte[width * height * 4];
            var src = 0;
            var d = 0;
            for (var y = 0; y < height; y++)
            {
                var value = 0;
                for (var x = 0; x < width; x++)
                {
                    if ((x & xMask) == 0) value = pixels[src++ * 4 + 1];
                    var index = (value & valueMask) * 4;
                    dst[d] = palette[index];
                    dst[d + 1] = palette[index + 1];
                    dst[d + 2] = palette[index + 2];
                    dst[d + 3] = palette[index + 3];
                    value >>= bitsPerPixel;
                    d += 4;
                }
            }

            return dst;
        }

        private static Byte[] ExpandPalette(Byte[] pixels, Int32 numColors)
        {
            var palette = new Byte[1024];
            Array.Copy(pixels, palette, Math.Min(pixels.Length, palette.Length));
            for (var p = 4; p < numColors * 4; p++)
            {
                palette[p] = (Byte)(palette[p] + palette[p - 4]);
            }

            return palette;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static UInt32 ReadPixel(Byte[] pixels, Int32 offset) => Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref pixels[0], offset));

        /// <summary>逐字节无进位相加：低 7 位分别相加，再补回各自的最高位，等价于四次 Byte 加法</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static UInt32 AddBytes(UInt32 a, UInt32 b) => ((a & 0x7F7F7F7Fu) + (b & 0x7F7F7F7Fu)) ^ ((a ^ b) & 0x80808080u);

        /// <summary>逐字节向下取整平均，低位错开避免跨字节进位</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static UInt32 AverageBytes(UInt32 a, UInt32 b) => (a & b) + (((a ^ b) & 0xFEFEFEFEu) >> 1);

        /// <summary>把一个 4 通道打包值逐字节加到目标像素上</summary>
        private static void AddComponent(Byte[] pixels, Int32 p, UInt32 value)
        {
            ref var destination = ref Unsafe.Add(ref pixels[0], p);
            Unsafe.WriteUnaligned(ref destination, AddBytes(Unsafe.ReadUnaligned<UInt32>(ref destination), value));
        }

        private static void AddPixel(Byte[] dst, Int32 dstOffset, Byte[] src, Int32 srcOffset) => AddComponent(dst, dstOffset, ReadPixel(src, srcOffset));

        private static void AddComponentAverage2(Byte[] pixels, Int32 p, Int32 a, Int32 b) => AddComponent(pixels, p, AverageBytes(ReadPixel(pixels, a), ReadPixel(pixels, b)));

        private static void AddComponentAverage3(Byte[] pixels, Int32 p, Int32 a, Int32 b, Int32 c) => AddComponent(pixels, p, AverageBytes(AverageBytes(ReadPixel(pixels, a), ReadPixel(pixels, c)), ReadPixel(pixels, b)));

        private static void AddComponentAverage4(Byte[] pixels, Int32 p, Int32 a, Int32 b, Int32 c, Int32 d) => AddComponent(pixels, p, AverageBytes(AverageBytes(ReadPixel(pixels, a), ReadPixel(pixels, b)), AverageBytes(ReadPixel(pixels, c), ReadPixel(pixels, d))));

        private static void AddComponentSelect(Byte[] pixels, Int32 p, Int32 left, Int32 top, Int32 topLeft)
        {
            // 规范按 4 个通道的 |left-tl| - |top-tl| 之和决定，不是逐通道各投一票
            var score = 0;
            for (var i = 0; i < 4; i++)
            {
                score += Math.Abs(pixels[left + i] - pixels[topLeft + i]) - Math.Abs(pixels[top + i] - pixels[topLeft + i]);
            }

            var source = score <= 0 ? top : left;
            for (var i = 0; i < 4; i++) pixels[p + i] = (Byte)(pixels[p + i] + pixels[source + i]);
        }

        private static void AddComponentClampFull(Byte[] pixels, Int32 p, Int32 left, Int32 top, Int32 topLeft)
        {
            for (var i = 0; i < 4; i++)
            {
                var value = pixels[left + i] + pixels[top + i] - pixels[topLeft + i];
                pixels[p + i] = (Byte)(pixels[p + i] + (value < 0 ? 0 : value > 255 ? 255 : value));
            }
        }

        private static void AddComponentClampHalf(Byte[] pixels, Int32 p, Int32 left, Int32 top, Int32 topLeft)
        {
            for (var i = 0; i < 4; i++)
            {
                var average = (pixels[left + i] + pixels[top + i]) >> 1;
                var value = average + ((average - pixels[topLeft + i]) / 2);
                pixels[p + i] = (Byte)(pixels[p + i] + (value < 0 ? 0 : value > 255 ? 255 : value));
            }
        }

        /// <summary>互换首尾字节：内存序 R,G,B,A 与取值 ARGB 之间转换（自身即为逆运算）</summary>
        /// <param name="value">待转换的打包像素</param>
        /// <returns>转换结果</returns>
        private static UInt32 SwapRedBlue(UInt32 value) => (value & 0xFF00FF00) | ((value & 0xFF) << 16) | ((value >> 16) & 0xFF);

        private static Int32 SubSample(Int32 size, Int32 bits) => bits == 0 ? size : (size + (1 << bits) - 1) >> bits;
    }

    private sealed class Transform
    {
        public Int32 Type { get; set; }

        public Int32 OldWidth { get; set; }

        public Int32 Bits { get; set; }

        public Byte[] Data { get; set; }
    }

    private sealed class HuffmanInfo
    {
        public HuffmanInfo(HuffmanGroup[] groups, Byte[] meta, Int32 bits, Int32 metaWidth)
        {
            Groups = groups;
            Meta = meta;
            Bits = bits;
            MetaWidth = metaWidth;
        }

        public HuffmanGroup[] Groups { get; }

        public Byte[] Meta { get; }

        public Int32 Bits { get; }

        public Int32 MetaWidth { get; }
    }

    private sealed class HuffmanGroup
    {
        public HuffmanTree Green { get; set; }

        public HuffmanTree Red { get; set; }

        public HuffmanTree Blue { get; set; }

        public HuffmanTree Alpha { get; set; }

        public HuffmanTree Distance { get; set; }
    }

    private sealed class HuffmanTree
    {
        private readonly Int32[] _table;
        private readonly Int32[] _fast;
        private readonly Int32 _fastMask;
        private readonly Int32 _bits;
        private readonly Int32 _symbol;
        private readonly UInt64 _mask;
        private HuffmanTree(Int32 symbol)
        {
            _symbol = symbol;
            _bits = 0;
        }

        private HuffmanTree(Int32[] table, Int32 bits)
        {
            _table = table;
            _bits = bits;
            _mask = (1UL << bits) - 1;

            // 两级快表：先按低 8 位查一级表，短码一次命中；长码再落回全表，避免每次符号都访问 2^15 项大表
            if (bits <= 8)
            {
                _fast = table;
                _fastMask = (1 << bits) - 1;
            }
            else
            {
                var fast = new Int32[256];
                for (var i = 0; i < fast.Length; i++)
                {
                    var entry = table[i];
                    fast[i] = entry >= 0 && (entry & 0x1F) <= 8 ? entry : -1;
                }
                _fast = fast;
                _fastMask = 0xFF;
            }
        }

        public static HuffmanTree Single(Int32 symbol) => new(symbol);

        private static Int32 _emptyTable;

        /// <summary>全表首元素引用，供解码主循环免数组边界检查取用；单符号树返回可安全取引用的空表</summary>
        public ref Int32 Table => ref (_table != null ? ref _table[0] : ref _emptyTable);

        /// <summary>一级快表首元素引用；单符号树返回可安全取引用的空表</summary>
        public ref Int32 Fast => ref (_fast != null ? ref _fast[0] : ref _emptyTable);

        /// <summary>一级快表的掩码</summary>
        public Int32 FastMask => _fastMask;

        /// <summary>快表位宽对应的掩码</summary>
        public UInt64 Mask => _mask;

        /// <summary>快表位宽；为 0 表示单符号树</summary>
        public Int32 Bits => _bits;

        /// <summary>单符号树固定输出的符号</summary>
        public Int32 Symbol => _symbol;

        public static HuffmanTree Create(Byte[] lengths)
        {
            var maxLength = 0;
            var count = 0;
            var last = -1;
            for (var i = 0; i < lengths.Length; i++)
            {
                var length = lengths[i];
                if (length > 0)
                {
                    count++;
                    last = i;
                    if (length > maxLength) maxLength = length;
                }
            }
            if (count == 0 || maxLength > 15) throw new InvalidDataException("The VP8L Huffman tree is invalid.");
            if (count == 1) return Single(last);

            var counts = new Int32[maxLength + 1];
            foreach (var length in lengths)
            {
                if (length > 0) counts[length]++;
            }
            counts[0] = 0;

            var nextCode = new Int32[maxLength + 1];
            var code = 0;
            for (var length = 1; length <= maxLength; length++)
            {
                code = (code + counts[length - 1]) << 1;
                nextCode[length] = code;
            }

            var tableSize = 1 << maxLength;
            var table = new Int32[tableSize];
            for (var i = 0; i < table.Length; i++) table[i] = -1;

            for (var symbol = 0; symbol < lengths.Length; symbol++)
            {
                var length = lengths[symbol];
                if (length == 0) continue;

                var reverse = ReverseBits(nextCode[length]++, length);
                var step = 1 << length;
                for (var i = reverse; i < tableSize; i += step) table[i] = symbol << 5 | length;
            }

            return new HuffmanTree(table, maxLength);
        }

        public Int32 ReadSymbol(BitReader reader) => _bits == 0 ? _symbol : reader.ReadSymbol(_fast, _fastMask, _table, _mask, _bits);
        private static Int32 ReverseBits(Int32 value, Int32 bits)
        {
            var result = 0;
            for (var i = 0; i < bits; i++)
            {
                result = result << 1 | value & 1;
                value >>= 1;
            }

            return result;
        }
    }

    private sealed class BitReader
    {
        private readonly ReadOnlyMemory<Byte> _data;
        private readonly Byte[] _array;
        private readonly Int32 _start;
        private readonly Int32 _length;
        private UInt64 _buffer;
        private Int32 _count;
        private Int32 _byte;

        public BitReader(ReadOnlyMemory<Byte> data)
        {
            _data = data;
            if (MemoryMarshal.TryGetArray(data, out var segment) && segment.Array != null)
            {
                _array = segment.Array;
                _start = segment.Offset;
                _length = segment.Count;
            }
        }

        public Int32 ReadBits(Int32 count)
        {
            if (count < 0 || count > 24) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return 0;

            Fill(count, true);

            var value = (Int32)(_buffer & ((1UL << count) - 1));
            _buffer >>= count;
            _count -= count;

            return value;
        }

        public Int32 PeekBits(Int32 count)
        {
            if (count == 0) return 0;

            // 流末尾按 0 补齐，与逐位实现一致：最后一个符号可能不足位宽
            Fill(count, false);

            return (Int32)(_buffer & ((1UL << count) - 1));
        }

        /// <summary>两级快表取一个符号：低 8 位一次命中短码，长码再查全表</summary>
        /// <param name="fast">一级快表</param>
        /// <param name="fastMask">一级快表掩码</param>
        /// <param name="table">全表</param>
        /// <param name="mask">全表掩码</param>
        /// <param name="bits">全表位宽</param>
        /// <returns>解出的符号</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Int32 ReadSymbol(Int32[] fast, Int32 fastMask, Int32[] table, UInt64 mask, Int32 bits) => ReadSymbol(ref fast[0], fastMask, ref table[0], mask, bits);

        /// <summary>两级快表取一个符号，热点循环用引用访问免数组边界检查</summary>
        /// <param name="fast">一级快表首元素引用</param>
        /// <param name="fastMask">一级快表掩码</param>
        /// <param name="table">全表首元素引用</param>
        /// <param name="mask">全表掩码</param>
        /// <param name="bits">全表位宽</param>
        /// <returns>解出的符号</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Int32 ReadSymbol(ref Int32 fast, Int32 fastMask, ref Int32 table, UInt64 mask, Int32 bits)
        {
            if (_count < 8) Fill(8, false);
            if (_count >= 8)
            {
                var entry = Unsafe.Add(ref fast, (Int32)(_buffer & (UInt64)fastMask));
                if (entry >= 0)
                {
                    var length = entry & 0x1f;
                    _buffer >>= length;
                    _count -= length;

                    return entry >> 5;
                }
            }

            if (_count < bits) Fill(bits, false);
            var slow = Unsafe.Add(ref table, (Int32)(_buffer & mask));
            if (slow < 0) throw new InvalidDataException("The VP8L Huffman code is invalid.");

            var size = slow & 0x1f;
            _buffer >>= size;
            _count -= size;

            return slow >> 5;
        }

        public void Skip(Int32 count)
        {
            if (count <= 0) return;

            Fill(count, false);
            _buffer >>= count;
            _count -= count;
        }

        /// <summary>按需补位：缓冲区内直接读 4 字节，比逐字节装入少 3 次循环与边界判断</summary>
        private void Fill(Int32 needed, Boolean strict)
        {
            if (_count >= needed) return;

            if (_array != null)
            {
                ref var origin = ref _array[0];
                while (_byte + 4 <= _length && _count < needed)
                {
                    var chunk = Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref origin, _start + _byte));
                    _buffer |= (UInt64)chunk << _count;
                    _byte += 4;
                    _count += 32;
                }

                while (_count < needed && _byte < _length)
                {
                    _buffer |= (UInt64)Unsafe.Add(ref origin, _start + _byte) << _count;
                    _byte++;
                    _count += 8;
                }
            }
            else
            {
                var span = _data.Span;
                while (_count < needed && _byte < span.Length)
                {
                    _buffer |= (UInt64)span[_byte++] << _count;
                    _count += 8;
                }
            }

            if (strict && _count < needed) throw new InvalidDataException("The VP8L bitstream is truncated.");
        }
    }
}
