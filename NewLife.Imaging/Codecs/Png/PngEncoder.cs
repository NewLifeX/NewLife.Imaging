using System.Buffers;
using System.IO.Compression;
using System.Text;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Png;

/// <summary>PNG 编码器</summary>
/// <remarks>输出 8/16 位灰度、真彩色或带 Alpha PNG，逐行选择最优滤波，可选 Adam7 隔行。</remarks>
internal static class PngEncoder
{
    /// <summary>编码图像帧为 PNG 数据</summary>
    public static Byte[] Encode(ImageFrame frame, ImageMetadata metadata = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(EstimateCapacity(frame));
        Encode(frame, writer, metadata, false);

        return writer.ToArray();
    }

    /// <summary>编码图像帧写入目标缓冲</summary>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, ImageMetadata metadata = null, Boolean interlaced = false, CompressionLevel compressionLevel = CompressionLevel.Optimal)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var width = frame.Width;
        var height = frame.Height;
        var channels = GetChannels(frame.Format);
        var sampleBytes = frame.Format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64 ? 2 : 1;
        var colorType = channels switch
        {
            1 => 0,
            3 => 2,
            4 => 6,
            _ => throw new NotSupportedException($"Pixel format {frame.Format} cannot be encoded as PNG."),
        };

        var rowBytes = width * channels * sampleBytes;
        var pool = ArrayPool<Byte>.Shared;
        var raw = pool.Rent(rowBytes);
        var prior = pool.Rent(rowBytes);
        var filtered = pool.Rent(rowBytes + 1);
        // 块缓冲要能容纳一整行（含滤波字节），超宽图不至于越界
        var block = pool.Rent(Math.Max(65536, rowBytes + 1));
        using var compressed = new CodecBufferWriter((Int32)Math.Min(Int32.MaxValue - 64L, (Int64)rowBytes * height / 4 + 1024));
        try
        {
            // zlib 头；压缩数据直接写入池化缓冲，不再构造整幅原始与滤波中间缓冲
            compressed.WriteByte(0x78);
            compressed.WriteByte(0x9C);

            var adler = 1u;
            var blockLength = 0;
            using (var deflate = new DeflateStream(new BufferWriterStream(compressed), compressionLevel, true))
            {
                void Emit(Int32 length)
                {
                    if (blockLength + length + 1 > block.Length)
                    {
                        deflate.Write(block, 0, blockLength);
                        adler = PngShared.Adler32Update(adler, new ReadOnlySpan<Byte>(block, 0, blockLength));
                        blockLength = 0;
                    }

                    new ReadOnlySpan<Byte>(filtered, 0, length + 1).CopyTo(new Span<Byte>(block, blockLength, length + 1));
                    blockLength += length + 1;
                }

                void FilterRow(ReadOnlySpan<Byte> source, ReadOnlySpan<Byte> above, Int32 length)
                {
                    var filter = SelectFilter(source, above, channels * sampleBytes, new Span<Byte>(filtered, 1, length));
                    filtered[0] = (Byte)filter;
                    Emit(length);
                }

                void WriteRow(Int32 length) =>
                    FilterRow(new ReadOnlySpan<Byte>(raw, 0, length), new ReadOnlySpan<Byte>(prior, 0, length), length);

                if (interlaced)
                {
                    for (var pass = 0; pass < 7; pass++)
                    {
                        var passWidth = (width - _adam7XStart[pass] + _adam7XStep[pass] - 1) / _adam7XStep[pass];
                        var passHeight = (height - _adam7YStart[pass] + _adam7YStep[pass] - 1) / _adam7YStep[pass];
                        if (passWidth <= 0 || passHeight <= 0) continue;

                        var passRowBytes = passWidth * channels * sampleBytes;
                        Array.Clear(prior, 0, passRowBytes);
                        for (var y = 0; y < passHeight; y++)
                        {
                            ExtractPassRow(frame, pass, y, channels, sampleBytes, raw);
                            WriteRow(passRowBytes);
                            Buffer.BlockCopy(raw, 0, prior, 0, passRowBytes);
                        }
                    }
                }
                else if (sampleBytes == 1 && frame.Format is PixelFormat.Gray8 or PixelFormat.Rgb24 or PixelFormat.Rgba32)
                {
                    // 行本身就是 PNG 需要的字节序（无通道交换），直接按帧行滤波，省掉整幅原始行与上一行复制
                    var zero = pool.Rent(rowBytes);
                    zero.AsSpan(0, rowBytes).Clear();
                    try
                    {
                        for (var y = 0; y < height; y++)
                        {
                            ReadOnlySpan<Byte> above = y > 0 ? frame.GetRowSpan(y - 1) : new ReadOnlySpan<Byte>(zero, 0, rowBytes);
                            FilterRow(frame.GetRowSpan(y), above, rowBytes);
                        }
                    }
                    finally
                    {
                        pool.Return(zero);
                    }
                }
                else
                {
                    Array.Clear(prior, 0, rowBytes);
                    for (var y = 0; y < height; y++)
                    {
                        ExtractRow(frame, y, channels, sampleBytes, raw);
                        WriteRow(rowBytes);
                        Buffer.BlockCopy(raw, 0, prior, 0, rowBytes);
                    }
                }

                if (blockLength > 0)
                {
                    deflate.Write(block, 0, blockLength);
                    adler = PngShared.Adler32Update(adler, new ReadOnlySpan<Byte>(block, 0, blockLength));
                }
            }

            var tail = compressed.GetSpan(4);
            tail[0] = (Byte)(adler >> 24);
            tail[1] = (Byte)(adler >> 16);
            tail[2] = (Byte)(adler >> 8);
            tail[3] = (Byte)adler;
            compressed.Advance(4);

            writer.WriteBytes(PngShared.Signature);

            Span<Byte> ihdr = stackalloc Byte[13];
            ihdr.Clear();
            WriteBE32(ihdr, 0, width);
            WriteBE32(ihdr, 4, height);
            ihdr[8] = (Byte)(sampleBytes * 8);
            ihdr[9] = (Byte)colorType;
            ihdr[12] = interlaced ? (Byte)1 : (Byte)0;

            PngShared.WriteChunk(writer, PngShared.IhdrType, ihdr);
            WriteMetadata(writer, metadata);
            PngShared.WriteChunk(writer, PngShared.IdatType, compressed.WrittenSpan);
            PngShared.WriteChunk(writer, PngShared.IendType, ReadOnlySpan<Byte>.Empty);
        }
        finally
        {
            pool.Return(block);
            pool.Return(filtered);
            pool.Return(prior);
            pool.Return(raw);
        }
    }

    /// <summary>编码索引调色板 PNG（颜色类型 3），按颜色数选择 1/2/4/8 位并写入 tRNS 透明色</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="metadata">元数据</param>
    /// <param name="colors">调色板最多颜色数</param>
    /// <param name="compressionLevel">Deflate 压缩级别</param>
    /// <remarks>半透明像素统一按二值透明处理：Alpha 小于 128 的像素写入预留的透明索引，其余不透明。</remarks>
    public static void EncodeIndexed(ImageFrame frame, IBufferWriter<Byte> writer, ImageMetadata metadata, Int32 colors, CompressionLevel compressionLevel) =>
        EncodeIndexed(frame, writer, metadata, colors, compressionLevel, false);

    /// <summary>编码索引调色板 PNG（颜色类型 3），按颜色数选择 1/2/4/8 位并写入 tRNS 透明色</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="metadata">元数据</param>
    /// <param name="colors">调色板最多颜色数</param>
    /// <param name="compressionLevel">Deflate 压缩级别</param>
    /// <param name="dither">是否启用 Floyd–Steinberg 误差扩散抖动</param>
    /// <remarks>半透明像素统一按二值透明处理：Alpha 小于 128 的像素写入预留的透明索引，其余不透明。</remarks>
    public static void EncodeIndexed(ImageFrame frame, IBufferWriter<Byte> writer, ImageMetadata metadata, Int32 colors, CompressionLevel compressionLevel, Boolean dither)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        if (colors < 1) colors = 1;
        if (colors > 256) colors = 256;
        var width = frame.Width;
        var height = frame.Height;

        // 调色板与逐像素读取都依赖 8 位通道布局，宽格式先统一转一次
        var source = frame.Format is PixelFormat.Gray8 or PixelFormat.Rgb24 or PixelFormat.Bgr24 or PixelFormat.Rgba32 or PixelFormat.Bgra32
            ? frame
            : ImageProcessor.Convert(frame, PixelFormat.Rgba32);
        if (dither) source = ImageProcessor.Quantize(source, colors, true);
        var hasAlpha = source.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32 && HasAlpha(source, 128);

        var palette = ImageProcessor.BuildPalette(source, hasAlpha && colors > 1 ? colors - 1 : colors);
        var transparentIndex = hasAlpha ? palette.Count : -1;
        var paletteBytes = new Byte[(palette.Count + (hasAlpha ? 1 : 0)) * 3];
        palette.Colors.Span.CopyTo(paletteBytes);
        var colorCount = paletteBytes.Length / 3;

        var indices = new Byte[width * height];
        var bytesPerPixel = source.Format.GetBytesPerPixel();
        var position = 0;
        for (var y = 0; y < height; y++)
        {
            var row = source.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                ImagePixels.Read(row, x * bytesPerPixel, source.Format, out var r, out var g, out var b, out var a);
                indices[position++] = transparentIndex >= 0 && a < 128 ? (Byte)transparentIndex : (Byte)palette.FindNearestIndex(r, g, b);
            }
        }

        var bitDepth = colorCount <= 2 ? 1 : colorCount <= 4 ? 2 : colorCount <= 16 ? 4 : 8;
        var rowBytes = (width * bitDepth + 7) / 8;
        var pool = ArrayPool<Byte>.Shared;
        var raw = pool.Rent(rowBytes);
        var prior = pool.Rent(rowBytes);
        var filtered = pool.Rent(rowBytes + 1);
        using var compressed = new CodecBufferWriter((Int32)Math.Min(Int32.MaxValue - 64L, (Int64)rowBytes * height / 2 + 1024));
        try
        {
            compressed.WriteByte(0x78);
            compressed.WriteByte(0x9C);

            var adler = 1u;
            using (var deflate = new DeflateStream(new BufferWriterStream(compressed), compressionLevel, true))
            {
                Array.Clear(prior, 0, rowBytes);
                for (var y = 0; y < height; y++)
                {
                    Array.Clear(raw, 0, rowBytes);
                    PackRow(indices, y * width, width, bitDepth, raw);

                    // 索引色按规范以 1 字节作为滤波步长
                    var filter = SelectFilter(new ReadOnlySpan<Byte>(raw, 0, rowBytes), new ReadOnlySpan<Byte>(prior, 0, rowBytes), 1, new Span<Byte>(filtered, 1, rowBytes));
                    filtered[0] = (Byte)filter;
                    deflate.Write(filtered, 0, rowBytes + 1);
                    adler = PngShared.Adler32Update(adler, new ReadOnlySpan<Byte>(filtered, 0, rowBytes + 1));
                    Buffer.BlockCopy(raw, 0, prior, 0, rowBytes);
                }
            }

            var tail = compressed.GetSpan(4);
            tail[0] = (Byte)(adler >> 24);
            tail[1] = (Byte)(adler >> 16);
            tail[2] = (Byte)(adler >> 8);
            tail[3] = (Byte)adler;
            compressed.Advance(4);

            writer.WriteBytes(PngShared.Signature);

            Span<Byte> ihdr = stackalloc Byte[13];
            ihdr.Clear();
            WriteBE32(ihdr, 0, width);
            WriteBE32(ihdr, 4, height);
            ihdr[8] = (Byte)bitDepth;
            ihdr[9] = 3;
            PngShared.WriteChunk(writer, PngShared.IhdrType, ihdr);

            PngShared.WriteChunk(writer, "PLTE"u8, paletteBytes);
            if (hasAlpha && transparentIndex >= 0)
            {
                var trns = new Byte[colorCount];
                for (var i = 0; i < trns.Length; i++) trns[i] = 255;
                trns[transparentIndex] = 0;
                PngShared.WriteChunk(writer, "tRNS"u8, trns);
            }

            WriteMetadata(writer, metadata);
            PngShared.WriteChunk(writer, PngShared.IdatType, compressed.WrittenSpan);
            PngShared.WriteChunk(writer, PngShared.IendType, ReadOnlySpan<Byte>.Empty);
        }
        finally
        {
            pool.Return(filtered);
            pool.Return(prior);
            pool.Return(raw);
        }
    }

    /// <summary>把一行索引按位深打包成 PNG 扫描行</summary>
    private static void PackRow(Byte[] indices, Int32 offset, Int32 width, Int32 bitDepth, Byte[] destination)
    {
        switch (bitDepth)
        {
            case 8:
                Buffer.BlockCopy(indices, offset, destination, 0, width);
                break;
            case 4:
                for (var x = 0; x < width; x++)
                {
                    var index = indices[offset + x];
                    destination[x >> 1] |= (Byte)((x & 1) == 0 ? index << 4 : index);
                }
                break;
            case 2:
                for (var x = 0; x < width; x++)
                {
                    var index = indices[offset + x];
                    destination[x >> 2] |= (Byte)(index << ((3 - (x & 3)) * 2));
                }
                break;
            default:
                for (var x = 0; x < width; x++)
                {
                    var index = indices[offset + x];
                    destination[x >> 3] |= (Byte)(index << (7 - (x & 7)));
                }
                break;
        }
    }

    /// <summary>检查 32 位帧是否存在 Alpha 小于阈值的像素</summary>
    private static Boolean HasAlpha(ImageFrame frame, Byte threshold)
    {
        var pixels = frame.GetPixelSpan();
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] < threshold) return true;
        }

        return false;
    }

    private static void WriteMetadata(IBufferWriter<Byte> writer, ImageMetadata metadata)
    {
        if (metadata == null) return;

        if (metadata.DpiX > 0 || metadata.DpiY > 0)
        {
            var dpiX = metadata.DpiX > 0 ? (Int32)Math.Round(metadata.DpiX / 0.0254) : 0;
            var dpiY = metadata.DpiY > 0 ? (Int32)Math.Round(metadata.DpiY / 0.0254) : dpiX;
            var payload = new Byte[9];
            WriteBE32(payload, 0, dpiX);
            WriteBE32(payload, 4, dpiY);
            payload[8] = 1;
            WriteChunk(writer, "pHYs", payload);
        }

        if (metadata.Exif != null && metadata.Exif.Length > 0) WriteChunk(writer, "eXIf", metadata.Exif);

        if (metadata.Cicp is { Length: 4 }) WriteChunk(writer, "cICP", metadata.Cicp);
        if (metadata.Mdcv is { Length: 24 }) WriteChunk(writer, "mDCV", metadata.Mdcv);
        if (metadata.Clli is { Length: 4 }) WriteChunk(writer, "cLLI", metadata.Clli);

        if (metadata.Xmp != null && metadata.Xmp.Length > 0)
        {
            var keyword = Encoding.ASCII.GetBytes("XML:com.adobe.xmp");
            var payload = new Byte[keyword.Length + 5 + metadata.Xmp.Length];
            keyword.CopyTo(payload, 0);
            metadata.Xmp.CopyTo(payload, keyword.Length + 5);
            WriteChunk(writer, "iTXt", payload);
        }

        if (metadata.IccProfile != null && metadata.IccProfile.Length > 0)
        {
            var name = Encoding.ASCII.GetBytes("ICC");
            var compressed = PngShared.CompressZlib(metadata.IccProfile);
            var payload = new Byte[name.Length + 2 + compressed.Length];
            name.CopyTo(payload, 0);
            compressed.CopyTo(payload, name.Length + 2);
            WriteChunk(writer, "iCCP", payload);
        }

        if (metadata.Comment != null) WriteText(writer, "Comment", metadata.Comment);

        foreach (var item in metadata.Text)
        {
            if (item.Key == null || item.Value == null) continue;
            WriteText(writer, item.Key, item.Value);
        }
    }

    private static void WriteText(IBufferWriter<Byte> writer, String keyword, String value)
    {
        var key = Encoding.ASCII.GetBytes(keyword);
        var text = Encoding.UTF8.GetBytes(value);
        if (key.Length == 0 || key.Length + 1 + text.Length > 65535) return;

        var payload = new Byte[key.Length + 1 + text.Length];
        key.CopyTo(payload, 0);
        text.CopyTo(payload, key.Length + 1);
        WriteChunk(writer, "tEXt", payload);
    }

    private static void WriteChunk(IBufferWriter<Byte> writer, String type, ReadOnlySpan<Byte> data) => PngShared.WriteChunk(writer, Encoding.ASCII.GetBytes(type), data);

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var length = (Int64)frame.Width * frame.Height / 2 + 1024;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }

    private static readonly Int32[] _adam7XStart = [0, 4, 0, 2, 0, 1, 0];
    private static readonly Int32[] _adam7YStart = [0, 0, 4, 0, 2, 0, 1];
    private static readonly Int32[] _adam7XStep = [8, 8, 4, 4, 2, 2, 1];
    private static readonly Int32[] _adam7YStep = [8, 8, 8, 4, 4, 2, 2];

    private static void ExtractPassRow(ImageFrame frame, Int32 pass, Int32 y, Int32 channels, Int32 sampleBytes, Byte[] destination)
    {
        var source = frame.GetRowSpan(_adam7YStart[pass] + y * _adam7YStep[pass]);
        var passWidth = (frame.Width - _adam7XStart[pass] + _adam7XStep[pass] - 1) / _adam7XStep[pass];
        for (var x = 0; x < passWidth; x++)
        {
            var sx = _adam7XStart[pass] + x * _adam7XStep[pass];
            var s = sx * channels * sampleBytes;
            var d = x * channels * sampleBytes;
            if (sampleBytes == 2)
            {
                for (var c = 0; c < channels; c++)
                {
                    destination[d + c * 2] = source[s + c * 2 + 1];
                    destination[d + c * 2 + 1] = source[s + c * 2];
                }
            }
            else if (channels == 1)
            {
                destination[d] = source[s];
            }
            else if (channels == 3)
            {
                if (frame.Format == PixelFormat.Bgr24)
                {
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                }
                else
                {
                    destination[d] = source[s];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s + 2];
                }
            }
            else
            {
                if (frame.Format == PixelFormat.Bgra32)
                {
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                    destination[d + 3] = source[s + 3];
                }
                else
                {
                    destination[d] = source[s];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s + 2];
                    destination[d + 3] = source[s + 3];
                }
            }
        }
    }

    private static Int32 GetChannels(PixelFormat format) => format switch
    {
        PixelFormat.Gray8 or PixelFormat.Gray16 => 1,
        PixelFormat.Rgb24 or PixelFormat.Bgr24 or PixelFormat.Rgb48 => 3,
        PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgba64 => 4,
        _ => throw new NotSupportedException($"Pixel format {format} cannot be encoded as PNG."),
    };

    private static void ExtractRow(ImageFrame frame, Int32 y, Int32 channels, Int32 sampleBytes, Byte[] destination)
    {
        var source = frame.GetRowSpan(y);
        var width = frame.Width;

        if (sampleBytes == 2)
        {
            var length = width * channels * 2;
            for (var i = 0; i < length; i += 2)
            {
                destination[i] = source[i + 1];
                destination[i + 1] = source[i];
            }

            return;
        }

        if (channels == 1)
        {
            source.CopyTo(destination);
            return;
        }

        if (channels == 4)
        {
            if (frame.Format == PixelFormat.Rgba32)
            {
                source.CopyTo(destination);
            }
            else
            {
                for (var x = 0; x < width; x++)
                {
                    var s = x * 4;
                    var d = x * 4;
                    destination[d] = source[s + 2];
                    destination[d + 1] = source[s + 1];
                    destination[d + 2] = source[s];
                    destination[d + 3] = source[s + 3];
                }
            }

            return;
        }

        if (frame.Format == PixelFormat.Rgb24)
        {
            source.CopyTo(destination);
        }
        else
        {
            for (var x = 0; x < width; x++)
            {
                var s = x * 3;
                var d = x * 3;
                destination[d] = source[s + 2];
                destination[d + 1] = source[s + 1];
                destination[d + 2] = source[s];
            }
        }
    }

    private static Int32 SelectFilter(ReadOnlySpan<Byte> row, ReadOnlySpan<Byte> prior, Int32 bpp, Span<Byte> destination) =>
        PngFilterEncoder.SelectFilter(row, prior, bpp, destination);

    private static void WriteBE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value >> 24);
        buffer[offset + 1] = (Byte)(value >> 16);
        buffer[offset + 2] = (Byte)(value >> 8);
        buffer[offset + 3] = (Byte)value;
    }
}
