using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NewLife.Imaging.Codecs.Gif;

/// <summary>GIF 解码器</summary>
/// <remarks>
/// 支持 GIF87a/89a：全局/局部调色板、LZW、透明色、隔行与动画帧。
/// 动画帧按处置方式合成到逻辑画布，返回每一帧的完整画面。
/// </remarks>
internal static class GifDecoder
{
    /// <summary>解码 GIF 的第一帧</summary>
    /// <param name="data">GIF 数据</param>
    /// <param name="outputBuffer">可选输出缓冲，长度足够时直接写入该内存以避免整幅分配</param>
    /// <returns>解码得到的图像帧</returns>
    public static ImageFrame Decode(ReadOnlyMemory<Byte> data, Memory<Byte> outputBuffer = default)
    {
        var frames = DecodeFrames(data.Span, outputBuffer);
        if (frames.Count == 0) throw new InvalidDataException("The GIF contains no frames.");

        return frames[0];
    }

    /// <summary>解码 GIF 的所有帧</summary>
    public static List<ImageFrame> DecodeFrames(ReadOnlyMemory<Byte> data) => DecodeFrames(data.Span);

    private static List<ImageFrame> DecodeFrames(ReadOnlySpan<Byte> data, Memory<Byte> outputBuffer = default)
    {
        if (!IsGif(data)) throw new InvalidDataException("Not a GIF file.");

        var width = ReadLE16(data, 6);
        var height = ReadLE16(data, 8);
        if (width <= 0 || height <= 0) throw new InvalidDataException("The GIF dimensions are invalid.");
        if ((Int64)width * height * 4 > Int32.MaxValue) throw new InvalidDataException("The GIF image is too large.");

        var packed = data[10];
        var globalTable = (packed & 0x80) != 0 ? ReadColorTable(data, 13, 1 << ((packed & 7) + 1)) : null;
        var position = 13 + (globalTable?.Length ?? 0);

        // 画布优先使用调用方缓冲；复用时不清零，由首帧判断是否覆盖整幅来决定
        var size = width * height * 4;
        var canvasMemory = outputBuffer;
        var canvasCleared = false;
        if (canvasMemory.Length < size)
        {
            canvasMemory = new Byte[size].AsMemory();
            canvasCleared = true;
        }

        var canvas = canvasMemory.Span.Slice(0, size);

        var frames = new List<ImageFrame>();
        var control = new GifControl();
        var lastDisposal = 0;
        var lastLeft = 0;
        var lastTop = 0;
        var lastWidth = 0;
        var lastHeight = 0;
        Byte[] savedCanvas = null;
        var lastFrameShared = false;

        while (position < data.Length)
        {
            var block = data[position++];
            if (block == 0x3B) break;

            if (block == 0x21)
            {
                ReadExtension(data, ref position, control);
                continue;
            }

            if (block != 0x2C)
            {
                position--;
                break;
            }

            // 应用上一帧的处置方式
            if (frames.Count > 0)
            {
                if (lastDisposal == 2)
                {
                    ClearRect(canvas, width, lastLeft, lastTop, lastWidth, lastHeight);
                }
                else if (lastDisposal == 3 && savedCanvas != null)
                {
                    savedCanvas.CopyTo(canvas);
                }
            }

            // 处置方式 3 需要保存当前帧绘制前的画布，供下一帧恢复
            var before = control.Disposal == 3 ? canvas.ToArray() : null;

            // 上一帧与画布共用缓冲时先固化，避免本帧绘制覆盖它
            if (frames.Count > 0 && lastFrameShared)
            {
                frames[^1] = new ImageFrame(width, height, PixelFormat.Rgba32, width * 4, canvas.ToArray());
                lastFrameShared = false;
            }

            var frame = DecodeImage(data, ref position, globalTable, control, width, height, canvas, canvasMemory, ref canvasCleared);
            frames.Add(frame);
            lastFrameShared = true;

            lastDisposal = control.Disposal;
            lastLeft = control.Left;
            lastTop = control.Top;
            lastWidth = control.Width;
            lastHeight = control.Height;
            savedCanvas = before;
            control = new GifControl();
        }

        return frames;
    }

