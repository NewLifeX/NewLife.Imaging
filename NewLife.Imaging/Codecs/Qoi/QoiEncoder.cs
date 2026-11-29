using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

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
            Span<UInt32> index = stackalloc UInt32[64];
            ref var slots = ref MemoryMarshal.GetReference(index);
            var previous = 255u << 24;   // R=G=B=0, A=255
            var run = 0;

            for (var y = 0; y < height; y++)
            {
                ReadOnlySpan<Byte> source;
                if (frame.Format == PixelFormat.Rgba32)
                {
                    source = frame.GetRowSpan(y);
                }
                else
                {
                    ImageFrameRgb.ReadRowRgba(frame, y, row);
                    source = new ReadOnlySpan<Byte>(row, 0, width * 4);
                }

                var pixels = MemoryMarshal.Cast<Byte, UInt32>(source.Slice(0, width * 4));

                var span = writer.GetSpan(width * 5 + 1);
                ref var destination = ref MemoryMarshal.GetReference(span);
                ref var pixelRef = ref MemoryMarshal.GetReference(pixels);
                var offset = 0;
                for (var x = 0; x < width; x++)
                {
                    var px = Unsafe.Add(ref pixelRef, x);

                    if (px == previous)
                    {
                        // RUN 长度上限 62，满即冲刷；末尾未满的 RUN 在整幅结束后补写，省掉逐像素的末位判断
                        if (++run == 62)
                        {
                            Unsafe.Add(ref destination, offset++) = (Byte)(0xC0 | 61);
                            run = 0;
                        }

                        continue;
                    }

                    if (run > 0)
                    {
                        Unsafe.Add(ref destination, offset++) = (Byte)(0xC0 | (run - 1));
                        run = 0;
                    }

                    var slot = (Int32)(((px & 0xFF) * 3 + ((px >> 8) & 0xFF) * 5 + ((px >> 16) & 0xFF) * 7 + (px >> 24) * 11) & 63);
                    if (Unsafe.Add(ref slots, slot) == px)
                    {
                        Unsafe.Add(ref destination, offset++) = (Byte)slot;
                    }
                    else
                    {
                        Unsafe.Add(ref slots, slot) = px;

                        var dr = (Int32)(px & 0xFF) - (Int32)(previous & 0xFF);
                        var dg = (Int32)((px >> 8) & 0xFF) - (Int32)((previous >> 8) & 0xFF);
                        var db = (Int32)((px >> 16) & 0xFF) - (Int32)((previous >> 16) & 0xFF);
                        if ((px ^ previous) >> 24 == 0)
                        {
                            // 三个差值同时落在 -2~1，用一次位或判定代替三次范围比较
                            if ((((dr + 2) | (dg + 2) | (db + 2)) & ~3) == 0)
                            {
                                Unsafe.Add(ref destination, offset++) = (Byte)(0x40 | (dr + 2) << 4 | (dg + 2) << 2 | (db + 2));
                            }
                            else if ((((dg + 32) & ~63) | ((dr - dg + 8) & ~15) | ((db - dg + 8) & ~15)) == 0)
                            {
                                Unsafe.Add(ref destination, offset++) = (Byte)(0x80 | (dg + 32));
                                Unsafe.Add(ref destination, offset++) = (Byte)((dr - dg + 8) << 4 | (db - dg + 8));
                            }
                            else
                            {
                                Unsafe.Add(ref destination, offset++) = 0xFE;
                                Unsafe.Add(ref destination, offset++) = (Byte)px;
                                Unsafe.Add(ref destination, offset++) = (Byte)(px >> 8);
                                Unsafe.Add(ref destination, offset++) = (Byte)(px >> 16);
                            }
                        }
                        else
                        {
                            Unsafe.Add(ref destination, offset++) = 0xFF;
                            Unsafe.Add(ref destination, offset++) = (Byte)px;
                            Unsafe.Add(ref destination, offset++) = (Byte)(px >> 8);
                            Unsafe.Add(ref destination, offset++) = (Byte)(px >> 16);
                            Unsafe.Add(ref destination, offset++) = (Byte)(px >> 24);
                        }
                    }

                    previous = px;
                }

                writer.Advance(offset);
            }

            if (run > 0)
            {
                var tail = writer.GetSpan(1);
                tail[0] = (Byte)(0xC0 | (run - 1));
                writer.Advance(1);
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
        if (frame.Format is not (PixelFormat.Rgba32 or PixelFormat.Bgra32)) return false;

        const UInt32 Alpha = 0xFF000000u;
        for (var y = 0; y < frame.Height; y++)
        {
            var pixels = MemoryMarshal.Cast<Byte, UInt32>(frame.GetRowSpan(y));
            var i = 0;
#if NET8_0_OR_GREATER
            if (Avx2.IsSupported)
            {
                ref var start = ref MemoryMarshal.GetReference(pixels);
                var mask = Vector256.Create(Alpha);
                for (; i + Vector256<UInt32>.Count <= pixels.Length; i += Vector256<UInt32>.Count)
                {
                    var value = Vector256.LoadUnsafe(ref start, (nuint)i);
                    if (Avx2.MoveMask(Avx2.CompareEqual(Avx2.And(value, mask), mask).AsByte()) != -1) return true;
                }
            }
#endif
            for (; i < pixels.Length; i++)
            {
                if ((pixels[i] & Alpha) != Alpha) return true;
            }
        }

        return false;
    }
}

