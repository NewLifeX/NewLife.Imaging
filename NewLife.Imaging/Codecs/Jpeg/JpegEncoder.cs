using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace NewLife.Imaging.Codecs.Jpeg;

/// <summary>JPEG 编码器</summary>
/// <remarks>输出 baseline 或渐进式 JPEG：灰度、YCbCr 4:2:0/4:4:4 或 CMYK，标准 Huffman 表，质量 1~100。</remarks>
internal static class JpegEncoder
{
    private static readonly JpegHuffmanEncoder _dcLuminance = new(JpegShared.LuminanceDcBits, JpegShared.LuminanceDcValues);
    private static readonly JpegHuffmanEncoder _acLuminance = new(JpegShared.LuminanceAcBits, JpegShared.LuminanceAcValues);
    private static readonly JpegHuffmanEncoder _dcChrominance = new(JpegShared.ChrominanceDcBits, JpegShared.ChrominanceDcValues);
    private static readonly JpegHuffmanEncoder _acChrominance = new(JpegShared.ChrominanceAcBits, JpegShared.ChrominanceAcValues);
    private static readonly Byte[] _exifPrefix = [0x45, 0x78, 0x69, 0x66, 0, 0];
    private static readonly Byte[] _xmpPrefix = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
    private static readonly Byte[] _photoshopPrefix = Encoding.ASCII.GetBytes("Photoshop 3.0\0");

    /// <summary>编码图像帧为 JPEG 数据</summary>
    public static Byte[] Encode(ImageFrame frame, Int32 quality, ImageMetadata metadata = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var output = new CodecBufferWriter(EstimateCapacity(frame));
        Encode(frame, output, quality, metadata);

        return output.ToArray();
    }

    /// <summary>编码图像帧写入目标缓冲</summary>
#if NET8_0_OR_GREATER
    // 单次编码就是完整工作负载，直接走全优化编译，避免分级编译把首个调用留在未优化代码
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> output, Int32 quality, ImageMetadata metadata = null, Boolean progressive = false, JpegSubsampling? subsampling = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (output == null) throw new ArgumentNullException(nameof(output));
        if (quality < 1 || quality > 100) throw new ArgumentOutOfRangeException(nameof(quality), quality, "Quality must be between 1 and 100");

        var width = frame.Width;
        var height = frame.Height;
        if (frame.Format == PixelFormat.Cmyk32)
        {
            EncodeCmyk(frame, output, quality, metadata, progressive);
            return;
        }

        var gray = frame.Format == PixelFormat.Gray8;
        var pixelCount = width * height;

