using System.Buffers;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Tga;

/// <summary>TGA 编码器</summary>
/// <remarks>输出未压缩或 RLE 编码的 8 位灰度、24 位与 32 位真彩色 TGA，默认顶左原点。</remarks>
internal static class TgaEncoder
{
    /// <summary>把图像帧编码为 TGA 并写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, TgaEncodeOptions options = null)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var rle = options?.Rle ?? true;
        var top = options?.TopOrigin ?? true;

        var gray = frame.Format == PixelFormat.Gray8;
        var alpha = !gray && HasAlpha(frame);
        var format = gray ? PixelFormat.Gray8 : alpha ? PixelFormat.Rgba32 : PixelFormat.Rgb24;
        var image = frame.Format == format ? frame : ImageProcessor.Convert(frame, format);
        var bytesPerPixel = format.GetBytesPerPixel();
        var width = image.Width;
        var height = image.Height;

        var header = writer.GetSpan(18);
        header[0] = 0;
        header[1] = 0;
        header[2] = (Byte)(gray ? (rle ? 11 : 3) : (rle ? 10 : 2));
        for (var i = 3; i < 12; i++) header[i] = 0;
        header[12] = (Byte)width;
        header[13] = (Byte)(width >> 8);
        header[14] = (Byte)height;
        header[15] = (Byte)(height >> 8);
        header[16] = (Byte)(bytesPerPixel * 8);
        header[17] = (Byte)((top ? 0x20 : 0) | (bytesPerPixel == 4 ? 8 : 0));
        writer.Advance(18);

        // 统一成 TGA 的 B,G,R[,A] 字节序，并决定行序
        var rowBytes = width * bytesPerPixel;
        var data = new Byte[rowBytes * height];
        var pixels = image.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            var source = pixels.Slice((top ? y : height - 1 - y) * image.Stride, rowBytes);
            var target = data.AsSpan(y * rowBytes, rowBytes);
            for (var x = 0; x < width; x++)
            {
                var s = x * bytesPerPixel;
                if (bytesPerPixel == 1)
                {
                    target[x] = source[x];
                    continue;
                }

                target[s] = source[s + 2];
                target[s + 1] = source[s + 1];
                target[s + 2] = source[s];
                if (bytesPerPixel == 4) target[s + 3] = source[s + 3];
            }
        }

        if (rle)
            WriteRle(writer, data, width * height, bytesPerPixel);
        else
            WriteRaw(writer, data);
    }

    private static void WriteRaw(IBufferWriter<Byte> writer, Byte[] data)
    {
        var span = writer.GetSpan(data.Length);
        data.AsSpan().CopyTo(span);
        writer.Advance(data.Length);
    }

    private static void WriteRle(IBufferWriter<Byte> writer, Byte[] data, Int32 total, Int32 bytesPerPixel)
    {
        var index = 0;
        while (index < total)
        {
            var run = 1;
            while (index + run < total && run < 128 && Equal(data, index + run, index, bytesPerPixel)) run++;

            if (run >= 2)
            {
                var span = writer.GetSpan(1 + bytesPerPixel);
                span[0] = (Byte)(0x80 | (run - 1));
                data.AsSpan(index * bytesPerPixel, bytesPerPixel).CopyTo(span.Slice(1));
                writer.Advance(1 + bytesPerPixel);
                index += run;
                continue;
            }

            // 原始包：一直收到即将出现长度大于 1 的重复串为止
            var start = index;
            var count = 1;
            index++;
            while (index < total && count < 128)
            {
                if (index + 1 < total && Equal(data, index, index + 1, bytesPerPixel)) break;

                count++;
                index++;
            }

            var buffer = writer.GetSpan(1 + count * bytesPerPixel);
            buffer[0] = (Byte)(count - 1);
            data.AsSpan(start * bytesPerPixel, count * bytesPerPixel).CopyTo(buffer.Slice(1));
            writer.Advance(1 + count * bytesPerPixel);
        }
    }

    private static Boolean Equal(Byte[] data, Int32 left, Int32 right, Int32 bytesPerPixel)
    {
        var a = left * bytesPerPixel;
        var b = right * bytesPerPixel;
        for (var i = 0; i < bytesPerPixel; i++)
        {
            if (data[a + i] != data[b + i]) return false;
        }

        return true;
    }

    private static Boolean HasAlpha(ImageFrame frame)
    {
        if (frame.Format is not (PixelFormat.Rgba32 or PixelFormat.Bgra32)) return false;

        var pixels = frame.GetPixelSpan();
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 255) return true;
        }

        return false;
    }
}