    /// <summary>读取 GIF 动画元数据：帧数、各帧延时与循环次数</summary>
    /// <param name="span">GIF 数据</param>
    /// <param name="metadata">解析结果</param>
    /// <returns>解析成功时返回 true</returns>
    /// <remarks>只走块结构，不解码像素，因此可以快速判断动画属性。</remarks>
    public static Boolean TryReadMetadata(ReadOnlySpan<Byte> span, out ImageMetadata metadata)
    {
        metadata = null;
        if (span.Length < 13 || !IsGif(span)) return false;

        var packed = span[10];
        var position = 13 + ((packed & 0x80) != 0 ? 3 * (1 << ((packed & 7) + 1)) : 0);

        var delays = new List<Int32>();
        var loopCount = 0;
        var delay = 0;

        while (position < span.Length)
        {
            var block = span[position++];
            if (block == 0x3B) break;

            if (block == 0x21)
            {
                if (position >= span.Length) break;

                var label = span[position++];
                if (label == 0xF9)
                {
                    if (position >= span.Length) break;

                    var size = span[position];
                    if (size >= 4 && position + 3 < span.Length) delay = ReadLE16(span, position + 2);
                    position += size + 1;
                    if (position < span.Length && span[position] == 0) position++;
                    continue;
                }

                if (label == 0xFF && position + 12 <= span.Length && span[position] == 11)
                {
                    // NETSCAPE2.0 应用扩展携带循环次数
                    var ident = span.Slice(position + 1, 11);
                    if (ident[0] == 'N' && ident[1] == 'E' && ident[2] == 'T' && ident[3] == 'S')
                    {
                        var sub = position + 12;
                        if (sub + 5 <= span.Length && span[sub] == 3 && span[sub + 1] == 1) loopCount = ReadLE16(span, sub + 2);
                    }
                }

                SkipSubBlocks(span, ref position);
                continue;
            }

            if (block != 0x2C) break;
            if (position + 9 > span.Length) break;

            var localPacked = span[position + 8];
            position += 9 + ((localPacked & 0x80) != 0 ? 3 * (1 << ((localPacked & 7) + 1)) : 0);
            if (position < span.Length) position++;
            SkipSubBlocks(span, ref position);

            delays.Add(delay * 10);    // GIF 延时单位是 1/100 秒，统一换算成毫秒
            delay = 0;
        }

        if (delays.Count == 0) return false;

        metadata = new ImageMetadata
        {
            FrameCount = delays.Count,
            FrameDelays = delays.ToArray(),
            LoopCount = loopCount,
        };

        return true;
    }

    /// <summary>读取 GIF 文件头信息</summary>
    public static Boolean TryReadInfo(ReadOnlySpan<Byte> span, out ImageFileInfo info)
    {
        info = null;
        if (span.Length < 13 || !IsGif(span)) return false;

        var data = span.ToArray();
        var width = ReadLE16(data, 6);
        var height = ReadLE16(data, 8);
        if (width <= 0 || height <= 0) return false;

        var packed = data[10];
        var bitDepth = (packed & 7) + 1;
        var globalTableSize = (packed & 0x80) != 0 ? 1 << bitDepth : 0;
        var position = 13 + globalTableSize * 3;
        var frameCount = 0;

        while (position < data.Length)
        {
            var block = data[position++];
            if (block == 0x3B) break;

            if (block == 0x21)
            {
                SkipExtension(data, ref position);
                continue;
            }

            if (block != 0x2C) break;

            frameCount++;
            if (position + 9 > data.Length) break;

            var imagePacked = data[position + 8];
            var localTableSize = (imagePacked & 0x80) != 0 ? 1 << ((imagePacked & 7) + 1) : 0;
            position += 9 + localTableSize * 3;
            if (position >= data.Length) break;
            position++; // LZW minimum code size
            SkipSubBlocks(data, ref position);
        }

        info = new ImageFileInfo(width, height, "GIF", frameCount < 1 ? 1 : frameCount, bitDepth, 1);
        return true;
    }