        var pool = ArrayPool<Byte>.Shared;
        var row = pool.Rent(width * 3);
        var yPlane = pool.Rent(pixelCount);
        Byte[] cbPlane = null, crPlane = null, downCb = null, downCr = null;
        try
        {
            // 默认高质量使用 4:4:4 保留色度细节，普通质量使用 4:2:0 减小体积
            var mode = subsampling ?? (quality < 95 ? JpegSubsampling.Yuv420 : JpegSubsampling.Yuv444);
            var use420 = !gray && mode == JpegSubsampling.Yuv420;
            var use422 = !gray && mode == JpegSubsampling.Yuv422;
            var chromaWidth = use420 || use422 ? (width + 1) / 2 : width;
            var chromaHeight = use420 ? (height + 1) / 2 : height;

            if (!gray)
            {
                cbPlane = pool.Rent(pixelCount);
                crPlane = pool.Rent(pixelCount);
            }

            if (use420)
            {
                // 4:2:0 直接按 2×2 块生成半分辨率色度，省掉全分辨率 Cb/Cr 平面与降采样
                downCb = pool.Rent(chromaWidth * chromaHeight);
                downCr = pool.Rent(chromaWidth * chromaHeight);
                EncodeYcbcr420(frame, width, height, yPlane, downCb, downCr, chromaWidth, row, pool);
            }
            else
            {
                // 逐行读取源帧，直接生成 Y/Cb/Cr 平面，不再保留整幅 RGB 中间缓冲
                for (var y = 0; y < height; y++)
                {
                    ImageFrameRgb.ReadRow(frame, y, row);

                    var offset = y * width;
                    for (var x = 0; x < width; x++)
                    {
                        var i = x * 3;
                        var r = row[i];
                        var g = row[i + 1];
                        var b = row[i + 2];

                        // 定点 RGB→YCbCr，与浮点实现相差不超过 1 级
                        yPlane[offset + x] = Clamp((19595 * r + 38470 * g + 7471 * b + 32768) >> 16);
                        if (!gray)
                        {
                            cbPlane[offset + x] = Clamp((-11059 * r - 21709 * g + 32768 * b + 8421376) >> 16);
                            crPlane[offset + x] = Clamp((32768 * r - 27439 * g - 5329 * b + 8421376) >> 16);
                        }
                    }
                }

                if (use422)
                {
                    downCb = pool.Rent(chromaWidth * chromaHeight);
                    downCr = pool.Rent(chromaWidth * chromaHeight);
                    DownsampleHorizontal(cbPlane, width, height, downCb, chromaWidth);
                    DownsampleHorizontal(crPlane, width, height, downCr, chromaWidth);
                }
            }
            var cb = gray ? null : use420 || use422 ? downCb : cbPlane;
            var cr = gray ? null : use420 || use422 ? downCr : crPlane;

            var quantLuminance = BuildQuantTable(JpegShared.LuminanceQuant, quality);
            var quantChrominance = BuildQuantTable(JpegShared.ChrominanceQuant, quality);
            var invLuminance = BuildInverseTable(quantLuminance);
            var invChrominance = BuildInverseTable(quantChrominance);

            WriteSOI(output);
            WriteApp0(output, metadata?.DpiX ?? 0, metadata?.DpiY ?? 0);
            WriteMetadata(output, metadata);
            WriteDqt(output, quantLuminance, 0);
            if (!gray) WriteDqt(output, quantChrominance, 1);

            if (progressive)
            {
                EncodeProgressiveColor(output, width, height, gray, mode, yPlane, cb, cr, chromaWidth, chromaHeight, invLuminance, invChrominance);
                return;
            }

            WriteSof0(output, width, height, gray, mode);
            WriteDht(output, gray);
            WriteSos(output, gray);

            var writer = new JpegBitWriter(output);
            var previous = new Int32[3];
            var maxH = use420 || use422 ? 2 : 1;
            var maxV = use420 ? 2 : 1;
            var mcuWidth = maxH * 8;
            var mcuHeight = maxV * 8;
            var mcusX = (width + mcuWidth - 1) / mcuWidth;
            var mcusY = (height + mcuHeight - 1) / mcuHeight;

            for (var mcuY = 0; mcuY < mcusY; mcuY++)
            {
                for (var mcuX = 0; mcuX < mcusX; mcuX++)
                {
                    for (var v = 0; v < maxV; v++)
                    {
                        for (var h = 0; h < maxH; h++)
                        {
                            EncodeBlock(yPlane, width, height, mcuX * mcuWidth + h * 8, mcuY * mcuHeight + v * 8, invLuminance, _dcLuminance, _acLuminance, writer, ref previous[0]);
                        }
                    }

                    if (!gray)
                    {
                        EncodeBlock(cb, chromaWidth, chromaHeight, mcuX * 8, mcuY * 8, invChrominance, _dcChrominance, _acChrominance, writer, ref previous[1]);
                        EncodeBlock(cr, chromaWidth, chromaHeight, mcuX * 8, mcuY * 8, invChrominance, _dcChrominance, _acChrominance, writer, ref previous[2]);
                    }
                }
            }

            writer.Flush();
            output.WriteByteValue(0xFF);
            output.WriteByteValue(0xD9);
        }
        finally
        {
            if (downCr != null) pool.Return(downCr);
            if (downCb != null) pool.Return(downCb);
            if (crPlane != null) pool.Return(crPlane);
            if (cbPlane != null) pool.Return(cbPlane);
            pool.Return(yPlane);
            pool.Return(row);
        }
    }

    private static void EncodeCmyk(ImageFrame frame, IBufferWriter<Byte> output, Int32 quality, ImageMetadata metadata, Boolean progressive)
    {
        var width = frame.Width;
        var height = frame.Height;
        var pixelCount = width * height;
        var pool = ArrayPool<Byte>.Shared;
        var cPlane = pool.Rent(pixelCount);
        var mPlane = pool.Rent(pixelCount);
        var yPlane = pool.Rent(pixelCount);
        var kPlane = pool.Rent(pixelCount);
        try
        {
            var pixels = frame.GetPixelSpan();
            for (var i = 0; i < pixelCount; i++)
            {
                var offset = i * 4;
                // Adobe CMYK JPEG 约定：CMY 反相存储，K 保持原值
                cPlane[i] = (Byte)(255 - pixels[offset]);
                mPlane[i] = (Byte)(255 - pixels[offset + 1]);
                yPlane[i] = (Byte)(255 - pixels[offset + 2]);
                kPlane[i] = (Byte)(255 - pixels[offset + 3]);
            }

            var quantLuminance = BuildQuantTable(JpegShared.LuminanceQuant, quality);
            var invLuminance = BuildInverseTable(quantLuminance);

            WriteSOI(output);
            WriteApp0(output, metadata?.DpiX ?? 0, metadata?.DpiY ?? 0);
            WriteApp14Cmyk(output);
            WriteMetadata(output, metadata);
            WriteDqt(output, quantLuminance, 0);
            if (progressive)
            {
                EncodeProgressiveCmyk(output, width, height, cPlane, mPlane, yPlane, kPlane, invLuminance);
                return;
            }

            WriteSof0Cmyk(output, width, height);
            WriteDht(output, true);
            WriteSosCmyk(output);

            var writer = new JpegBitWriter(output);
            var previous = new Int32[4];
            var mcusX = (width + 7) / 8;
            var mcusY = (height + 7) / 8;
            for (var mcuY = 0; mcuY < mcusY; mcuY++)
            {
                for (var mcuX = 0; mcuX < mcusX; mcuX++)
                {
                    var x = mcuX * 8;
                    var y = mcuY * 8;
                    EncodeBlock(cPlane, width, height, x, y, invLuminance, _dcLuminance, _acLuminance, writer, ref previous[0]);
                    EncodeBlock(mPlane, width, height, x, y, invLuminance, _dcLuminance, _acLuminance, writer, ref previous[1]);
                    EncodeBlock(yPlane, width, height, x, y, invLuminance, _dcLuminance, _acLuminance, writer, ref previous[2]);
                    EncodeBlock(kPlane, width, height, x, y, invLuminance, _dcLuminance, _acLuminance, writer, ref previous[3]);
                }
            }

            writer.Flush();
            output.WriteByteValue(0xFF);
            output.WriteByteValue(0xD9);
        }
        finally
        {
            pool.Return(kPlane);
            pool.Return(yPlane);
            pool.Return(mPlane);
            pool.Return(cPlane);
        }
    }

    private static void WriteApp14Cmyk(IBufferWriter<Byte> output)
    {
        var payload = new Byte[12];
        Encoding.ASCII.GetBytes("Adobe").CopyTo(payload, 0);
        payload[5] = 0;
        payload[6] = 100;
        payload[11] = 0;

        WriteMarker(output, 0xEE, payload);
    }

    private static void WriteSof0Cmyk(IBufferWriter<Byte> output, Int32 width, Int32 height)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xC0);
        WriteU16(output, 20);
        output.WriteByteValue(8);
        WriteU16(output, height);
        WriteU16(output, width);
        output.WriteByteValue(4);
        for (var i = 0; i < 4; i++)
        {
            output.WriteByteValue((Byte)(i + 1));
            output.WriteByteValue(0x11);
            output.WriteByteValue(0);
        }
    }

    private static void WriteSosCmyk(IBufferWriter<Byte> output)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xDA);
        WriteU16(output, 14);
        output.WriteByteValue(4);
        for (var i = 0; i < 4; i++)
        {
            output.WriteByteValue((Byte)(i + 1));
            output.WriteByteValue(0x00);
        }
        output.WriteByteValue(0);
        output.WriteByteValue(63);
        output.WriteByteValue(0);
    }

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var length = (Int64)frame.Width * frame.Height / 4 + 4096;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }

    /// <summary>把一行 24 位 RGB 转成亮度平面的一段；亮度权重之和为 65536，结果必然落在 0~255，无需钳制</summary>
