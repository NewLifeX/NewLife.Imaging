using System.Buffers;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Tga;

/// <summary>TGA 编码器</summary>
/// <remarks>输出未压缩或 RLE 编码的 8 位灰度、16 位（A1R5G5B5）、24 位与 32 位真彩色 TGA，默认顶左原点。</remarks>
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
        var bits = options?.BitsPerPixel ?? 0;
        if (bits == 0)
        {
            var gray = frame.Format == PixelFormat.Gray8;
            var alpha = !gray && HasAlpha(frame);
            bits = gray ? 8 : alpha ? 32 : 24;
        }
        if (bits is not (8 or 16 or 24 or 32)) throw new ArgumentOutOfRangeException(nameof(options), bits, "TGA bits per pixel must be 8, 16, 24 or 32.");

        var bytesPerPixel = bits / 8;
        var format = bits switch
        {
            8 => PixelFormat.Gray8,
            16 => PixelFormat.Rgba32,
            24 => PixelFormat.Rgb24,
            _ => PixelFormat.Rgba32,
        };
        var image = frame.Format == format ? frame : ImageProcessor.Convert(frame, format);
        var width = image.Width;
        var height = image.Height;

        var header = writer.GetSpan(18);
        header[0] = 0;
        header[1] = 0;
        header[2] = (Byte)(bits == 8 ? (rle ? 11 : 3) : (rle ? 10 : 2));
        for (var i = 3; i < 12; i++) header[i] = 0;
        header[12] = (Byte)width;
        header[13] = (Byte)(width >> 8);
        header[14] = (Byte)height;
        header[15] = (Byte)(height >> 8);
        header[16] = (Byte)bits;
        header[17] = (Byte)((top ? 0x20 : 0) | (bits == 32 ? 8 : bits == 16 ? 1 : 0));
        writer.Advance(18);

        // 统一成 TGA 的 B,G,R[,A] 字节序，并决定行序
        var rowBytes = width * bytesPerPixel;
        var data = new Byte[rowBytes * height];
        var pixels = image.GetPixelSpan();
        var sourceBytes = bits == 8 ? width : bits == 24 ? width * 3 : width * 4;
        for (var y = 0; y < height; y++)
        {
            var source = pixels.Slice((top ? y : height - 1 - y) * image.Stride, sourceBytes);
            var target = data.AsSpan(y * rowBytes, rowBytes);
            for (var x = 0; x < width; x++)
            {
                if (bits == 8)
                {
                    target[x] = source[x];
                    continue;
                }

                if (bits == 24)
                {
                    var s24 = x * 3;
                    var d24 = x * 3;
                    target[d24] = source[s24 + 2];
                    target[d24 + 1] = source[s24 + 1];
                    target[d24 + 2] = source[s24];
                    continue;
                }

                var s = x * 4;
                if (bits == 16)
                {
                    var value = (source[s + 3] >= 128 ? 1 << 15 : 0)
                        | ((source[s] >> 3) << 10)
                        | ((source[s + 1] >> 3) << 5)
                        | (source[s + 2] >> 3);
                    target[x * 2] = (Byte)value;
                    target[x * 2 + 1] = (Byte)(value >> 8);
                    continue;
                }

                var d = x * 4;
                target[d] = source[s + 2];
                target[d + 1] = source[s + 1];
                target[d + 2] = source[s];
                target[d + 3] = source[s + 3];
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