    private static Boolean IsGif(ReadOnlySpan<Byte> data) =>
        data.Length >= 6 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F' && data[3] == '8' &&
        (data[4] == '7' || data[4] == '9') && data[5] == 'a';

    private static Int32 ReadLE16(ReadOnlySpan<Byte> data, Int32 offset) => data[offset] | data[offset + 1] << 8;

    private static Byte[] ReadColorTable(ReadOnlySpan<Byte> data, Int32 offset, Int32 count)
    {
        var table = new Byte[count * 3];
        if (offset + table.Length > data.Length) throw new InvalidDataException("The GIF color table is truncated.");

        data.Slice(offset, table.Length).CopyTo(table);
        return table;
    }

    private static void ReadExtension(ReadOnlySpan<Byte> data, ref Int32 position, GifControl control)
    {
        if (position >= data.Length) return;

        var label = data[position++];
        if (label == 0xF9)
        {
            if (position >= data.Length) return;
            var size = data[position++];
            if (size < 4 || position + size > data.Length) return;

            var packed = data[position];
            control.Disposal = (packed >> 2) & 7;
            control.Transparent = (packed & 1) != 0;
            control.Delay = ReadLE16(data, position + 1);
            control.TransparentIndex = data[position + 3];
            control.Left = 0;
            control.Top = 0;
            control.Width = 0;
            control.Height = 0;
            position += size;

            if (position < data.Length && data[position] == 0) position++;
            return;
        }

        SkipSubBlocks(data, ref position);
    }

    private static void SkipExtension(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        if (position >= data.Length) return;

        var label = data[position++];
        if (label == 0xF9)
        {
            if (position >= data.Length) return;
            var size = data[position++];
            position += size;
            if (position < data.Length && data[position] == 0) position++;
            return;
        }

        SkipSubBlocks(data, ref position);
    }

    private static void SkipSubBlocks(ReadOnlySpan<Byte> data, ref Int32 position)
    {
        while (position < data.Length)
        {
            var size = data[position++];
            if (size == 0) return;

            position += size;
        }
    }

    private static Byte[] ReadSubBlocks(ReadOnlySpan<Byte> data, ref Int32 position, out Int32 length)
    {
        // 先量长度再一次性租缓冲，避免 MemoryStream 扩容与 ToArray 二次拷贝
        var total = 0;
        var scan = position;
        while (scan < data.Length)
        {
            var size = data[scan++];
            if (size == 0) break;
            if (scan + size > data.Length) throw new InvalidDataException("The GIF data block is truncated.");

            total += size;
            scan += size;
        }

        var buffer = ArrayPool<Byte>.Shared.Rent(total);
        var offset = 0;
        while (position < data.Length)
        {
            var size = data[position++];
            if (size == 0) break;
            if (position + size > data.Length) throw new InvalidDataException("The GIF data block is truncated.");

            data.Slice(position, size).CopyTo(buffer.AsSpan(offset));
            offset += size;
            position += size;
        }

        length = total;
        return buffer;
    }