#if NET8_0_OR_GREATER
    private static readonly Vector256<Byte> _chromaExpandMask = Vector256.Create(
        (Byte)0, 1, 2, 0x80, 3, 4, 5, 0x80, 6, 7, 8, 0x80, 9, 10, 11, 0x80,
        (Byte)0, 1, 2, 0x80, 3, 4, 5, 0x80, 6, 7, 8, 0x80, 9, 10, 11, 0x80);
    private static readonly Vector256<Int32> _chromaChannel = Vector256.Create(0xFF);
    private static readonly Vector256<Int32> _chromaRound = Vector256.Create(2);
    private static readonly Vector256<Int32> _chromaBias = Vector256.Create(8421376);
    private static readonly Vector256<Int32> _chromaCbR = Vector256.Create(-11059);
    private static readonly Vector256<Int32> _chromaCbG = Vector256.Create(-21709);
    private static readonly Vector256<Int32> _chromaCbB = Vector256.Create(32768);
    private static readonly Vector256<Int32> _chromaCrR = Vector256.Create(32768);
    private static readonly Vector256<Int32> _chromaCrG = Vector256.Create(-27439);
    private static readonly Vector256<Int32> _chromaCrB = Vector256.Create(-5329);
    private static readonly Vector256<Int32> _chromaUpper = Vector256.Create(255);

    /// <summary>一次处理 4 个色度像素：两行各 8 个源像素按 2×2 求平均后转 Cb/Cr</summary>
    /// <param name="row">当前行 24 位 RGB</param>
    /// <param name="next">下一行 24 位 RGB</param>
    /// <param name="byteOffset">本轮起始字节偏移（4 个色度像素等于 8 个源像素）</param>
    /// <param name="cbWord">输出 4 字节 Cb</param>
    /// <param name="crWord">输出 4 字节 Cr</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private static void ConvertChroma4(ref Byte row, ref Byte next, Int32 byteOffset, out UInt32 cbWord, out UInt32 crWord)
    {
        LoadRgb8(ref row, byteOffset, out var r0, out var g0, out var b0);
        LoadRgb8(ref next, byteOffset, out var r1, out var g1, out var b1);

        // 先纵向合并两行、再横向合并相邻像素，等价于逐通道四值求和后 >>2
        var r = Vector256.ShiftRightArithmetic(PairSum(r0 + r1) + _chromaRound, 2);
        var g = Vector256.ShiftRightArithmetic(PairSum(g0 + g1) + _chromaRound, 2);
        var b = Vector256.ShiftRightArithmetic(PairSum(b0 + b1) + _chromaRound, 2);

        var cb = Vector256.ShiftRightArithmetic(r * _chromaCbR + g * _chromaCbG + b * _chromaCbB + _chromaBias, 16);
        var cr = Vector256.ShiftRightArithmetic(r * _chromaCrR + g * _chromaCrG + b * _chromaCrB + _chromaBias, 16);
        cb = Vector256.Min(Vector256.Max(cb, Vector256<Int32>.Zero), _chromaUpper);
        cr = Vector256.Min(Vector256.Max(cr, Vector256<Int32>.Zero), _chromaUpper);

        // 4 个 Cb 与 4 个 Cr 各自收窄成 4 字节，落在同一个向量的低 4 与 8~11 字节
        var zeros = Vector128<Int32>.Zero;
        var cb16 = Vector128.Narrow(cb.GetLower(), zeros);
        var cr16 = Vector128.Narrow(cr.GetLower(), zeros);
        var bytes = Vector128.Narrow(cb16.AsUInt16(), cr16.AsUInt16());
        cbWord = bytes.AsUInt32().GetElement(0);
        crWord = bytes.AsUInt32().GetElement(2);
    }

    /// <summary>装载 8 个 24 位 RGB 像素并拆成三路 32 位通道</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void LoadRgb8(ref Byte source, Int32 byteOffset, out Vector256<Int32> r, out Vector256<Int32> g, out Vector256<Int32> b)
    {
        var low = Vector128.LoadUnsafe(ref source, (nuint)byteOffset);
        var high = Vector128.LoadUnsafe(ref source, (nuint)(byteOffset + 12));
        var packed = Avx2.Shuffle(Vector256.Create(low, high), _chromaExpandMask).AsInt32();
        r = packed & _chromaChannel;
        g = Vector256.ShiftRightLogical(packed, 8) & _chromaChannel;
        b = Vector256.ShiftRightLogical(packed, 16) & _chromaChannel;
    }

    /// <summary>把 8 个 32 位通道按相邻成对求和，结果落在低 4 个 32 位槽位</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<Int32> PairSum(Vector256<Int32> value)
    {
        var sums = Avx2.HorizontalAdd(value, value);

        // 每个 64 位单元已经装着相邻两像素之和，取第 0、2 个单元即得前 4 组
        return Avx2.Permute4x64(sums.AsInt64(), 0x08).AsInt32();
    }
#endif

    /// <summary>把一行 24 位 RGB 转成亮度平面的一段；亮度权重之和为 65536，结果必然落在 0~255，无需钳制</summary>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static void ConvertLumaRow(Byte[] source, Byte[] target, Int32 offset, Int32 width)
    {
        var x = 0;
#if NET8_0_OR_GREATER
        if (Ssse3.IsSupported)
        {
            // 4 像素一批：shuffle 把三字节像素展开成 32 位通道，再按定点系数求亮度和
            var mask = Vector128.Create((Byte)0, 1, 2, 0x80, 3, 4, 5, 0x80, 6, 7, 8, 0x80, 9, 10, 11, 0x80);
            var channel = Vector128.Create(0xFF);
            var weightR = Vector128.Create(19595);
            var weightG = Vector128.Create(38470);
            var weightB = Vector128.Create(7471);
            var rounding = Vector128.Create(32768);
            ref var src = ref MemoryMarshal.GetReference(source.AsSpan());
            ref var dst = ref MemoryMarshal.GetReference(target.AsSpan(offset));
            for (; x <= width - 4; x += 4)
            {
                var raw = Ssse3.Shuffle(Vector128.LoadUnsafe(ref Unsafe.Add(ref src, x * 3)), mask).AsInt32();
                var r = raw & channel;
                var g = Vector128.ShiftRightLogical(raw, 8) & channel;
                var b = Vector128.ShiftRightLogical(raw, 16) & channel;

                var luma = Vector128.ShiftRightLogical(r * weightR + g * weightG + b * weightB + rounding, 16);
                var narrowed = Sse2.PackUnsignedSaturate(Vector128.Narrow(luma, luma), Vector128.Narrow(luma, luma));
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref dst, x), Vector128.AsUInt32(narrowed).ToScalar());
            }
        }
