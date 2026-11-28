using System.Buffers;

namespace NewLife.Imaging.Codecs.Qoi;

/// <summary>QOI 编码器</summary>
/// <remarks>按 QOI 规范输出 RUN、INDEX、DIFF、LUMA、RGB 与 RGBA 全部操作，逐像素选择最短编码。</remarks>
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
            Span<QoiPixel> index = stackalloc QoiPixel[64];
            var previous = new QoiPixel(0, 0, 0, 255);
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
                    var px = new QoiPixel(row[i], row[i + 1], row[i + 2], row[i + 3]);

                    if (px.Equals(previous))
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

                    var slot = px.Hash;
                    if (index[slot].Equals(px))
                    {
                        span[offset++] = (Byte)slot;
                    }
                    else
                    {
                        index[slot] = px;

                        var dr = px.R - previous.R;
                        var dg = px.G - previous.G;
                        var db = px.B - previous.B;
                        if (px.A == previous.A)
                        {
                            if (dr is >= -2 and <= 1 && dg is >= -2 and <= 1 && db is >= -2 and <= 1)
                            {
                                span[offset++] = (Byte)(0x40 | (dr + 2) << 4 | (dg + 2) << 2 | (db + 2));
                            }
                            else if (dg is >= -32 and <= 31 && dr - dg is >= -8 and <= 7 && db - dg is >= -8 and <= 7)
                            {
                                span[offset++] = (Byte)(0x80 | (dg + 32));
                                span[offset++] = (Byte)((dr - dg + 8) << 4 | (db - dg + 8));
                            }
                            else
                            {
                                span[offset++] = 0xFE;
                                span[offset++] = px.R;
                                span[offset++] = px.G;
                                span[offset++] = px.B;
                            }
                        }
                        else
                        {
                            span[offset++] = 0xFF;
                            span[offset++] = px.R;
                            span[offset++] = px.G;
                            span[offset++] = px.B;
                            span[offset++] = px.A;
                        }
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

    /// <summary>QOI 像素，含索引槽位哈希</summary>
    private readonly struct QoiPixel
    {
        public readonly Byte R;
        public readonly Byte G;
        public readonly Byte B;
        public readonly Byte A;

        public QoiPixel(Byte r, Byte g, Byte b, Byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        /// <summary>QOI 颜色索引槽位，hash = (3r + 5g + 7b + 11a) % 64</summary>
        public Int32 Hash => (R * 3 + G * 5 + B * 7 + A * 11) & 63;

        /// <summary>按 QOI 规则比较颜色</summary>
        public Boolean Equals(QoiPixel other) => R == other.R && G == other.G && B == other.B && A == other.A;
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