    private static ImageFrame DecodeImage(ReadOnlySpan<Byte> data, ref Int32 position, Byte[] globalTable, GifControl control, Int32 canvasWidth, Int32 canvasHeight, Span<Byte> canvas, Memory<Byte> canvasMemory, ref Boolean canvasCleared)
    {
        if (position + 9 > data.Length) throw new InvalidDataException("The GIF image descriptor is truncated.");

        var left = ReadLE16(data, position);
        var top = ReadLE16(data, position + 2);
        var width = ReadLE16(data, position + 4);
        var height = ReadLE16(data, position + 6);
        var packed = data[position + 8];
        position += 9;

        if (width <= 0 || height <= 0) throw new InvalidDataException("The GIF frame dimensions are invalid.");

        Byte[] table = null;
        if ((packed & 0x80) != 0)
        {
            var count = 1 << ((packed & 7) + 1);
            table = ReadColorTable(data, position, count);
            position += count * 3;
        }
        table ??= globalTable ?? throw new InvalidDataException("The GIF color table is missing.");

        if (position >= data.Length) throw new InvalidDataException("The GIF image data is truncated.");
        var minCodeSize = data[position++];
        var compressed = ReadSubBlocks(data, ref position, out var compressedLength);
        var interlaced = (packed & 0x40) != 0;
        var pixelCount = width * height;

        control.Left = left;
        control.Top = top;
        control.Width = width;
        control.Height = height;

        // 首帧覆盖整幅且不透明时无需预先清零，省掉整幅内存写入
        if (!canvasCleared)
        {
            var full = !interlaced && !control.Transparent && left == 0 && top == 0 && width == canvasWidth && height == canvasHeight;
            if (!full) canvas.Clear();
            canvasCleared = true;
        }

        // 调色板展开成 32 位整像素，逐像素从 5 次内存访问降为 2 次；LZW 直接写画布时再省掉索引缓冲与二次遍历
        var colorCount = Math.Min(256, table.Length / 3);
        var palette = ArrayPool<UInt32>.Shared.Rent(256);
        try
        {
            for (var i = 0; i < colorCount; i++)
                palette[i] = (UInt32)table[i * 3] | (UInt32)table[i * 3 + 1] << 8 | (UInt32)table[i * 3 + 2] << 16 | 0xFF000000u;

            // 调色板外的索引按透明黑处理，直写路径因此省掉每像素的范围判断
            Array.Clear(palette, colorCount, 256 - colorCount);

            if (!interlaced && !control.Transparent && left == 0 && width == canvasWidth && top >= 0 && top + height <= canvasHeight)
            {
                DecodeLzw(compressed, compressedLength, minCodeSize, pixelCount, canvas, top * canvasWidth * 4, palette, default);
            }
            else
            {
                var indices = ArrayPool<Byte>.Shared.Rent(pixelCount);
                try
                {
                    DecodeLzw(compressed, compressedLength, minCodeSize, pixelCount, default, 0, palette, indices.AsSpan(0, pixelCount));

                    var canvas32 = MemoryMarshal.Cast<Byte, UInt32>(canvas);
                    for (var row = 0; row < height; row++)
                    {
                        var y = interlaced ? InterlacedRow(row, height) : row;
                        var cy = top + y;
                        if (cy < 0 || cy >= canvasHeight) continue;

                        var source = row * width;
                        for (var x = 0; x < width; x++)
                        {
                            var cx = left + x;
                            if (cx < 0 || cx >= canvasWidth) continue;

                            var index = indices[source + x];
                            if (control.Transparent && index == control.TransparentIndex) continue;
                            if (index >= colorCount) continue;

                            canvas32[cy * canvasWidth + cx] = palette[index];
                        }
                    }
                }
                finally
                {
                    ArrayPool<Byte>.Shared.Return(indices);
                }
            }
        }
        finally
        {
            ArrayPool<UInt32>.Shared.Return(palette);
            ArrayPool<Byte>.Shared.Return(compressed);
        }

        // 画布直接交给最后一帧，单帧 GIF 因此省掉一次整幅拷贝
        return ImageFrame.CreateDecoded(canvasWidth, canvasHeight, PixelFormat.Rgba32, canvasMemory);
    }

    private static Int32 InterlacedRow(Int32 row, Int32 height)
    {
        var pass = 0;
        var start = 0;
        var step = 8;
        while (true)
        {
            var count = (height - start + step - 1) / step;
            if (row < count) return start + row * step;

            row -= count;
            pass++;
            if (pass == 1) { start = 4; step = 8; }
            else if (pass == 2) { start = 2; step = 4; }
            else if (pass == 3) { start = 1; step = 2; }
            else return height - 1;
        }
    }

    private static void ClearRect(Span<Byte> canvas, Int32 canvasWidth, Int32 left, Int32 top, Int32 width, Int32 height)
    {
        var canvasHeight = canvas.Length / (canvasWidth * 4);
        var right = Math.Min(left + width, canvasWidth);
        var bottom = Math.Min(top + height, canvasHeight);
        if (left < 0) left = 0;
        if (top < 0) top = 0;

        for (var y = top; y < bottom; y++)
        {
            var offset = (y * canvasWidth + left) * 4;
            canvas.Slice(offset, (right - left) * 4).Clear();
        }
    }

