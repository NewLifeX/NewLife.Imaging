using System.Buffers;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Bmp;

/// <summary>BMP 编码器</summary>
/// <remarks>输出 24 位或 32 位未压缩 BMP（BI_RGB），像素行按 4 字节对齐且自底向上存放。</remarks>
internal static class BmpEncoder
{
    /// <summary>将图像帧编码为 BMP 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP，否则输出 24 位</param>
    /// <returns>BMP 文件字节数组</returns>
    public static Byte[] Encode(ImageFrame frame, Boolean keepAlpha)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        var bytesPerPixel = keepAlpha ? 4 : 3;
        var rowSize = (frame.Width * bytesPerPixel + 3) & ~3;
        using var writer = new CodecBufferWriter(54 + rowSize * frame.Height);
        Encode(frame, writer, keepAlpha);

        return writer.ToArray();
    }

    /// <summary>将图像帧编码写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="keepAlpha">为 true 时输出 32 位带 Alpha 的 BMP，否则输出 24 位</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, Boolean keepAlpha)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        const Int32 headerSize = 54;

        var width = frame.Width;
        var height = frame.Height;
        var bytesPerPixel = keepAlpha ? 4 : 3;
        var rowSize = (width * bytesPerPixel + 3) & ~3; // 4 字节对齐
        var pixelDataSize = rowSize * height;
        var fileSize = headerSize + pixelDataSize;

        // 文件头与 DIB 头
        var header = writer.GetSpan(headerSize);
        header[..headerSize].Clear();
        header[0] = (Byte)'B';
        header[1] = (Byte)'M';
        WriteLE32(header, 2, fileSize);
        WriteLE32(header, 10, headerSize);
        WriteLE32(header, 14, 40); // 头大小
        WriteLE32(header, 18, width);
        WriteLE32(header, 22, height);
        WriteLE16(header, 26, 1);                        // 平面数
        WriteLE16(header, 28, bytesPerPixel * 8);        // 每像素位数
        WriteLE32(header, 34, pixelDataSize);
        writer.Advance(headerSize);

        // 像素数据：BGRA 或 BGR 顺序，自底向上
        var pool = ArrayPool<Byte>.Shared;
        var row = pool.Rent(width * 4);
        try
        {
            for (var y = height - 1; y >= 0; y--)
            {
                var span = writer.GetSpan(rowSize);
                if (!keepAlpha && frame.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32)
                {
                    // 四通道帧直接压成 BGR，省掉整行 RGBA 复制与逐像素拆分
                    ImageProcessor.NarrowToThreeChannels(frame.GetRowSpan(y), span, frame.Format == PixelFormat.Rgba32);
                    span.Slice(width * 3, rowSize - width * 3).Clear();
                    writer.Advance(rowSize);
                    continue;
                }

                ImageFrameRgb.ReadRowRgba(frame, y, row);

                span[..rowSize].Clear();
                for (var x = 0; x < width; x++)
                {
                    var src = x * 4;
                    var dst = x * bytesPerPixel;
                    span[dst] = row[src + 2];
                    span[dst + 1] = row[src + 1];
                    span[dst + 2] = row[src];
                    if (keepAlpha) span[dst + 3] = row[src + 3];
                }
                writer.Advance(rowSize);
            }
        }
        finally
        {
            pool.Return(row);
        }
    }

    private static void WriteLE16(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value & 0xFF);
        buffer[offset + 1] = (Byte)((value >> 8) & 0xFF);
    }

    private static void WriteLE32(Span<Byte> buffer, Int32 offset, Int32 value)
    {
        buffer[offset] = (Byte)(value & 0xFF);
        buffer[offset + 1] = (Byte)((value >> 8) & 0xFF);
        buffer[offset + 2] = (Byte)((value >> 16) & 0xFF);
        buffer[offset + 3] = (Byte)((value >> 24) & 0xFF);
    }
}