#endif
        for (; x < width; x++)
        {
            var i = x * 3;
            target[offset + x] = (Byte)((19595 * source[i] + 38470 * source[i + 1] + 7471 * source[i + 2] + 32768) >> 16);
        }
    }

    /// <summary>4:2:0 专用：逐两行生成亮度平面，并按 2×2 块直接生成半分辨率色度</summary>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static void EncodeYcbcr420(ImageFrame frame, Int32 width, Int32 height, Byte[] yPlane, Byte[] cbPlane, Byte[] crPlane, Int32 chromaWidth, Byte[] row, ArrayPool<Byte> pool)
    {
        var row2 = pool.Rent(width * 3);
        try
        {
            for (var y = 0; y < height; y += 2)
            {
                ImageFrameRgb.ReadRow(frame, y, row);
                var hasNext = y + 1 < height;
                if (hasNext) ImageFrameRgb.ReadRow(frame, y + 1, row2);

                var offset = y * width;
                ConvertLumaRow(row, yPlane, offset, width);
                if (hasNext) ConvertLumaRow(row2, yPlane, offset + width, width);

                // 色度：2×2 块先平均 RGB 再转换，等效于转换后平均（差不超过 1 级），省掉全分辨率色度平面
                var nextRow = hasNext ? row2 : row;
                var cOffset = (y >> 1) * chromaWidth;
                var cx = 0;
#if NET8_0_OR_GREATER
                if (Avx2.IsSupported)
                {
                    ref var rowRef = ref MemoryMarshal.GetReference(row.AsSpan());
                    ref var nextRef = ref MemoryMarshal.GetReference(nextRow.AsSpan());
                    // 一次处理 4 个色度像素（8 个源像素），要求这 8 个像素都在水平成对范围内
                    for (; cx + 4 <= chromaWidth && (cx + 3) * 2 + 1 < width; cx += 4)
                    {
                        ConvertChroma4(ref rowRef, ref nextRef, cx * 6, out var cbWord, out var crWord);
                        Unsafe.WriteUnaligned(ref cbPlane[cOffset + cx], cbWord);
                        Unsafe.WriteUnaligned(ref crPlane[cOffset + cx], crWord);
                    }
                }
#endif
                for (; cx < chromaWidth; cx++)
                {
                    var x0 = cx * 2;
                    var x1 = Math.Min(x0 + 1, width - 1);
                    var i0 = x0 * 3;
                    var i1 = x1 * 3;
                    var r = (row[i0] + row[i1] + nextRow[i0] + nextRow[i1] + 2) >> 2;
                    var g = (row[i0 + 1] + row[i1 + 1] + nextRow[i0 + 1] + nextRow[i1 + 1] + 2) >> 2;
                    var b = (row[i0 + 2] + row[i1 + 2] + nextRow[i0 + 2] + nextRow[i1 + 2] + 2) >> 2;

                    cbPlane[cOffset + cx] = Clamp((-11059 * r - 21709 * g + 32768 * b + 8421376) >> 16);
                    crPlane[cOffset + cx] = Clamp((32768 * r - 27439 * g - 5329 * b + 8421376) >> 16);
                }
            }
        }
        finally
        {
            pool.Return(row2);
        }
    }

    private sealed class ProgressiveComponent
    {
        public Int32 Id;
        public Int32 H;
        public Int32 V;
        public Int32 BlocksWide;
        public Int32 BlocksHigh;
        public Int32 CoefficientsWide;
        public Int32 CoefficientsHigh;
        public Int32[] Coefficients;
        public Int32 DcTableId;
        public Int32 AcTableId;
    }

    private static void EncodeProgressiveColor(IBufferWriter<Byte> output, Int32 width, Int32 height, Boolean gray, JpegSubsampling mode, Byte[] yPlane, Byte[] cbPlane, Byte[] crPlane, Int32 chromaWidth, Int32 chromaHeight, Int32[] invLuminance, Int32[] invChrominance)
    {
        var use420 = !gray && mode == JpegSubsampling.Yuv420;
        var use422 = !gray && mode == JpegSubsampling.Yuv422;
        var maxH = use420 || use422 ? 2 : 1;
        var maxV = use420 ? 2 : 1;
        var mcusX = (width + maxH * 8 - 1) / (maxH * 8);
        var mcusY = (height + maxV * 8 - 1) / (maxV * 8);
        var components = new List<ProgressiveComponent>
        {
            BuildComponent(yPlane, width, height, invLuminance, 1, maxH, maxV, 0, 0, mcusX * maxH, mcusY * maxV),
        };
        if (!gray)
        {
            components.Add(BuildComponent(cbPlane, chromaWidth, chromaHeight, invChrominance, 2, 1, 1, 1, 1, mcusX, mcusY));
            components.Add(BuildComponent(crPlane, chromaWidth, chromaHeight, invChrominance, 3, 1, 1, 1, 1, mcusX, mcusY));
        }

        WriteSof2(output, width, height, gray, mode);
        WriteDht(output, gray);
        WriteProgressiveScans(output, components, mcusX, mcusY, maxH, maxV);
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xD9);
    }

    private static void EncodeProgressiveCmyk(IBufferWriter<Byte> output, Int32 width, Int32 height, Byte[] cPlane, Byte[] mPlane, Byte[] yPlane, Byte[] kPlane, Int32[] invLuminance)
    {
        var mcusX = (width + 7) / 8;
        var mcusY = (height + 7) / 8;
        var components = new List<ProgressiveComponent>
        {
            BuildComponent(cPlane, width, height, invLuminance, 1, 1, 1, 0, 0, mcusX, mcusY),
            BuildComponent(mPlane, width, height, invLuminance, 2, 1, 1, 0, 0, mcusX, mcusY),
            BuildComponent(yPlane, width, height, invLuminance, 3, 1, 1, 0, 0, mcusX, mcusY),
            BuildComponent(kPlane, width, height, invLuminance, 4, 1, 1, 0, 0, mcusX, mcusY),
        };

        WriteSof2Cmyk(output, width, height);
        WriteDht(output, true);
        WriteProgressiveScans(output, components, mcusX, mcusY, 1, 1);
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xD9);
    }

    private static ProgressiveComponent BuildComponent(Byte[] plane, Int32 width, Int32 height, Int32[] inverse, Int32 id, Int32 h, Int32 v, Int32 dcTable, Int32 acTable, Int32 coefficientsWide, Int32 coefficientsHigh)
    {
        var blocksWide = (width + 7) / 8;
        var blocksHigh = (height + 7) / 8;
        var result = new ProgressiveComponent
        {
            Id = id,
            H = h,
            V = v,
            BlocksWide = blocksWide,
            BlocksHigh = blocksHigh,
            CoefficientsWide = coefficientsWide,
            CoefficientsHigh = coefficientsHigh,
            Coefficients = new Int32[coefficientsWide * coefficientsHigh * 64],
            DcTableId = dcTable,
            AcTableId = acTable,
        };

        Span<Int32> block = stackalloc Int32[64];
        for (var blockY = 0; blockY < blocksHigh; blockY++)
        {
            for (var blockX = 0; blockX < blocksWide; blockX++)
            {
                if (blockX * 8 + 8 <= width && blockY * 8 + 8 <= height)
                {
                    for (var y = 0; y < 8; y++)
                    {
                        var src = (blockY * 8 + y) * width + blockX * 8;
                        var target = block.Slice(y * 8, 8);
                        for (var x = 0; x < 8; x++) target[x] = plane[src + x] - 128;
                    }
                }
                else
                {
                    for (var y = 0; y < 8; y++)
                    {
                        var sy = Math.Min(blockY * 8 + y, height - 1);
                        for (var x = 0; x < 8; x++)
                        {
                            var sx = Math.Min(blockX * 8 + x, width - 1);
                            block[y * 8 + x] = plane[sy * width + sx] - 128;
                        }
                    }
                }

                JpegDct.Forward(block);
                var offset = (blockY * coefficientsWide + blockX) * 64;
                for (var i = 0; i < 64; i++) result.Coefficients[offset + i] = Quantize(block[i], inverse[i]);
            }
        }

        return result;
    }

    private static void WriteProgressiveScans(IBufferWriter<Byte> output, List<ProgressiveComponent> components, Int32 mcusX, Int32 mcusY, Int32 maxH, Int32 maxV)
    {
        WriteDcScanHeader(output, components);
        var writer = new JpegBitWriter(output);
        var previous = new Int32[components.Count];
        for (var mcuY = 0; mcuY < mcusY; mcuY++)
        {
            for (var mcuX = 0; mcuX < mcusX; mcuX++)
            {
                for (var i = 0; i < components.Count; i++)
                {
                    var component = components[i];
                    for (var v = 0; v < component.V; v++)
                    {
                        for (var h = 0; h < component.H; h++)
                        {
                            var blockX = mcuX * component.H + h;
                            var blockY = mcuY * component.V + v;
                            var offset = (blockY * component.CoefficientsWide + blockX) * 64;
                            WriteDcCoefficient(writer, component.Coefficients[offset], component.DcTableId == 0 ? _dcLuminance : _dcChrominance, ref previous[i]);
                        }
                    }
                }
            }
        }
        writer.Flush();

        foreach (var component in components)
        {
            var table = component.AcTableId == 0 ? _acLuminance : _acChrominance;
            WriteAcScanHeader(output, component, 0, 1);
            writer = new JpegBitWriter(output);
            for (var blockY = 0; blockY < component.BlocksHigh; blockY++)
            {
                for (var blockX = 0; blockX < component.BlocksWide; blockX++)
                {
                    var offset = (blockY * component.CoefficientsWide + blockX) * 64;
                    WriteAcFirstScan(writer, component.Coefficients, offset, table);
                }
            }
            writer.Flush();
        }

        foreach (var component in components)
        {
            var table = component.AcTableId == 0 ? _acLuminance : _acChrominance;
            WriteAcScanHeader(output, component, 1, 0);
            writer = new JpegBitWriter(output);
            for (var blockY = 0; blockY < component.BlocksHigh; blockY++)
            {
                for (var blockX = 0; blockX < component.BlocksWide; blockX++)
                {
                    var offset = (blockY * component.CoefficientsWide + blockX) * 64;
                    WriteAcRefinement(writer, component.Coefficients, offset, table);
                }
            }
            writer.Flush();
        }
    }

    private static void WriteAcFirstScan(JpegBitWriter writer, Int32[] coefficients, Int32 offset, JpegHuffmanEncoder table)
    {
        var run = 0;
        for (var k = 1; k < 64; k++)
        {
            var value = coefficients[offset + JpegShared.ZigZag[k]] / 2;
            if (value == 0)
            {
                run++;
                continue;
            }

            while (run >= 16)
            {
                table.Write(writer, 0xF0);
                run -= 16;
            }

            var category = GetCategory(value);
            table.WriteSymbol(writer, (run << 4) | category, value, category);
            run = 0;
        }

        if (run > 0) table.Write(writer, 0x00);
    }

    private static void WriteAcRefinement(JpegBitWriter writer, Int32[] coefficients, Int32 offset, JpegHuffmanEncoder table)
    {
        // 每个 Huffman 符号开启一组：符号本身，紧随其后的是该符号扫描区间内已非零系数的修正位
        var groupStart = 1;
        var run = 0;
        for (var k = 1; k < 64; k++)
        {
            var value = coefficients[offset + JpegShared.ZigZag[k]];
            if (value == 0)
            {
                if (run == 15)
                {
                    // ZRL：跳过 16 个零系数
                    table.Write(writer, 0xF0);
                    WriteAcCorrections(writer, coefficients, offset, groupStart, k);
                    groupStart = k + 1;
                    run = 0;
                    continue;
                }

                run++;
                continue;
            }

            // 上一轮已经非零的系数不占符号，其修正位在组内按位置顺序输出
            if (value > 1 || value < -1) continue;

            // 本轮新出现的非零系数
            table.Write(writer, (run << 4) | 1);
            writer.WriteBits(value > 0 ? 1 : 0, 1);
            WriteAcCorrections(writer, coefficients, offset, groupStart, k);
            groupStart = k + 1;
            run = 0;
        }

        if (groupStart < 64) table.Write(writer, 0x00);
        WriteAcCorrections(writer, coefficients, offset, groupStart, 64);
    }

    private static void WriteAcCorrections(JpegBitWriter writer, Int32[] coefficients, Int32 offset, Int32 start, Int32 end)
    {
        for (var k = start; k < end; k++)
        {
            var magnitude = Math.Abs(coefficients[offset + JpegShared.ZigZag[k]]);
            if (magnitude > 1) writer.WriteBits(magnitude & 1, 1);
        }
    }

    private static void WriteDcCoefficient(JpegBitWriter writer, Int32 coefficient, JpegHuffmanEncoder table, ref Int32 previous)
    {
        var difference = coefficient - previous;
        previous = coefficient;
        var category = GetCategory(difference);
        table.WriteSymbol(writer, category, difference, category);
    }

    private static void WriteAcCoefficients(JpegBitWriter writer, Int32[] coefficients, Int32 offset, JpegHuffmanEncoder table)
    {
        var run = 0;
        for (var k = 1; k < 64; k++)
        {
            var value = coefficients[offset + JpegShared.ZigZag[k]];
            if (value == 0)
            {
                run++;
                continue;
            }

            while (run >= 16)
            {
                table.Write(writer, 0xF0);
                run -= 16;
            }

            var category = GetCategory(value);
            table.WriteSymbol(writer, (run << 4) | category, value, category);
            run = 0;
        }

        if (run > 0) table.Write(writer, 0x00);
    }

    private static void WriteDcScanHeader(IBufferWriter<Byte> output, List<ProgressiveComponent> components)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xDA);
        WriteU16(output, 6 + components.Count * 2);
        output.WriteByteValue((Byte)components.Count);
        foreach (var component in components)
        {
            output.WriteByteValue((Byte)component.Id);
            output.WriteByteValue((Byte)(component.DcTableId << 4));
        }
        output.WriteByteValue(0);
        output.WriteByteValue(0);
        output.WriteByteValue(0);
    }

    private static void WriteAcScanHeader(IBufferWriter<Byte> output, ProgressiveComponent component, Int32 ah, Int32 al)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xDA);
        WriteU16(output, 8);
        output.WriteByteValue(1);
        output.WriteByteValue((Byte)component.Id);
        output.WriteByteValue((Byte)component.AcTableId);
        output.WriteByteValue(1);
        output.WriteByteValue(63);
        output.WriteByteValue((Byte)(ah << 4 | al));
    }

    private static void WriteSof2(IBufferWriter<Byte> output, Int32 width, Int32 height, Boolean gray, JpegSubsampling mode)
    {
        var count = gray ? 1 : 3;
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xC2);
        WriteU16(output, 8 + count * 3);
        output.WriteByteValue(8);
        WriteU16(output, height);
        WriteU16(output, width);
        output.WriteByteValue((Byte)count);
        var sampling = gray ? (Byte)0x11 : GetYSampling(mode);
        output.WriteByteValue(1);
        output.WriteByteValue(sampling);
        output.WriteByteValue(0);
        if (!gray)
        {
            output.WriteByteValue(2);
            output.WriteByteValue(0x11);
            output.WriteByteValue(1);
            output.WriteByteValue(3);
            output.WriteByteValue(0x11);
            output.WriteByteValue(1);
        }
    }

    private static Byte GetYSampling(JpegSubsampling mode) => mode switch
    {
        JpegSubsampling.Yuv420 => 0x22,
        JpegSubsampling.Yuv422 => 0x21,
        _ => 0x11,
    };

    private static void WriteSof2Cmyk(IBufferWriter<Byte> output, Int32 width, Int32 height)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xC2);
        WriteU16(output, 20);
        output.WriteByteValue(8);
        WriteU16(output, height);
        WriteU16(output, width);
        output.WriteByteValue(4);
        for (var i = 0; i < 4; i++)
        {
            output.WriteByteValue((Byte)(i + 1));
            output.WriteByteValue(0x11);
            output.WriteByteValue(0);
        }
    }

    private static void DownsampleHorizontal(Byte[] source, Int32 width, Int32 height, Byte[] target, Int32 targetWidth)
    {
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            var output = y * targetWidth;
            for (var x = 0; x < targetWidth; x++)
            {
                var x0 = x * 2;
                var x1 = Math.Min(x0 + 1, width - 1);
                target[output + x] = (Byte)((source[row + x0] + source[row + x1] + 1) / 2);
            }
        }
    }