    private static void DecodeLzw(Byte[] data, Int32 length, Int32 minCodeSize, Int32 pixelCount, Span<Byte> canvas, Int32 canvasBase, Span<UInt32> palette, Span<Byte> indices)
    {
        if (minCodeSize < 2 || minCodeSize > 8) throw new InvalidDataException("Invalid GIF LZW minimum code size.");

        var clearCode = 1 << minCodeSize;
        var endCode = clearCode + 1;
        var prefix = ArrayPool<Int32>.Shared.Rent(4096);
        var lengthTable = ArrayPool<Int32>.Shared.Rent(4096);
        var suffix = ArrayPool<Byte>.Shared.Rent(4096);
        var first = ArrayPool<Byte>.Shared.Rent(4096);
        var stack = ArrayPool<Byte>.Shared.Rent(4097);
        try
        {
            DecodeLzwCore(data, length, minCodeSize, pixelCount, canvas, canvasBase, palette, indices, clearCode, endCode, prefix, lengthTable, suffix, first, stack);
        }
        finally
        {
            ArrayPool<Int32>.Shared.Return(prefix);
            ArrayPool<Int32>.Shared.Return(lengthTable);
            ArrayPool<Byte>.Shared.Return(suffix);
            ArrayPool<Byte>.Shared.Return(first);
            ArrayPool<Byte>.Shared.Return(stack);
        }
    }

