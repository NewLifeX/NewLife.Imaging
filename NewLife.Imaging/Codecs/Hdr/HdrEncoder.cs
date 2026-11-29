using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Hdr;

/// <summary>Radiance HDR（RGBE）编码器</summary>
/// <remarks>输出 `#?RADIANCE` 头、`FORMAT=32-bit_rle_rgbe` 与 `-Y height +X width`；宽 8~32767 时使用新式逐通道 RLE。</remarks>
internal static class HdrEncoder
{
    /// <summary>把图像帧编码为 HDR 并写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="rle">是否使用新式 RLE（宽度不在 8~32767 时自动退化为平坦写入）</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, Boolean rle)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var source = frame.Format == PixelFormat.RgbaFloat32 ? frame : ImageProcessor.Convert(frame, PixelFormat.RgbaFloat32);
        var width = source.Width;
        var height = source.Height;

        var header = Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {height} +X {width}\n");
        writer.WriteBytes(header);

        var rgbe = new Byte[width * height * 4];
        ToRgbe(source, rgbe);

        if (rle && width is >= 8 and <= 32767)
        {
            var scan = new Byte[width * 4];
            for (var y = 0; y < height; y++)
            {
                var span = writer.GetSpan(4);
                span[0] = 2;
                span[1] = 2;
                span[2] = (Byte)(width >> 8);
                span[3] = (Byte)width;
                writer.Advance(4);

                // 逐通道提取后做游程编码
                for (var channel = 0; channel < 4; channel++)
                {
                    for (var x = 0; x < width; x++) scan[x] = rgbe[(y * width + x) * 4 + channel];
                    WriteChannel(writer, scan.AsSpan(0, width));
                }
            }

            return;
        }

        writer.WriteBytes(rgbe);
    }

    /// <summary>把浮点像素转换为 RGBE 字节</summary>
    private static void ToRgbe(ImageFrame frame, Byte[] rgbe)
    {
        var pixels = frame.GetPixelSpan();
        var count = frame.Width * frame.Height;
        for (var i = 0; i < count; i++)
        {
            var r = MemoryMarshal.Read<Single>(pixels.Slice(i * 16));
            var g = MemoryMarshal.Read<Single>(pixels.Slice(i * 16 + 4));
            var b = MemoryMarshal.Read<Single>(pixels.Slice(i * 16 + 8));
            if (r < 0) r = 0;
            if (g < 0) g = 0;
            if (b < 0) b = 0;

            var max = Math.Max(r, Math.Max(g, b));
            if (max < 1e-32f)
            {
                rgbe[i * 4] = 0;
                rgbe[i * 4 + 1] = 0;
                rgbe[i * 4 + 2] = 0;
                rgbe[i * 4 + 3] = 0;
                continue;
            }

            var exponent = (Int32)Math.Floor(Math.Log(max, 2)) + 1;
            var scale = (Single)Math.Pow(2, 8 - exponent);
            rgbe[i * 4] = Clamp(r * scale);
            rgbe[i * 4 + 1] = Clamp(g * scale);
            rgbe[i * 4 + 2] = Clamp(b * scale);
            rgbe[i * 4 + 3] = (Byte)(exponent + 128);
        }
    }

    private static Byte Clamp(Single value) => value >= 255 ? (Byte)255 : (Byte)value;

    private static void WriteChannel(IBufferWriter<Byte> writer, ReadOnlySpan<Byte> channel)
    {
        var x = 0;
        while (x < channel.Length)
        {
            var run = 1;
            while (x + run < channel.Length && run < 127 && channel[x + run] == channel[x]) run++;

            if (run >= 4)
            {
                var span = writer.GetSpan(2);
                span[0] = (Byte)(128 + run);
                span[1] = channel[x];
                writer.Advance(2);
                x += run;
                continue;
            }

            var start = x;
            x++;
            while (x < channel.Length && x - start < 128)
            {
                var next = 1;
                while (x + next < channel.Length && next < 4 && channel[x + next] == channel[x]) next++;
                if (next >= 4) break;

                x++;
            }

            var length = x - start;
            var buffer = writer.GetSpan(1 + length);
            buffer[0] = (Byte)length;
            channel.Slice(start, length).CopyTo(buffer.Slice(1));
            writer.Advance(1 + length);
        }
    }
}