#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static void EncodeBlock(Byte[] plane, Int32 planeWidth, Int32 planeHeight, Int32 originX, Int32 originY, Int32[] inverse, JpegHuffmanEncoder dcTable, JpegHuffmanEncoder acTable, JpegBitWriter writer, ref Int32 previousDc)
    {
        Span<Int32> block = stackalloc Int32[64];
        LoadBlock(plane, planeWidth, planeHeight, originX, originY, block);

        JpegDct.Forward(block);

        // 量化在自然顺序下原地完成，熵编码阶段再按之字形取用，省掉整块重排拷贝
        ref var blockRef = ref MemoryMarshal.GetReference(block);
#if NET8_0_OR_GREATER
        if (Avx2.IsSupported)
        {
            ref var inverseRef = ref MemoryMarshal.GetReference(inverse.AsSpan());
            var rounding = Vector256.Create(32768);
            for (var i = 0; i < 64; i += 8)
            {
                var scaled = Vector256.LoadUnsafe(ref Unsafe.Add(ref blockRef, i)) * Vector256.LoadUnsafe(ref Unsafe.Add(ref inverseRef, i)) + rounding;
                Vector256.StoreUnsafe(Vector256.ShiftRightArithmetic(scaled, 16), ref Unsafe.Add(ref blockRef, i));
            }
        }
        else
#endif
        {
            for (var i = 0; i < 64; i++)
            {
                ref var coefficient = ref Unsafe.Add(ref blockRef, i);
                coefficient = Quantize(coefficient, inverse[i]);
            }
        }

        var dc = blockRef;
        ref var zigzagRef = ref JpegShared.ZigZag[0];
        ref var dcCodes = ref dcTable.Codes;
        ref var acCodes = ref acTable.Codes;

        var difference = dc - previousDc;
        previousDc = dc;
        var category = GetCategory(difference);
        var packed = Unsafe.Add(ref dcCodes, category);
        var length = (Int32)(packed >> 16);
        if (category == 0)
            writer.WriteBits((Int32)(packed & 0xFFFF), length);
        else
            writer.WriteBits((Int32)(packed & 0xFFFF) << category | (difference < 0 ? difference + (1 << category) - 1 : difference), length + category);

        var run = 0;
        for (var k = 1; k < 64; k++)
        {
            var value = Unsafe.Add(ref blockRef, Unsafe.Add(ref zigzagRef, k));
            if (value == 0)
            {
                run++;
                continue;
            }

            while (run >= 16)
            {
                packed = Unsafe.Add(ref acCodes, 0xF0);
                writer.WriteBits((Int32)(packed & 0xFFFF), (Int32)(packed >> 16));
                run -= 16;
            }

            category = GetCategory(value);
            if (value < 0) value += (1 << category) - 1;
            packed = Unsafe.Add(ref acCodes, (run << 4) | category);
            writer.WriteBits((Int32)(packed & 0xFFFF) << category | value, (Int32)(packed >> 16) + category);
            run = 0;
        }

        if (run > 0)
        {
            packed = Unsafe.Add(ref acCodes, 0);
            writer.WriteBits((Int32)(packed & 0xFFFF), (Int32)(packed >> 16));
        }
    }

    /// <summary>取 8×8 像素块并做电平搬移，整块边界完整时按行向量化装载</summary>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
    private static void LoadBlock(Byte[] plane, Int32 planeWidth, Int32 planeHeight, Int32 originX, Int32 originY, Span<Int32> block)
    {
        ref var blockRef = ref MemoryMarshal.GetReference(block);
        if (originX + 8 <= planeWidth && originY + 8 <= planeHeight)
        {
#if NET8_0_OR_GREATER
            if (Avx2.IsSupported)
            {
                ref var planeRef = ref MemoryMarshal.GetReference(plane.AsSpan());
                var level = Vector256.Create(128);
                for (var y = 0; y < 8; y++)
                {
                    var src = (originY + y) * planeWidth + originX;
                    var bytes = Unsafe.ReadUnaligned<UInt64>(ref Unsafe.Add(ref planeRef, src));
                    var values = Avx2.ConvertToVector256Int32(Vector128.CreateScalarUnsafe(bytes).AsByte());
                    Vector256.StoreUnsafe(values - level, ref Unsafe.Add(ref blockRef, y * 8));
                }

                return;
            }
#endif
            ref var planeBytes = ref MemoryMarshal.GetReference(plane.AsSpan());
            for (var y = 0; y < 8; y++)
            {
                var src = (originY + y) * planeWidth + originX;
                ref var source = ref Unsafe.Add(ref planeBytes, src);
                ref var target = ref Unsafe.Add(ref blockRef, y * 8);
                for (var x = 0; x < 8; x++) Unsafe.Add(ref target, x) = Unsafe.Add(ref source, x) - 128;
            }

            return;
        }

        for (var y = 0; y < 8; y++)
        {
            var sy = Math.Min(originY + y, planeHeight - 1);
            ref var target = ref Unsafe.Add(ref blockRef, y * 8);
            for (var x = 0; x < 8; x++)
            {
                var sx = Math.Min(originX + x, planeWidth - 1);
                Unsafe.Add(ref target, x) = plane[sy * planeWidth + sx] - 128;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Int32 GetCategory(Int32 value)
    {
        if (value == 0) return 0;
        if (value < 0) value = -value;
#if NET6_0_OR_GREATER
        return System.Numerics.BitOperations.Log2((UInt32)value) + 1;
#else
        var category = 0;
        while (value > 0)
        {
            value >>= 1;
            category++;
        }

        return category;
#endif
    }

    private static Int32[] BuildQuantTable(Int32[] standard, Int32 quality)
    {
        var scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
        var table = new Int32[64];
        for (var i = 0; i < 64; i++)
        {
            var value = (standard[i] * scale + 50) / 100;
            if (value < 1) value = 1;
            else if (value > 255) value = 255;
            table[i] = value;
        }

        return table;
    }

    /// <summary>量化倒数表，量化时用 16 位定点乘法代替逐系数浮点乘法</summary>
    private static Int32[] BuildInverseTable(Int32[] quant)
    {
        var inverse = new Int32[64];
        for (var i = 0; i < 64; i++) inverse[i] = (Int32)(65536.0 / (quant[i] << 3) + 0.5);

        return inverse;
    }

    /// <summary>定点量化一个系数：与四舍五入的浮点乘法相差不超过 1 级</summary>
    private static Int32 Quantize(Int32 value, Int32 inverse) => (value * inverse + 32768) >> 16;

    private static Byte Clamp(Int32 value) => value < 0 ? (Byte)0 : value > 255 ? (Byte)255 : (Byte)value;

    private static void WriteSOI(IBufferWriter<Byte> output)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xD8);
    }

    private static void WriteApp0(IBufferWriter<Byte> output, Double dpiX, Double dpiY)
    {
        var units = dpiX > 0 || dpiY > 0 ? 1 : 0;
        var x = units == 1 ? Math.Max(1, (Int32)Math.Round(dpiX)) : 1;
        var y = units == 1 ? Math.Max(1, (Int32)Math.Round(dpiY > 0 ? dpiY : dpiX)) : 1;

        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xE0);
        WriteU16(output, 16);
        output.WriteByteValue((Byte)'J');
        output.WriteByteValue((Byte)'F');
        output.WriteByteValue((Byte)'I');
        output.WriteByteValue((Byte)'F');
        output.WriteByteValue(0);
        output.WriteByteValue(1);
        output.WriteByteValue(1);
        output.WriteByteValue((Byte)units);
        WriteU16(output, x);
        WriteU16(output, y);
        output.WriteByteValue(0);
        output.WriteByteValue(0);
    }

    private static void WriteMetadata(IBufferWriter<Byte> output, ImageMetadata metadata)
    {
        if (metadata == null) return;

        if (metadata.Exif != null && metadata.Exif.Length > 0)
        {
            var payload = new Byte[_exifPrefix.Length + metadata.Exif.Length];
            _exifPrefix.CopyTo(payload, 0);
            metadata.Exif.CopyTo(payload, _exifPrefix.Length);
            WriteMarker(output, 0xE1, payload);
        }

        if (metadata.Xmp != null && metadata.Xmp.Length > 0)
        {
            var payload = new Byte[_xmpPrefix.Length + metadata.Xmp.Length];
            _xmpPrefix.CopyTo(payload, 0);
            metadata.Xmp.CopyTo(payload, _xmpPrefix.Length);
            WriteMarker(output, 0xE1, payload);
        }

        if (metadata.Iptc != null && metadata.Iptc.Length > 0)
        {
            var payload = new Byte[_photoshopPrefix.Length + metadata.Iptc.Length];
            _photoshopPrefix.CopyTo(payload, 0);
            metadata.Iptc.CopyTo(payload, _photoshopPrefix.Length);
            WriteMarker(output, 0xED, payload);
        }

        if (metadata.IccProfile != null && metadata.IccProfile.Length > 0)
        {
            const Int32 maxChunk = 65519;
            var count = (metadata.IccProfile.Length + maxChunk - 1) / maxChunk;
            for (var i = 0; i < count; i++)
            {
                var offset = i * maxChunk;
                var length = Math.Min(maxChunk, metadata.IccProfile.Length - offset);
                var payload = new Byte[14 + length];
                Encoding.ASCII.GetBytes("ICC_PROFILE\0").CopyTo(payload, 0);
                payload[12] = (Byte)(i + 1);
                payload[13] = (Byte)count;
                Array.Copy(metadata.IccProfile, offset, payload, 14, length);
                WriteMarker(output, 0xE2, payload);
            }
        }

        if (metadata.Comment != null) WriteMarker(output, 0xFE, Encoding.UTF8.GetBytes(metadata.Comment));
    }

    private static void WriteMarker(IBufferWriter<Byte> output, Byte marker, ReadOnlySpan<Byte> payload)
    {
        if (payload.Length + 2 > 65535) throw new ArgumentException("JPEG metadata segment is too large", nameof(payload));

        output.WriteByteValue(0xFF);
        output.WriteByteValue(marker);
        WriteU16(output, payload.Length + 2);
        output.WriteBytes(payload);
    }

    private static void WriteDqt(IBufferWriter<Byte> output, Int32[] table, Int32 tableId)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xDB);
        WriteU16(output, 67);
        output.WriteByteValue((Byte)tableId);
        for (var i = 0; i < 64; i++) output.WriteByteValue((Byte)table[JpegShared.ZigZag[i]]);
    }

    private static void WriteSof0(IBufferWriter<Byte> output, Int32 width, Int32 height, Boolean gray, JpegSubsampling mode)
    {
        var count = gray ? 1 : 3;
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xC0);
        WriteU16(output, 8 + count * 3);
        output.WriteByteValue(8);
        WriteU16(output, height);
        WriteU16(output, width);
        output.WriteByteValue((Byte)count);

        output.WriteByteValue(1);
        output.WriteByteValue(gray ? (Byte)0x11 : GetYSampling(mode));
        output.WriteByteValue(0);

        if (!gray)
        {
            output.WriteByteValue(2);
            output.WriteByteValue(0x11);
            output.WriteByteValue(1);
            output.WriteByteValue(3);
            output.WriteByteValue(0x11);
            output.WriteByteValue(1);
        }
    }

    private static void WriteDht(IBufferWriter<Byte> output, Boolean gray)
    {
        WriteHuffmanTable(output, 0x00, JpegShared.LuminanceDcBits, JpegShared.LuminanceDcValues);
        WriteHuffmanTable(output, 0x10, JpegShared.LuminanceAcBits, JpegShared.LuminanceAcValues);

        if (!gray)
        {
            WriteHuffmanTable(output, 0x01, JpegShared.ChrominanceDcBits, JpegShared.ChrominanceDcValues);
            WriteHuffmanTable(output, 0x11, JpegShared.ChrominanceAcBits, JpegShared.ChrominanceAcValues);
        }
    }

    private static void WriteHuffmanTable(IBufferWriter<Byte> output, Int32 tableInfo, Byte[] bits, Byte[] values)
    {
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xC4);
        WriteU16(output, 3 + 16 + values.Length);
        output.WriteByteValue((Byte)tableInfo);
        for (var i = 0; i < 16; i++) output.WriteByteValue(bits[i]);
        for (var i = 0; i < values.Length; i++) output.WriteByteValue(values[i]);
    }

    private static void WriteSos(IBufferWriter<Byte> output, Boolean gray)
    {
        var count = gray ? 1 : 3;
        output.WriteByteValue(0xFF);
        output.WriteByteValue(0xDA);
        WriteU16(output, 6 + count * 2);
        output.WriteByteValue((Byte)count);

        output.WriteByteValue(1);
        output.WriteByteValue(0x00);

        if (!gray)
        {
            output.WriteByteValue(2);
            output.WriteByteValue(0x11);
            output.WriteByteValue(3);
            output.WriteByteValue(0x11);
        }

        output.WriteByteValue(0);
        output.WriteByteValue(63);
        output.WriteByteValue(0);
    }

    private static void WriteU16(IBufferWriter<Byte> output, Int32 value)
    {
        output.WriteByteValue((Byte)(value >> 8));
        output.WriteByteValue((Byte)value);
    }
}
