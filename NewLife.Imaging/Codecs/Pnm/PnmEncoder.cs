using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Codecs.Pnm;

/// <summary>Netpbm 编码器</summary>
/// <remarks>
/// 默认按帧格式输出 P5/P6，浮点帧输出 PFM；通过 <see cref="PnmEncodeOptions"/> 可输出
/// PBM（P1/P4）、ASCII PGM/PPM（P2/P3）、二进制 PGM/PPM（P5/P6）、PAM（P7）与 PFM（Pf/PF）。
/// </remarks>
internal static class PnmEncoder
{
    /// <summary>编码图像帧为 Netpbm 数据</summary>
    /// <param name="frame">图像帧</param>
    /// <returns>Netpbm 字节数组</returns>
    public static Byte[] Encode(ImageFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));

        using var writer = new CodecBufferWriter(EstimateCapacity(frame));
        Encode(frame, writer, null);

        return writer.ToArray();
    }

    /// <summary>编码图像帧写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer) => Encode(frame, writer, null);

    /// <summary>按选项编码图像帧写入目标缓冲</summary>
    /// <param name="frame">图像帧</param>
    /// <param name="writer">目标写入器</param>
    /// <param name="options">编码选项</param>
    public static void Encode(ImageFrame frame, IBufferWriter<Byte> writer, PnmEncodeOptions options)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (writer == null) throw new ArgumentNullException(nameof(writer));

        var format = ResolveFormat(frame, options);
        switch (format)
        {
            case PnmFormat.Pbm:
                EncodePbm(frame, writer, options?.Ascii == true);
                break;
            case PnmFormat.Pam:
                EncodePam(frame, writer, options);
                break;
            case PnmFormat.Pfm:
                EncodePfm(frame, writer);
                break;
            case PnmFormat.Ppm:
                EncodeRgb(frame, writer, options);
                break;
            default:
                EncodeGray(frame, writer, options);
                break;
        }
    }

    private static PnmFormat ResolveFormat(ImageFrame frame, PnmEncodeOptions options)
    {
        var format = options?.Format ?? PnmFormat.Auto;
        if (format != PnmFormat.Auto) return format;

        if (IsFloat(frame.Format)) return PnmFormat.Pfm;

        return IsGray(frame.Format) ? PnmFormat.Pgm : PnmFormat.Ppm;
    }

    private static void EncodePbm(ImageFrame frame, IBufferWriter<Byte> writer, Boolean ascii)
    {
        var width = frame.Width;
        var height = frame.Height;
        var gray = ImageProcessor.Convert(frame, PixelFormat.Gray8);

        writer.WriteBytes(Encoding.ASCII.GetBytes($"{(ascii ? "P1" : "P4")}\n{width} {height}\n"));

        if (ascii)
        {
            var builder = new StringBuilder(width * 2 + 1);
            for (var y = 0; y < height; y++)
            {
                var row = gray.GetRowSpan(y);
                builder.Clear();
                for (var x = 0; x < width; x++)
                {
                    if (x > 0) builder.Append(' ');
                    builder.Append(row[x] < 128 ? '1' : '0');
                }
                builder.Append('\n');
                writer.WriteBytes(Encoding.ASCII.GetBytes(builder.ToString()));
            }

            return;
        }

        var rowBytes = (width + 7) / 8;
        for (var y = 0; y < height; y++)
        {
            var row = gray.GetRowSpan(y);
            var destination = writer.GetSpan(rowBytes);
            destination.Slice(0, rowBytes).Clear();
            for (var x = 0; x < width; x++)
            {
                if (row[x] < 128) destination[x / 8] |= (Byte)(1 << (7 - x % 8));
            }
            writer.Advance(rowBytes);
        }
    }

    private static void EncodeGray(ImageFrame frame, IBufferWriter<Byte> writer, PnmEncodeOptions options)
    {
        var ascii = options?.Ascii == true;
        var maxValue = ResolveMaxValue(frame, options);
        var wide = maxValue > 255;
        var sourceMax = wide ? 65535 : 255;
        var gray = ImageProcessor.Convert(frame, wide ? PixelFormat.Gray16 : PixelFormat.Gray8);

        writer.WriteBytes(Encoding.ASCII.GetBytes($"{(ascii ? "P2" : "P5")}\n{frame.Width} {frame.Height}\n{maxValue}\n"));

        if (ascii)
        {
            var builder = new StringBuilder(frame.Width * 5 + 1);
            for (var y = 0; y < frame.Height; y++)
            {
                var row = gray.GetRowSpan(y);
                var samples = wide ? MemoryMarshal.Cast<Byte, UInt16>(row) : default;
                builder.Clear();
                for (var x = 0; x < frame.Width; x++)
                {
                    if (x > 0) builder.Append(' ');
                    builder.Append(ScaleSample(wide ? samples[x] : row[x], sourceMax, maxValue));
                }
                builder.Append('\n');
                writer.WriteBytes(Encoding.ASCII.GetBytes(builder.ToString()));
            }

            return;
        }

        for (var y = 0; y < frame.Height; y++)
        {
            var row = gray.GetRowSpan(y);
            if (!wide)
            {
                if (maxValue == 255)
                    writer.WriteBytes(row.Slice(0, frame.Width));
                else
                {
                    var destination = writer.GetSpan(frame.Width);
                    for (var x = 0; x < frame.Width; x++) destination[x] = (Byte)ScaleSample(row[x], 255, maxValue);
                    writer.Advance(frame.Width);
                }

                continue;
            }

            var samples = MemoryMarshal.Cast<Byte, UInt16>(row);
            var buffer = writer.GetSpan(frame.Width * 2);
            for (var x = 0; x < frame.Width; x++)
            {
                var value = (UInt16)ScaleSample(samples[x], 65535, maxValue);
                buffer[x * 2] = (Byte)(value >> 8);
                buffer[x * 2 + 1] = (Byte)value;
            }
            writer.Advance(frame.Width * 2);
        }
    }

    private static void EncodeRgb(ImageFrame frame, IBufferWriter<Byte> writer, PnmEncodeOptions options)
    {
        var ascii = options?.Ascii == true;
        var maxValue = ResolveMaxValue(frame, options);
        var wide = maxValue > 255;
        var sourceMax = wide ? 65535 : 255;
        var rgb = ImageProcessor.Convert(frame, wide ? PixelFormat.Rgb48 : PixelFormat.Rgb24);

        writer.WriteBytes(Encoding.ASCII.GetBytes($"{(ascii ? "P3" : "P6")}\n{frame.Width} {frame.Height}\n{maxValue}\n"));

        if (ascii)
        {
            var builder = new StringBuilder(frame.Width * 15 + 1);
            for (var y = 0; y < frame.Height; y++)
            {
                var row = rgb.GetRowSpan(y);
                var samples = wide ? MemoryMarshal.Cast<Byte, UInt16>(row) : default;
                builder.Clear();
                for (var x = 0; x < frame.Width; x++)
                {
                    if (x > 0) builder.Append(' ');
                    if (wide)
                    {
                        var offset = x * 3;
                        builder.Append(ScaleSample(samples[offset], sourceMax, maxValue)).Append(' ');
                        builder.Append(ScaleSample(samples[offset + 1], sourceMax, maxValue)).Append(' ');
                        builder.Append(ScaleSample(samples[offset + 2], sourceMax, maxValue));
                    }
                    else
                    {
                        var offset = x * 3;
                        builder.Append(ScaleSample(row[offset], 255, maxValue)).Append(' ');
                        builder.Append(ScaleSample(row[offset + 1], 255, maxValue)).Append(' ');
                        builder.Append(ScaleSample(row[offset + 2], 255, maxValue));
                    }
                }
                builder.Append('\n');
                writer.WriteBytes(Encoding.ASCII.GetBytes(builder.ToString()));
            }

            return;
        }

        for (var y = 0; y < frame.Height; y++)
        {
            var row = rgb.GetRowSpan(y);
            var rowSamples = frame.Width * 3;
            if (!wide)
            {
                if (maxValue == 255)
                {
                    writer.WriteBytes(row.Slice(0, rowSamples));
                    continue;
                }

                var destination = writer.GetSpan(rowSamples);
                for (var i = 0; i < rowSamples; i++) destination[i] = (Byte)ScaleSample(row[i], 255, maxValue);
                writer.Advance(rowSamples);
                continue;
            }

            var samples = MemoryMarshal.Cast<Byte, UInt16>(row);
            var buffer = writer.GetSpan(rowSamples * 2);
            for (var i = 0; i < rowSamples; i++)
            {
                var value = (UInt16)ScaleSample(samples[i], 65535, maxValue);
                buffer[i * 2] = (Byte)(value >> 8);
                buffer[i * 2 + 1] = (Byte)value;
            }
            writer.Advance(rowSamples * 2);
        }
    }

    private static void EncodePam(ImageFrame frame, IBufferWriter<Byte> writer, PnmEncodeOptions options)
    {
        var maxValue = ResolveMaxValue(frame, options);
        var wide = maxValue > 255;
        var sourceMax = wide ? 65535 : 255;
        var depth = HasAlpha(frame.Format) ? 4 : IsGray(frame.Format) ? 1 : 3;
        var target = depth switch
        {
            1 => wide ? PixelFormat.Gray16 : PixelFormat.Gray8,
            3 => wide ? PixelFormat.Rgb48 : PixelFormat.Rgb24,
            _ => wide ? PixelFormat.Rgba64 : PixelFormat.Rgba32,
        };
        var converted = ImageProcessor.Convert(frame, target);
        var tupleType = depth switch
        {
            1 => "GRAYSCALE",
            3 => "RGB",
            _ => "RGB_ALPHA",
        };

        writer.WriteBytes(Encoding.ASCII.GetBytes(
            $"P7\nWIDTH {frame.Width}\nHEIGHT {frame.Height}\nDEPTH {depth}\nMAXVAL {maxValue}\nTUPLTYPE {tupleType}\nENDHDR\n"));

        for (var y = 0; y < frame.Height; y++)
        {
            var row = converted.GetRowSpan(y);
            var samples = wide ? MemoryMarshal.Cast<Byte, UInt16>(row) : default;
            var count = frame.Width * depth;
            if (!wide)
            {
                if (maxValue == 255)
                {
                    writer.WriteBytes(row.Slice(0, count));
                    continue;
                }

                var destination = writer.GetSpan(count);
                for (var i = 0; i < count; i++) destination[i] = (Byte)ScaleSample(row[i], 255, maxValue);
                writer.Advance(count);
                continue;
            }

            var buffer = writer.GetSpan(count * 2);
            for (var i = 0; i < count; i++)
            {
                var value = (UInt16)ScaleSample(samples[i], 65535, maxValue);
                buffer[i * 2] = (Byte)(value >> 8);
                buffer[i * 2 + 1] = (Byte)value;
            }
            writer.Advance(count * 2);
        }
    }

    private static void EncodePfm(ImageFrame frame, IBufferWriter<Byte> writer)
    {
        var gray = IsGray(frame.Format);
        var target = gray ? PixelFormat.GrayFloat32 : PixelFormat.RgbFloat32;
        var converted = frame.Format == target ? frame : ImageProcessor.Convert(frame, target);
        var channels = gray ? 1 : 3;

        writer.WriteBytes(Encoding.ASCII.GetBytes($"{(gray ? "Pf" : "PF")}\n{frame.Width} {frame.Height}\n-1.0\n"));

        // PFM 约定行序从下到上
        for (var y = frame.Height - 1; y >= 0; y--)
        {
            var row = converted.GetRowSpan(y)
                .Slice(0, frame.Width * channels * 4);
            writer.WriteBytes(row);
        }
    }

    private static Int32 ResolveMaxValue(ImageFrame frame, PnmEncodeOptions options)
    {
        var maxValue = options?.MaxValue ?? 0;
        if (maxValue > 0) return Math.Min(65535, maxValue);

        return IsWide(frame.Format) ? 65535 : 255;
    }

    private static Int32 ScaleSample(Int32 value, Int32 sourceMax, Int32 targetMax)
    {
        if (targetMax == sourceMax) return value;

        return (Int32)Math.Min(targetMax, Math.Max(0, ((Int64)value * targetMax + sourceMax / 2) / sourceMax));
    }

    private static Boolean IsFloat(PixelFormat format) => format is PixelFormat.GrayFloat32 or PixelFormat.RgbFloat32 or PixelFormat.RgbaFloat32;

    private static Boolean IsWide(PixelFormat format) => format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64;

    private static Boolean IsGray(PixelFormat format) => format is PixelFormat.Gray8 or PixelFormat.Gray16 or PixelFormat.GrayFloat32;

    private static Boolean HasAlpha(PixelFormat format) => format is PixelFormat.Rgba32 or PixelFormat.Bgra32 or PixelFormat.Rgba64 or PixelFormat.RgbaFloat32;

    private static Int32 EstimateCapacity(ImageFrame frame)
    {
        var bytesPerPixel = frame.Format.GetBytesPerPixel();
        var length = (Int64)frame.Width * frame.Height * bytesPerPixel + 128;

        return (Int32)Math.Min(Int32.MaxValue - 64L, length);
    }
}
