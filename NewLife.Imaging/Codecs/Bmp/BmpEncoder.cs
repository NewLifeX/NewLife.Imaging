using System.Buffers;

using NewLife.Imaging.Codecs.Png;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Bmp;

/// <summary>BMP 编码器</summary>
/// <remarks>
/// 支持 1/2/4/8 位调色板、16 位（5-5-5 或 BI_BITFIELDS 5-6-5）、24/32 位真彩色、
/// RLE4/RLE8、OS/2 12 字节头与嵌入 PNG（BI_PNG）；像素行按 4 字节对齐且自底向上存放。
/// </remarks>
internal static class BmpEncoder
{
    /// <summary>将图像帧编码为 BMP 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP，否则输出 24 位</param>
    /// <returns>BMP 文件字节数组</returns>
    public static Byte[] Encode(ImageFrame frame, Boolean keepAlpha) =>
        Encode(frame, new BmpEncodeOptions { BitsPerPixel = keepAlpha ? 32 : 24 });

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP，否则输出 24 位</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, Boolean keepAlpha) =>
        Encode(frame, writer, new BmpEncodeOptions { BitsPerPixel = keepAlpha ? 32 : 24 });

    /// <summary>按选项将图像帧编码为 BMP 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="options">编码选项</param>
    /// <returns>BMP 文件字节数组</returns>
    public static Byte[] Encode(ImageFrame frame, BmpEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(1024);
        Encode(frame, writer, options);

        return writer.ToArray();
    }

    /// <summary>按选项将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, BmpEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        options ??= new BmpEncodeOptions();
        var bits = options.BitsPerPixel;
        if (bits == 0) bits = 24;
        if (bits is not (1 or 2 or 4 or 8 or 16 or 24 or 32)) throw new ArgumentOutOfRangeException(nameof(options), bits, "BMP bits per pixel must be 1, 2, 4, 8, 16, 24 or 32.");
        if (options.Os2Header && bits is 16 or 32) throw new NotSupportedException("OS/2 BMP does not support 16 or 32 bits per pixel.");
        if (options.Compression is BmpCompression.Rle4 or BmpCompression.Rle8 && bits is not (4 or 8)) throw new ArgumentException("BMP RLE requires 4 or 8 bits per pixel.", nameof(options));
        if (options.Compression == BmpCompression.Bitfields && bits != 16) throw new ArgumentException("BMP BI_BITFIELDS encoding requires 16 bits per pixel.", nameof(options));

        if (options.EmbeddedPng)
        {
            EncodeEmbeddedPng(frame, writer);
            return;
        }

        if (bits <= 8)
        {
            EncodeIndexed(frame, writer, bits, options);
            return;
        }
        if (bits == 16)
        {
            Encode16(frame, writer, options);
            return;
        }

        EncodeTrueColor(frame, writer, bits, options);
    }

    private static void EncodeEmbeddedPng(ImageFrame frame, IBufferWriter<Byte> writer)
    {
        var png = PngEncoder.Encode(frame);
        var header = BuildHeader(frame.Width, frame.Height, 32, 5, png.Length, 0, 0, false, false);
        writer.WriteBytes(header);
        writer.WriteBytes(png);
    }

    private static void EncodeTrueColor(ImageFrame frame, IBufferWriter<Byte> writer, Int32 bits, BmpEncodeOptions options)
    {
        var width = frame.Width;
        var height = frame.Height;
        var bytesPerPixel = bits / 8;
        var rowSize = (width * bytesPerPixel + 3) & ~3;
        var pixelDataSize = rowSize * height;
        var header = BuildHeader(width, height, bits, 0, pixelDataSize, 0, 0, options.Os2Header, false);
        writer.WriteBytes(header);

        var format = bits == 32 ? PixelFormat.Rgba32 : PixelFormat.Rgb24;
        var image = frame.Format == format ? frame : ImageProcessor.Convert(frame, format);
        for (var y = height - 1; y >= 0; y--)
        {
            var span = writer.GetSpan(rowSize);
            span.Slice(0, rowSize).Clear();
            var source = image.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var src = x * bytesPerPixel;
                var dst = x * bytesPerPixel;
                span[dst] = source[src + 2];
                span[dst + 1] = source[src + 1];
                span[dst + 2] = source[src];
                if (bits == 32) span[dst + 3] = source[src + 3];
            }
            writer.Advance(rowSize);
        }
    }

    private static void Encode16(ImageFrame frame, IBufferWriter<Byte> writer, BmpEncodeOptions options)
    {
        var width = frame.Width;
        var height = frame.Height;
        var rowSize = (width * 2 + 3) & ~3;
        var compression = options.Compression == BmpCompression.Bitfields ? 3 : 0;
        var header = BuildHeader(width, height, 16, compression, rowSize * height, 0, 0, false, compression == 3);
        writer.WriteBytes(header);

        var rgb = frame.Format == PixelFormat.Rgb24 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgb24);
        for (var y = height - 1; y >= 0; y--)
        {
            var span = writer.GetSpan(rowSize);
            span.Slice(0, rowSize).Clear();
            var source = rgb.GetRowSpan(y);
            for (var x = 0; x < width; x++)
            {
                var offset = x * 3;
                var value = compression == 3
                    ? ((source[offset] >> 3) << 11) | ((source[offset + 1] >> 2) << 5) | (source[offset + 2] >> 3)
                    : ((source[offset] >> 3) << 10) | ((source[offset + 1] >> 3) << 5) | (source[offset + 2] >> 3);
                span[x * 2] = (Byte)value;
                span[x * 2 + 1] = (Byte)(value >> 8);
            }
            writer.Advance(rowSize);
        }
    }

    private static void EncodeIndexed(ImageFrame frame, IBufferWriter<Byte> writer, Int32 bits, BmpEncodeOptions options)
    {
        var width = frame.Width;
        var height = frame.Height;
        var colors = 1 << bits;
        var rgb = frame.Format == PixelFormat.Rgb24 ? frame : ImageProcessor.Convert(frame, PixelFormat.Rgb24);
        var palette = ImagePalette.FromImage(rgb, colors);
        var paletteColors = palette.Colors.Span;
        var rows = new Byte[height][];
        for (var y = 0; y < height; y++)
        {
            var source = rgb.GetRowSpan(y);
            var indices = new Byte[width];
            for (var x = 0; x < width; x++) indices[x] = (Byte)palette.FindNearestIndex(source[x * 3], source[x * 3 + 1], source[x * 3 + 2]);
            rows[y] = indices;
        }

        var paletteEntrySize = options.Os2Header ? 3 : 4;
        var paletteBytes = colors * paletteEntrySize;
        Byte[] pixels;
        Int32 compression;
        if (options.Compression == BmpCompression.Rle8)
        {
            pixels = EncodeRle8(rows, width, height);
            compression = 1;
        }
        else if (options.Compression == BmpCompression.Rle4)
        {
            pixels = EncodeRle4(rows, width, height);
            compression = 2;
        }
        else
        {
            pixels = EncodePacked(rows, width, height, bits);
            compression = 0;
        }

        var header = BuildHeader(width, height, bits, compression, pixels.Length, paletteBytes, colors, options.Os2Header, false);
        writer.WriteBytes(header);

        Span<Byte> entry = stackalloc Byte[4];
        for (var i = 0; i < colors; i++)
        {
            entry.Clear();
            var offset = i * 3;
            if (offset + 2 < paletteColors.Length)
            {
                entry[0] = paletteColors[offset + 2];
                entry[1] = paletteColors[offset + 1];
                entry[2] = paletteColors[offset];
            }
            writer.WriteBytes(entry[..paletteEntrySize]);
        }

        writer.WriteBytes(pixels);
    }

    private static Byte[] EncodePacked(Byte[][] rows, Int32 width, Int32 height, Int32 bits)
    {
        var rowSize = ((width * bits + 31) / 32) * 4;
        var data = new Byte[rowSize * height];
        var pixelsPerByte = 8 / bits;
        for (var y = 0; y < height; y++)
        {
            var row = rows[y];
            var target = y * rowSize;
            for (var x = 0; x < width; x++)
            {
                var shift = 8 - bits - (x % pixelsPerByte) * bits;
                data[target + x / pixelsPerByte] |= (Byte)((row[x] & ((1 << bits) - 1)) << shift);
            }
        }

        return data;
    }

    private static Byte[] EncodeRle8(Byte[][] rows, Int32 width, Int32 height)
    {
        using var output = new CodecBufferWriter(width * height);
        for (var y = height - 1; y >= 0; y--)
        {
            var row = rows[y];
            var x = 0;
            while (x < width)
            {
                var count = Math.Min(255, width - x);
                output.WriteBytes([0, (Byte)count]);
                output.WriteBytes(row.AsSpan(x, count));
                if ((count & 1) != 0) output.WriteBytes([0]);
                x += count;
            }
            output.WriteBytes([0, 0]);
        }
        output.WriteBytes([0, 1]);

        return output.ToArray();
    }

    private static Byte[] EncodeRle4(Byte[][] rows, Int32 width, Int32 height)
    {
        using var output = new CodecBufferWriter(width * height);
        for (var y = height - 1; y >= 0; y--)
        {
            var row = rows[y];
            var x = 0;
            while (x < width)
            {
                var count = Math.Min(255, width - x);
                output.WriteBytes([0, (Byte)count]);
                var bytes = (count + 1) / 2;
                for (var i = 0; i < bytes; i++)
                {
                    var high = row[x + i * 2] & 0x0F;
                    var low = x + i * 2 + 1 < width ? row[x + i * 2 + 1] & 0x0F : 0;
                    output.WriteBytes([(Byte)(high << 4 | low)]);
                }
                if ((bytes & 1) != 0) output.WriteBytes([0]);
                x += count;
            }
            output.WriteBytes([0, 0]);
        }
        output.WriteBytes([0, 1]);

        return output.ToArray();
    }

    private static Byte[] BuildHeader(Int32 width, Int32 height, Int32 bits, Int32 compression, Int32 imageSize, Int32 paletteBytes, Int32 paletteCount, Boolean os2, Boolean bitfields)
    {
        var maskBytes = bitfields ? 12 : 0;
        var headerSize = os2 ? 14 + 12 : 14 + 40 + maskBytes;
        var pixelOffset = headerSize + paletteBytes;
        var fileSize = pixelOffset + imageSize;
        var header = new Byte[headerSize];

        header[0] = (Byte)'B';
        header[1] = (Byte)'M';
        WriteLE32(header, 2, fileSize);
        WriteLE32(header, 10, pixelOffset);

        if (os2)
        {
            WriteLE32(header, 14, 12);
            WriteLE16(header, 18, width);
            WriteLE16(header, 20, height);
            WriteLE16(header, 22, 1);
            WriteLE16(header, 24, bits);
        }
        else
        {
            WriteLE32(header, 14, 40);
            WriteLE32(header, 18, width);
            WriteLE32(header, 22, height);
            WriteLE16(header, 26, 1);
            WriteLE16(header, 28, bits);
            WriteLE32(header, 30, compression);
            WriteLE32(header, 34, imageSize);
            if (paletteCount > 0) WriteLE32(header, 46, paletteCount);

            if (bitfields)
            {
                WriteLE32(header, 54, 0xF800);
                WriteLE32(header, 58, 0x07E0);
                WriteLE32(header, 62, 0x001F);
            }
        }

        return header;
    }

    private static void WriteLE16(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)value;
        buffer[offset + 1] = (Byte)(value >> 8);
    }

    private static void WriteLE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)value;
        buffer[offset + 1] = (Byte)(value >> 8);
        buffer[offset + 2] = (Byte)(value >> 16);
        buffer[offset + 3] = (Byte)(value >> 24);
    }

    private static void WriteLE32(Byte[] buffer, Int32 offset, Int32 value) => WriteLE32(buffer.AsSpan(), offset, value);
}