    private static void DecodeLzwCore(Byte[] data, Int32 length, Int32 minCodeSize, Int32 pixelCount, Span<Byte> canvas, Int32 canvasBase, Span<UInt32> palette, Span<Byte> indices, Int32 clearCode, Int32 endCode, Int32[] prefix, Int32[] lengthTable, Byte[] suffix, Byte[] first, Byte[] stack)
    {
        // 全流程走引用访问，热点循环里每个像素省下 3 次数组范围判断
        var direct = indices.IsEmpty;
        ref var src = ref MemoryMarshal.GetReference(data.AsSpan());
        ref var prefixRef = ref MemoryMarshal.GetReference(prefix.AsSpan());
        ref var lengthRef = ref MemoryMarshal.GetReference(lengthTable.AsSpan());
        ref var suffixRef = ref MemoryMarshal.GetReference(suffix.AsSpan());
        ref var firstRef = ref MemoryMarshal.GetReference(first.AsSpan());
        ref var stackRef = ref MemoryMarshal.GetReference(stack.AsSpan());
        ref var canvasRef = ref MemoryMarshal.GetReference(canvas);
        ref var paletteRef = ref MemoryMarshal.GetReference(palette);
        ref var indexRef = ref MemoryMarshal.GetReference(indices);

        for (var i = 0; i < clearCode; i++)
        {
            Unsafe.Add(ref prefixRef, i) = -1;
            Unsafe.Add(ref lengthRef, i) = 1;
            Unsafe.Add(ref suffixRef, i) = (Byte)i;
            Unsafe.Add(ref firstRef, i) = (Byte)i;
        }

        var next = endCode + 1;
        var codeSize = minCodeSize + 1;
        var oldCode = -1;
        var outputPosition = 0;
        var bitBuffer = 0ul;
        var bitCount = 0;
        var position = 0;

        while (true)
        {
            // 取码内联，避免局部函数把热变量固定到栈帧
            if (bitCount < codeSize)
            {
                // 一次喂入 4 字节，12 位码平均取字节次数从 1.5 次降到 0.4 次
                if (position + 4 <= length)
                {
                    bitBuffer |= (UInt64)Unsafe.ReadUnaligned<UInt32>(ref Unsafe.Add(ref src, position)) << bitCount;
                    position += 4;
                    bitCount += 32;
                }
                else
                {
                    while (bitCount < codeSize && position < length)
                    {
                        bitBuffer |= (UInt64)Unsafe.Add(ref src, position++) << bitCount;
                        bitCount += 8;
                    }

                    if (bitCount < codeSize) break;
                }
            }

            var code = (Int32)(bitBuffer & ((1ul << codeSize) - 1));
            bitBuffer >>= codeSize;
            bitCount -= codeSize;

            if (code == endCode) break;

            if (code == clearCode)
            {
                next = endCode + 1;
                codeSize = minCodeSize + 1;
                oldCode = -1;
                continue;
            }

            if (oldCode < 0)
            {
                if (code >= clearCode) throw new InvalidDataException("Invalid GIF LZW code.");
                if (outputPosition < pixelCount)
                {
                    var index = Unsafe.Add(ref suffixRef, code);
                    if (direct) Unsafe.WriteUnaligned(ref Unsafe.Add(ref canvasRef, canvasBase + (outputPosition << 2)), Unsafe.Add(ref paletteRef, index));
                    else Unsafe.Add(ref indexRef, outputPosition) = index;
                }

                outputPosition++;
                oldCode = code;
                continue;
            }

            var kwkwk = code == next;
            if (code > next) throw new InvalidDataException("Invalid GIF LZW code.");

            var node = kwkwk ? oldCode : code;
            var end = outputPosition + Unsafe.Add(ref lengthRef, node);
            if (end <= pixelCount)
            {
                // 已知串长后从末字节向前回填，直接落位到目标，省掉栈数组的往返搬运
                var i = end;
                var walk = node;
                if (direct)
                {
                    while (i > outputPosition)
                    {
                        i--;
                        Unsafe.WriteUnaligned(ref Unsafe.Add(ref canvasRef, canvasBase + (i << 2)), Unsafe.Add(ref paletteRef, Unsafe.Add(ref suffixRef, walk)));
                        walk = Unsafe.Add(ref prefixRef, walk);
                    }
                }
                else
                {
                    while (i > outputPosition)
                    {
                        i--;
                        Unsafe.Add(ref indexRef, i) = Unsafe.Add(ref suffixRef, walk);
                        walk = Unsafe.Add(ref prefixRef, walk);
                    }
                }

                if (kwkwk)
                {
                    if (end < pixelCount)
                    {
                        var index = Unsafe.Add(ref firstRef, oldCode);
                        if (direct) Unsafe.WriteUnaligned(ref Unsafe.Add(ref canvasRef, canvasBase + (end << 2)), Unsafe.Add(ref paletteRef, index));
                        else Unsafe.Add(ref indexRef, end) = index;
                    }

                    end++;
                }

                outputPosition = end > pixelCount ? pixelCount : end;
            }
            else
            {
                // 帧尾截断，只写能放下的前缀
                var depth = 0;
                if (kwkwk) Unsafe.Add(ref stackRef, depth++) = Unsafe.Add(ref firstRef, oldCode);
                var walk = node;
                while (walk >= 0)
                {
                    Unsafe.Add(ref stackRef, depth++) = Unsafe.Add(ref suffixRef, walk);
                    walk = Unsafe.Add(ref prefixRef, walk);
                }

                while (depth > 0 && outputPosition < pixelCount)
                {
                    var index = Unsafe.Add(ref stackRef, --depth);
                    if (direct) Unsafe.WriteUnaligned(ref Unsafe.Add(ref canvasRef, canvasBase + (outputPosition << 2)), Unsafe.Add(ref paletteRef, index));
                    else Unsafe.Add(ref indexRef, outputPosition) = index;
                    outputPosition++;
                }
            }

            if (next < 4096)
            {
                Unsafe.Add(ref prefixRef, next) = oldCode;
                Unsafe.Add(ref lengthRef, next) = Unsafe.Add(ref lengthRef, oldCode) + 1;
                Unsafe.Add(ref suffixRef, next) = kwkwk ? Unsafe.Add(ref firstRef, oldCode) : Unsafe.Add(ref firstRef, code);
                Unsafe.Add(ref firstRef, next) = Unsafe.Add(ref firstRef, oldCode);
                next++;
                if (next == 1 << codeSize && codeSize < 12) codeSize++;
            }

            oldCode = code;
        }

        if (outputPosition < pixelCount) throw new InvalidDataException("The GIF pixel data ended early.");
    }

    private sealed class GifControl
    {
        public Int32 Disposal;
        public Boolean Transparent;
        public Int32 TransparentIndex;
        public Int32 Delay;
        public Int32 Left;
        public Int32 Top;
        public Int32 Width;
        public Int32 Height;
    }
}


