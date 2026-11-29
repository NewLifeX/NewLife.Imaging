using System.Buffers;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Gif;

/// <summary>GIF 编码器</summary>
/// <remarks>单帧使用全局调色板，动画逐帧使用局部调色板；量化支持精确调色板与中位切割，LZW 采用变长码。</remarks>
internal static class GifEncoder
{
    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    /// <param name="maxColors">调色板颜色上限，由编码质量或显式 Colors 换算</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageEncodeOptions options, Int32 maxColors)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var width = frame.Width;
        var height = frame.Height;
        var pixelCount = width * height;

        // 抖动是可选的前置处理：先做一次误差扩散量化，再交给调色板统计，避免渐变色带
        var dithered = options is GifEncodeOptions { Dither: true } ? ImageProcessor.Quantize(frame, maxColors, true) : null;
        var source = dithered ?? frame;

        var pool = ArrayPool<Byte>.Shared;
        var indices = pool.Rent(pixelCount);
        var row = pool.Rent(width * 3);
        try
        {
            var transparent = options is GifEncodeOptions { Transparent: true } && HasTransparency(source);
            var (palette, colorCount) = Quantize(source, row, indices, pixelCount, transparent ? Math.Max(1, maxColors - 1) : maxColors);
            var transparentIndex = transparent ? AddTransparentColor(ref palette, ref colorCount, source, indices) : -1;

            WriteHeader(writer, width, height, palette, colorCount);
            if (transparentIndex >= 0) WriteControlExtension(writer, 0, GifDisposalMethod.Keep, transparentIndex);
            WriteFrame(writer, new ReadOnlySpan<Byte>(indices, 0, pixelCount), width, height, colorCount, options is GifEncodeOptions gif && gif.Interlaced, 0, 0);
            writer.WriteByteValue(0x3B); // 文件结束符
        }
        finally
        {
            pool.Return(row);
            pool.Return(indices);
        }
    }

    /// <summary>按逐帧延时写入 GIF 动画</summary>
    /// <param name="frames">帧序列</param>
    /// <param name="delays">每帧延时（毫秒）</param>
    /// <param name="loopCount">循环次数</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="interlaced">是否输出隔行帧</param>
    /// <param name="maxColors">调色板颜色上限</param>
    /// <param name="dither">是否启用误差扩散抖动</param>
    public static void EncodeAnimation(IReadOnlyList<ImageFrame> frames, IReadOnlyList<Int32> delays, Int32 loopCount, IBufferWriter<Byte> writer, Boolean interlaced = false, Int32 maxColors = 256, Boolean dither = false, IReadOnlyList<GifDisposalMethod>? disposals = null, IReadOnlyList<(Int32 X, Int32 Y)>? offsets = null, Boolean transparent = true)
    {
        if (frames == null) throw new ArgumentNullException(nameof(frames));
        if (delays == null) throw new ArgumentNullException(nameof(delays));
        if (writer == null) throw new ArgumentNullException(nameof(writer));
        if (frames.Count == 0) throw new ArgumentException("At least one frame is required", nameof(frames));
        if (delays.Count != frames.Count) throw new ArgumentException("Delays must match frames", nameof(delays));
        if (disposals != null && disposals.Count != frames.Count) throw new ArgumentException("Disposals must match frames", nameof(disposals));
        if (offsets != null && offsets.Count != frames.Count) throw new ArgumentException("Offsets must match frames", nameof(offsets));
        if (loopCount < 0) throw new ArgumentOutOfRangeException(nameof(loopCount), loopCount, "Loop count must not be negative");

        var width = frames[0].Width;
        var height = frames[0].Height;
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            if (frame == null) throw new ArgumentException("Frame must not be null", nameof(frames));
            if (frame.Width != width || frame.Height != height) throw new ArgumentException("All frames must have the same size", nameof(frames));
            if (delays[i] < 0) throw new ArgumentOutOfRangeException(nameof(delays), delays[i], "Delay must not be negative");
        }

        WriteAnimatedHeader(writer, width, height);
        WriteLoopExtension(writer, loopCount);

        var pixelCount = width * height;

        var pool = ArrayPool<Byte>.Shared;
        var indices = pool.Rent(pixelCount);
        var row = pool.Rent(width * 3);
        try
        {
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = dither ? ImageProcessor.Quantize(frames[i], maxColors, true) : frames[i];
                var useTransparent = transparent && HasTransparency(frame);
                var (palette, colorCount) = Quantize(frame, row, indices, pixelCount, useTransparent ? Math.Max(1, maxColors - 1) : maxColors);
                var transparentIndex = useTransparent ? AddTransparentColor(ref palette, ref colorCount, frame, indices) : -1;
                var (x, y) = offsets?[i] ?? (0, 0);
                WriteControlExtension(writer, Math.Max(0, delays[i] / 10), disposals?[i] ?? GifDisposalMethod.Keep, transparentIndex);
                WriteFrameWithPalette(writer, new ReadOnlySpan<Byte>(indices, 0, pixelCount), width, height, colorCount, palette, interlaced, x, y);
            }
        }
        finally
        {
            pool.Return(row);
            pool.Return(indices);
        }

        writer.WriteByteValue(0x3B); // 文件结束符
    }

    #region GIF 写入
    private static void WriteHeader(IBufferWriter<Byte> writer, Int32 width, Int32 height, Byte[] palette, Int32 colorCount)
    {
        var span = writer.GetSpan(13 + palette.Length);

        span[0] = (Byte)'G'; span[1] = (Byte)'I'; span[2] = (Byte)'F';
        span[3] = (Byte)'8'; span[4] = (Byte)'7'; span[5] = (Byte)'a';
        span[6] = (Byte)(width & 0xFF);
        span[7] = (Byte)((width >> 8) & 0xFF);
        span[8] = (Byte)(height & 0xFF);
        span[9] = (Byte)((height >> 8) & 0xFF);

        // 全局调色板标志 + 颜色分辨率 + 调色板大小（2 的幂，直接求位数减一）
        var bits = 1;
        while ((1 << bits) < colorCount) bits++;
        span[10] = (Byte)(0x80 | (7 << 4) | (bits - 1));
        span[11] = 0; // 背景色索引
        span[12] = 0; // 像素宽高比

        palette.AsSpan().CopyTo(span[13..]);
        writer.Advance(13 + palette.Length);
    }

    private static void WriteFrame(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> indices, Int32 width, Int32 height, Int32 colorCount, Boolean interlaced, Int32 x, Int32 y)
    {
        var span = writer.GetSpan(10);
        span[0] = 0x2C; // 图像描述符
        span[1] = (Byte)(x & 0xFF); span[2] = (Byte)((x >> 8) & 0xFF);   // 左边界
        span[3] = (Byte)(y & 0xFF); span[4] = (Byte)((y >> 8) & 0xFF);   // 上边界
        span[5] = (Byte)(width & 0xFF);
        span[6] = (Byte)((width >> 8) & 0xFF);
        span[7] = (Byte)(height & 0xFF);
        span[8] = (Byte)((height >> 8) & 0xFF);
        span[9] = interlaced ? (Byte)0x40 : (Byte)0;    // 隔行标志，无局部调色板
        writer.Advance(10);

        WriteLzw(writer, indices, width, height, colorCount, interlaced);
    }

    private static void WriteLzw(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> indices, Int32 width, Int32 height, Int32 colorCount, Boolean interlaced)
    {
        if (!interlaced)
        {
            LzwEncode(writer, indices, colorCount);
            return;
        }

        var ordered = new Byte[indices.Length];
        var offset = 0;
        ReadOnlySpan<Int32> starts = [0, 4, 2, 1];
        ReadOnlySpan<Int32> steps = [8, 8, 4, 2];
        for (var pass = 0; pass < starts.Length; pass++)
        {
            for (var y = starts[pass]; y < height; y += steps[pass])
            {
                indices.Slice(y * width, width).CopyTo(ordered.AsSpan(offset, width));
                offset += width;
            }
        }

        LzwEncode(writer, ordered, colorCount);
    }
    #endregion

    #region 颜色量化
    /// <summary>量化像素颜色，返回补齐到 2 的幂的调色板与索引</summary>
    /// <param name="frame">源图像帧</param>
    /// <param name="row">行缓冲</param>
    /// <param name="indices">索引输出</param>
    /// <param name="pixelCount">像素总数</param>
    /// <param name="maxColors">最多颜色数（2~256），由编码质量换算</param>
    private static (Byte[] palette, Int32 colorCount) Quantize(ImageFrame frame, Byte[] row, Byte[] indices, Int32 pixelCount, Int32 maxColors = 256)
    {
        if (maxColors >= 256 && TryBuildExactPalette(frame, row, indices, out var palette, out var colorCount)) return (palette, colorCount);

        return QuantizeMedianCut(frame, row, indices, pixelCount, maxColors);
    }

    /// <summary>检查帧是否包含 Alpha 小于 128 的透明像素</summary>
    private static Boolean HasTransparency(ImageFrame frame)
    {
        var bytes = frame.Format.GetBytesPerPixel();
        if (bytes != 4 && bytes != 8 && bytes != 16) return false;

        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < frame.Height; y++)
        {
            var offset = y * frame.Stride;
            for (var x = 0; x < frame.Width; x++)
            {
                ImagePixels.Read(pixels, offset + x * bytes, frame.Format, out _, out _, out _, out var a);
                if (a < 128) return true;
            }
        }

        return false;
    }

    /// <summary>在调色板末尾追加透明索引，并把透明像素改写成该索引</summary>
    private static Int32 AddTransparentColor(ref Byte[] palette, ref Int32 colorCount, ImageFrame frame, Byte[] indices)
    {
        var index = colorCount < 256 ? colorCount : 255;
        var entries = palette.Length / 3;
        if (index >= entries)
        {
            var size = 1;
            while (size <= index) size <<= 1;
            Array.Resize(ref palette, size * 3);
        }

        palette[index * 3] = 0;
        palette[index * 3 + 1] = 0;
        palette[index * 3 + 2] = 0;
        if (colorCount <= index) colorCount = index + 1;

        var bytes = frame.Format.GetBytesPerPixel();
        var pixels = frame.GetPixelSpan();
        for (var y = 0; y < frame.Height; y++)
        {
            var offset = y * frame.Stride;
            for (var x = 0; x < frame.Width; x++)
            {
                ImagePixels.Read(pixels, offset + x * bytes, frame.Format, out _, out _, out _, out var a);
                if (a < 128) indices[y * frame.Width + x] = (Byte)index;
            }
        }

        return index;
    }

    /// <summary>颜色数不超过 256 时直接使用精确调色板，避免量化误差</summary>
    private static Boolean TryBuildExactPalette(ImageFrame frame, Byte[] row, Byte[] indices, out Byte[] palette, out Int32 colorCount)
    {
        palette = null;
        colorCount = 0;

        var map = new Dictionary<Int32, Byte>(256);
        var colors = new List<Byte>(768);

        var offset = 0;
        for (var y = 0; y < frame.Height; y++)
        {
            ImageFrameRgb.ReadRow(frame, y, row);
            for (var x = 0; x < frame.Width; x++)
            {
                var i = x * 3;
                var r = row[i];
                var g = row[i + 1];
                var b = row[i + 2];
                var key = (r << 16) | (g << 8) | b;

                if (!map.TryGetValue(key, out var index))
                {
                    if (map.Count >= 256) return false;

                    index = (Byte)map.Count;
                    map[key] = index;
                    colors.Add(r);
                    colors.Add(g);
                    colors.Add(b);
                }

                indices[offset + x] = index;
            }

            offset += frame.Width;
        }

        var bits = 1;
        while ((1 << bits) < colors.Count / 3) bits++;
        var entries = 1 << bits;
        var table = new Byte[entries * 3];
        colors.CopyTo(table);

        palette = table;
        colorCount = entries;
        return true;
    }

    /// <summary>以 5-5-5 直方图中位切割量化到不超过 256 种颜色，避免对全图像素排序</summary>
    private static (Byte[] palette, Int32 colorCount) QuantizeMedianCut(ImageFrame frame, Byte[] row, Byte[] indices, Int32 pixelCount, Int32 maxColors)
    {
        const Int32 Bins = 32768;

        var pool = ArrayPool<Int32>.Shared;
        var pool64 = ArrayPool<Int64>.Shared;
        var counts = pool.Rent(Bins);
        var sumR = pool64.Rent(Bins);
        var sumG = pool64.Rent(Bins);
        var sumB = pool64.Rent(Bins);
        var order = pool.Rent(Bins);
        var temp = pool.Rent(Bins);
        Int32[] cache = null;
        try
        {
            Array.Clear(counts, 0, Bins);
            Array.Clear(sumR, 0, Bins);
            Array.Clear(sumG, 0, Bins);
            Array.Clear(sumB, 0, Bins);

            // 一次遍历同时统计每个色立方桶的像素数与精确通道和
            for (var y = 0; y < frame.Height; y++)
            {
                ImageFrameRgb.ReadRow(frame, y, row);
                for (var x = 0; x < frame.Width; x++)
                {
                    var i = x * 3;
                    var r = row[i];
                    var g = row[i + 1];
                    var b = row[i + 2];
                    var key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);

                    counts[key]++;
                    sumR[key] += r;
                    sumG[key] += g;
                    sumB[key] += b;
                }
            }

            var binCount = 0;
            for (var i = 0; i < Bins; i++)
            {
                if (counts[i] > 0) order[binCount++] = i;
            }

            var boxes = new ColorBox[maxColors];
            var boxCount = 1;
            boxes[0] = CreateBox(order, counts, sumR, sumG, sumB, 0, binCount - 1);

            while (boxCount < maxColors)
            {
                var largest = -1;
                var largestCount = 0L;
                for (var i = 0; i < boxCount; i++)
                {
                    var box = boxes[i];
                    if (box.End <= box.Start || box.Count <= largestCount) continue;

                    largest = i;
                    largestCount = box.Count;
                }
                if (largest < 0) break;

                if (!SplitBox(ref boxes[largest], order, temp, counts, sumR, sumG, sumB, out var right)) break;

                boxes[boxCount++] = right;
            }

            var bits = 1;
            while ((1 << bits) < boxCount) bits++;
            var entries = 1 << bits;

            var palette = new Byte[entries * 3];
            for (var i = 0; i < boxCount; i++)
            {
                var box = boxes[i];
                palette[i * 3] = (Byte)(box.SumR / box.Count);
                palette[i * 3 + 1] = (Byte)(box.SumG / box.Count);
                palette[i * 3 + 2] = (Byte)(box.SumB / box.Count);
            }

            // 把每个像素映射到最接近的调色板颜色，用 5-5-5 色立方缓存避免重复扫描
            cache = pool.Rent(Bins);
            Array.Clear(cache, 0, Bins);

            var offset = 0;
            for (var y = 0; y < frame.Height; y++)
            {
                ImageFrameRgb.ReadRow(frame, y, row);
                for (var x = 0; x < frame.Width; x++)
                {
                    var i = x * 3;
                    var r = row[i];
                    var g = row[i + 1];
                    var b = row[i + 2];
                    var key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
                    var cached = cache[key];
                    if (cached == 0)
                    {
                        cached = FindNearestColor(palette, boxCount, r, g, b) + 1;
                        cache[key] = cached;
                    }

                    indices[offset + x] = (Byte)(cached - 1);
                }

                offset += frame.Width;
            }

            return (palette, entries);
        }
        finally
        {
            if (cache != null) pool.Return(cache);
            pool.Return(temp);
            pool.Return(order);
            pool64.Return(sumB);
            pool64.Return(sumG);
            pool64.Return(sumR);
            pool.Return(counts);
        }
    }

    private static ColorBox CreateBox(Int32[] order, Int32[] counts, Int64[] sumR, Int64[] sumG, Int64[] sumB, Int32 start, Int32 end)
    {
        var count = 0L;
        var sr = 0L;
        var sg = 0L;
        var sb = 0L;
        for (var i = start; i <= end; i++)
        {
            var bin = order[i];
            count += counts[bin];
            sr += sumR[bin];
            sg += sumG[bin];
            sb += sumB[bin];
        }

        return new ColorBox { Start = start, End = end, Count = count, SumR = sr, SumG = sg, SumB = sb };
    }

    private static Boolean SplitBox(ref ColorBox box, Int32[] order, Int32[] temp, Int32[] counts, Int64[] sumR, Int64[] sumG, Int64[] sumB, out ColorBox right)
    {
        right = default;

        var start = box.Start;
        var end = box.End;
        if (end - start < 1) return false;

        var minR = 31; var maxR = 0;
        var minG = 31; var maxG = 0;
        var minB = 31; var maxB = 0;
        for (var i = start; i <= end; i++)
        {
            var bin = order[i];
            var r = bin >> 10;
            var g = (bin >> 5) & 31;
            var b = bin & 31;
            if (r < minR) minR = r;
            if (r > maxR) maxR = r;
            if (g < minG) minG = g;
            if (g > maxG) maxG = g;
            if (b < minB) minB = b;
            if (b > maxB) maxB = b;
        }

        var channel = 0;
        var range = maxR - minR;
        var rangeG = maxG - minG;
        var rangeB = maxB - minB;
        if (rangeG > range) { channel = 1; range = rangeG; }
        if (rangeB > range) { channel = 2; range = rangeB; }
        if (range == 0) return false;

        // 按主通道计数排序，再按累计像素数取中位，避免全图像素排序
        Span<Int32> hist = stackalloc Int32[32];
        hist.Clear();
        for (var i = start; i <= end; i++)
        {
            var bin = order[i];
            hist[ChannelOf(bin, channel)]++;
        }

        Span<Int32> cursor = stackalloc Int32[32];
        var total = 0;
        for (var v = 0; v < 32; v++)
        {
            cursor[v] = total;
            total += hist[v];
        }
        for (var i = start; i <= end; i++)
        {
            var bin = order[i];
            temp[start + cursor[ChannelOf(bin, channel)]++] = bin;
        }
        for (var i = start; i <= end; i++) order[i] = temp[i];

        var split = -1;
        var accumulated = 0L;
        for (var i = start; i < end; i++)
        {
            accumulated += counts[order[i]];
            if (accumulated * 2 >= box.Count) { split = i; break; }
        }
        if (split < start) split = (start + end) / 2;

        box = CreateBox(order, counts, sumR, sumG, sumB, start, split);
        right = CreateBox(order, counts, sumR, sumG, sumB, split + 1, end);
        return true;
    }

    private static Int32 ChannelOf(Int32 bin, Int32 channel) => channel switch
    {
        0 => bin >> 10,
        1 => (bin >> 5) & 31,
        _ => bin & 31,
    };

    private static Int32 FindNearestColor(Byte[] palette, Int32 colorCount, Byte r, Byte g, Byte b)
    {
        var bestIdx = 0;
        var bestDist = Int32.MaxValue;
        for (var i = 0; i < colorCount; i++)
        {
            var dr = r - palette[i * 3];
            var dg = g - palette[i * 3 + 1];
            var db = b - palette[i * 3 + 2];
            var dist = dr * dr + dg * dg + db * db;
            if (dist < bestDist)
            {
                bestDist = dist;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    private struct ColorBox
    {
        public Int32 Start;
        public Int32 End;
        public Int64 Count;
        public Int64 SumR;
        public Int64 SumG;
        public Int64 SumB;
    }
    #endregion

    #region LZW 编码
    private static void LzwEncode(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> indices, Int32 colorCount)
    {
        var minCodeSize = colorCount <= 2 ? 2 : (Int32)Math.Ceiling(Math.Log(colorCount, 2));
        if (minCodeSize < 2) minCodeSize = 2;

        var clearCode = 1 << minCodeSize;
        var eoiCode = clearCode + 1;
        var initialCodeSize = minCodeSize + 1;

        writer.WriteByteValue((Byte)minCodeSize);

        var bits = new LzwBitWriter(writer);
        var pool = ArrayPool<Int32>.Shared;
        var keys = pool.Rent(8192);
        var values = pool.Rent(8192);
        Array.Clear(keys, 0, keys.Length);
        try
        {
            var nextCode = eoiCode + 1;
            var codeSize = initialCodeSize;

            bits.Write(clearCode, codeSize);

            if (indices.Length > 0)
            {
                var prevCode = (Int32)indices[0];

                for (var i = 1; i < indices.Length; i++)
                {
                    var nextByte = (Int32)indices[i];
                    var key = (prevCode << 8) | nextByte;
                    var slot = FindSlot(keys, key);
                    if (keys[slot] != 0)
                    {
                        prevCode = values[slot];
                        continue;
                    }

                    bits.Write(prevCode, codeSize);

                    if (nextCode < 4096)
                    {
                        keys[slot] = key + 1;
                        values[slot] = nextCode;
                        nextCode++;

                        // 码长增长必须比"下一个可用码"再晚一步，才与主流解码器的期望一致
                        if (nextCode > (1 << codeSize) && codeSize < 12) codeSize++;
                    }

                    prevCode = nextByte;

                    if (nextCode >= 4096)
                    {
                        bits.Write(clearCode, codeSize);
                        Array.Clear(keys, 0, keys.Length);
                        nextCode = eoiCode + 1;
                        codeSize = initialCodeSize;
                    }
                }

                bits.Write(prevCode, codeSize);
            }

            bits.Write(eoiCode, codeSize);
            bits.Flush();
        }
        finally
        {
            pool.Return(values);
            pool.Return(keys);
        }
    }

    /// <summary>在 8192 槽开放寻址表中查找字典键，0 表示空槽</summary>
    private static Int32 FindSlot(Int32[] keys, Int32 key)
    {
        var slot = (Int32)(((UInt32)key * 2654435761u) >> 19) & 8191;
        var target = key + 1;
        while (true)
        {
            var current = keys[slot];
            if (current == 0 || current == target) return slot;

            slot = (slot + 1) & 8191;
        }
    }
    #endregion

    #region 位流写入器
    /// <summary>按 GIF 子块格式直接写出位流的 LZW 位写入器</summary>
    private sealed class LzwBitWriter
    {
        private readonly IBufferWriter<Byte> _output;
        private readonly Byte[] _block = new Byte[255];
        private Int32 _blockLength;
        private UInt32 _bits;
        private Int32 _bitCount;

        public LzwBitWriter(IBufferWriter<Byte> output) => _output = output;

        public void Write(Int32 code, Int32 bitCount)
        {
            _bits |= (UInt32)code << _bitCount;
            _bitCount += bitCount;

            while (_bitCount >= 8)
            {
                Add((Byte)(_bits & 0xFF));
                _bits >>= 8;
                _bitCount -= 8;
            }
        }

        public void Flush()
        {
            if (_bitCount > 0)
            {
                Add((Byte)(_bits & 0xFF));
                _bits = 0;
                _bitCount = 0;
            }

            FlushBlock();
            _output.WriteByteValue(0); // 块终结
        }

        private void Add(Byte value)
        {
            _block[_blockLength++] = value;
            if (_blockLength == 255) FlushBlock();
        }

        private void FlushBlock()
        {
            if (_blockLength == 0) return;

            var span = _output.GetSpan(_blockLength + 1);
            span[0] = (Byte)_blockLength;
            _block.AsSpan(0, _blockLength).CopyTo(span[1..]);
            _output.Advance(_blockLength + 1);
            _blockLength = 0;
        }
    }
    #endregion

    /// <summary>写入逻辑屏幕描述符，动画不设全局调色板</summary>
    private static void WriteAnimatedHeader(IBufferWriter<Byte> writer, Int32 width, Int32 height)
    {
        var span = writer.GetSpan(13);
        span[0] = (Byte)'G'; span[1] = (Byte)'I'; span[2] = (Byte)'F';
        span[3] = (Byte)'8'; span[4] = (Byte)'7'; span[5] = (Byte)'a';
        span[6] = (Byte)(width & 0xFF);
        span[7] = (Byte)((width >> 8) & 0xFF);
        span[8] = (Byte)(height & 0xFF);
        span[9] = (Byte)((height >> 8) & 0xFF);
        span[10] = 0x70;    // 无全局调色板，颜色分辨率 8 位
        span[11] = 0;       // 背景色索引
        span[12] = 0;       // 像素宽高比
        writer.Advance(13);
    }

    /// <summary>写入 NETSCAPE2.0 循环扩展</summary>
    private static void WriteLoopExtension(IBufferWriter<Byte> writer, Int32 loopCount)
    {
        var span = writer.GetSpan(19);
        span[0] = 0x21;
        span[1] = 0xFF;
        span[2] = 11;
        span[3] = (Byte)'N'; span[4] = (Byte)'E'; span[5] = (Byte)'T'; span[6] = (Byte)'S';
        span[7] = (Byte)'C'; span[8] = (Byte)'A'; span[9] = (Byte)'P'; span[10] = (Byte)'E';
        span[11] = (Byte)'2'; span[12] = (Byte)'.'; span[13] = (Byte)'0';
        span[14] = 3;
        span[15] = 1;
        span[16] = (Byte)(loopCount & 0xFF);
        span[17] = (Byte)((loopCount >> 8) & 0xFF);
        span[18] = 0;
        writer.Advance(19);
    }

    /// <summary>写入图形控制扩展（处置方式 1，无透明色）</summary>
    private static void WriteControlExtension(IBufferWriter<Byte> writer, Int32 delay, GifDisposalMethod disposal, Int32 transparentIndex = -1)
    {
        var span = writer.GetSpan(8);
        span[0] = 0x21;
        span[1] = 0xF9;
        span[2] = 4;
        span[3] = (Byte)(((Int32)disposal << 2) | (transparentIndex >= 0 ? 1 : 0));
        span[4] = (Byte)(delay & 0xFF);
        span[5] = (Byte)((delay >> 8) & 0xFF);
        span[6] = (Byte)(transparentIndex >= 0 ? transparentIndex : 0);        // 透明色索引
        span[7] = 0;        // 块结束
        writer.Advance(8);
    }

    /// <summary>写入带局部调色板的图像帧</summary>
    private static void WriteFrameWithPalette(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> indices, Int32 width, Int32 height, Int32 colorCount, Byte[] palette, Boolean interlaced, Int32 x, Int32 y)
    {
        var bits = 1;
        while ((1 << bits) < colorCount) bits++;

        var span = writer.GetSpan(10 + palette.Length);
        span[0] = 0x2C;     // 图像描述符
        span[1] = (Byte)(x & 0xFF); span[2] = (Byte)((x >> 8) & 0xFF);
        span[3] = (Byte)(y & 0xFF); span[4] = (Byte)((y >> 8) & 0xFF);
        span[5] = (Byte)(width & 0xFF);
        span[6] = (Byte)((width >> 8) & 0xFF);
        span[7] = (Byte)(height & 0xFF);
        span[8] = (Byte)((height >> 8) & 0xFF);
        span[9] = (Byte)(0x80 | (interlaced ? 0x40 : 0) | (bits - 1));   // 局部调色板 + 可选隔行
        palette.AsSpan().CopyTo(span[10..]);
        writer.Advance(10 + palette.Length);

        WriteLzw(writer, indices, width, height, colorCount, interlaced);
    }
}
