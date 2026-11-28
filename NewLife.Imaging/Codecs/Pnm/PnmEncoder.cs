using System.Buffers;
using System.Text;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Pnm;

/// <summary>Netpbm 编码器</summary>
/// <remarks>灰度输出 P5，彩色输出 P6，最大值为 255。</remarks>
internal static class PnmEncoder
{
    /// <summary>编码图像帧为 Netpbm 数据</summary>
    public static Byte[] Encode(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(EstimateCapacity(frame));
        Encode(frame, writer);

        return writer.ToArray();
    }

    /// <summary>编码图像帧写入目标缓冲</summary>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var width = frame.Width;
        var height = frame.Height;

        if (frame.Format == PixelFormat.Gray8)
        {
            WriteHeader(writer, "P5", width, height);
            for (var y = 0; y < height; y++) writer.WriteBytes(frame.GetRowSpan(y));

            return;
        }

        WriteHeader(writer, "P6", width, height);

        var rowBytes = width * 3;
        var format = frame.Format;
        for (var y = 0; y < height; y++)
        {
            var span = writer.GetSpan(rowBytes);
            var source = frame.GetRowSpan(y);
            if (format == PixelFormat.Rgb24)
                source.CopyTo(span);
            else if (format == PixelFormat.Rgba32)
                ImageProcessor.NarrowToThreeChannels(source, span, false);
            else if (format == PixelFormat.Bgra32)
                ImageProcessor.NarrowToThreeChannels(source, span, true);
            else
                ImageFrameRgb.ReadRow(frame, y, span);

            writer.Advance(rowBytes);
        }
    }

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var bytesPerPixel = frame.Format == PixelFormat.Gray8 ? 1 : 3;
        var length = (Int64)frame.Width * frame.Height * bytesPerPixel + 32;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }

    private static void WriteHeader(IBufferWriter<Byte> writer, String magic, Int32 width, Int32 height) =>
        writer.WriteBytes(Encoding.ASCII.GetBytes($"{magic}\n{width} {height}\n255\n"));
}
