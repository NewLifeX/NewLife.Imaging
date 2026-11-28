using System.Buffers;

namespace NewLife.Imaging.Codecs.Qoi;

/// <summary>QOI 编码器</summary>
/// <remarks>输出 RGB 或 RGBA 的 QOI 流，使用 RGB/RGBA 与 RUN 操作。</remarks>
internal static class QoiEncoder
{
    /// <summary>编码图像帧为 QOI 数据</summary>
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
        var hasAlpha = frame.Format is PixelFormat.Rgba32 or PixelFormat.Bgra32 && HasAlpha(frame);
        var channels = hasAlpha ? 4 : 3;

        var header = writer.GetSpan(14);
        header[0] = (Byte)'q';
        header[1] = (Byte)'o';
        header[2] = (Byte)'i';
        header[3] = (Byte)'f';
        header[4] = (Byte)(width >> 24);
        header[5] = (Byte)(width >> 16);
        header[6] = (Byte)(width >> 8);
        header[7] = (Byte)width;
        header[8] = (Byte)(height >> 24);
        header[9] = (Byte)(height >> 16);
        header[10] = (Byte)(height >> 8);
        header[11] = (Byte)height;
        header[12] = (Byte)channels;
        header[13] = 0;
        writer.Advance(14);

        var pool = ArrayPool<Byte>.Shared;
        var row = pool.Rent(width * 4);
        try
        {
            var previous = ((Byte)0, (Byte)0, (Byte)0, (Byte)255);
            var run = 0;
            var count = width * height;
            var pixelIndex = 0;

            for (var y = 0; y < height; y++)
            {
                ImageFrameRgb.ReadRowRgba(frame, y, row);

                var span = writer.GetSpan(width * 5 + 1);
                var offset = 0;
                for (var x = 0; x < width; x++)
                {
                    var i = x * 4;
                    var px = (row[i], row[i + 1], row[i + 2], row[i + 3]);

                    if (px == previous)
                    {
                        run++;
                        if (run == 62 || pixelIndex == count - 1)
                        {
                            span[offset++] = (Byte)(0xC0 | (run - 1));
                            run = 0;
                        }

                        pixelIndex++;
                        continue;
                    }

                    if (run > 0)
                    {
                        span[offset++] = (Byte)(0xC0 | (run - 1));
                        run = 0;
                    }

                    if (px.Item4 == previous.Item4)
                    {
                        span[offset++] = 0xFE;
                        span[offset++] = px.Item1;
                        span[offset++] = px.Item2;
                        span[offset++] = px.Item3;
                    }
                    else
                    {
                        span[offset++] = 0xFF;
                        span[offset++] = px.Item1;
                        span[offset++] = px.Item2;
                        span[offset++] = px.Item3;
                        span[offset++] = px.Item4;
                    }

                    previous = px;
                    pixelIndex++;
                }

                writer.Advance(offset);
            }
        }
        finally
        {
            pool.Return(row);
        }
    }

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var length = (Int64)frame.Width * frame.Height * 4 + 14;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }

    private static Boolean HasAlpha(ImageFrame frame)
    {
        for (var y = 0; y < frame.Height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var i = 3; i < row.Length; i += 4)
            {
                if (row[i] != 255) return true;
            }
        }

        return false;
    }
}

