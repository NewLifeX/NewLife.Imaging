using System.Runtime.InteropServices;

namespace NewLife.Imaging.Processing;

/// <summary>高位深、浮点与 CMYK 像素格式转换</summary>
public static partial class ImageProcessor
{
    private static Boolean IsWide(PixelFormat format) => format is PixelFormat.Gray16 or PixelFormat.Rgb48 or PixelFormat.Rgba64 or PixelFormat.RgbFloat32 or PixelFormat.RgbaFloat32 or PixelFormat.Cmyk32 or PixelFormat.GrayFloat32;

    private static ImageFrame ConvertWide(ImageFrame source, PixelFormat target)
    {
        var result = new ImageFrame(source.Width, source.Height, target);
        var sourceBytes = source.Format.GetBytesPerPixel();
        var targetBytes = target.GetBytesPerPixel();

        for (var y = 0; y < source.Height; y++)
        {
            var src = source.GetRowSpan(y);
            var dst = result.GetRowSpan(y);
            for (var x = 0; x < source.Width; x++)
            {
                ReadWide(src, x * sourceBytes, source.Format, out var r, out var g, out var b, out var a);
                WriteWide(dst, x * targetBytes, target, r, g, b, a);
            }
        }

        return result;
    }

    private static void ReadWide(ReadOnlySpan<Byte> row, Int32 offset, PixelFormat format, out Single r, out Single g, out Single b, out Single a)
    {
        switch (format)
        {
            case PixelFormat.Gray16:
                r = g = b = ReadUInt16(row, offset) / 65535f;
                a = 1;
                break;

            case PixelFormat.Rgb48:
                r = ReadUInt16(row, offset) / 65535f;
                g = ReadUInt16(row, offset + 2) / 65535f;
                b = ReadUInt16(row, offset + 4) / 65535f;
                a = 1;
                break;

            case PixelFormat.Rgba64:
                r = ReadUInt16(row, offset) / 65535f;
                g = ReadUInt16(row, offset + 2) / 65535f;
                b = ReadUInt16(row, offset + 4) / 65535f;
                a = ReadUInt16(row, offset + 6) / 65535f;
                break;

            case PixelFormat.RgbFloat32:
                r = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset)));
                g = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset + 4)));
                b = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset + 8)));
                a = 1;
                break;

            case PixelFormat.RgbaFloat32:
                r = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset)));
                g = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset + 4)));
                b = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset + 8)));
                a = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset + 12)));
                break;

            case PixelFormat.GrayFloat32:
                r = g = b = Clamp01(MemoryMarshal.Read<Single>(row.Slice(offset)));
                a = 1;
                break;

            case PixelFormat.Cmyk32:
                var c = row[offset] / 255f;
                var m = row[offset + 1] / 255f;
                var yy = row[offset + 2] / 255f;
                var k = row[offset + 3] / 255f;
                r = (1 - c) * (1 - k);
                g = (1 - m) * (1 - k);
                b = (1 - yy) * (1 - k);
                a = 1;
                break;

            default:
                ImagePixels.Read(row, offset, format, out var br, out var bg, out var bb, out var ba);
                r = br / 255f;
                g = bg / 255f;
                b = bb / 255f;
                a = ba / 255f;
                break;
        }
    }

    private static void WriteWide(Span<Byte> row, Int32 offset, PixelFormat format, Single r, Single g, Single b, Single a)
    {
        r = Clamp01(r);
        g = Clamp01(g);
        b = Clamp01(b);
        a = Clamp01(a);

        switch (format)
        {
            case PixelFormat.Gray16:
                WriteUInt16(row, offset, ToUInt16((r * 0.299f + g * 0.587f + b * 0.114f)));
                break;

            case PixelFormat.Rgb48:
                WriteUInt16(row, offset, ToUInt16(r));
                WriteUInt16(row, offset + 2, ToUInt16(g));
                WriteUInt16(row, offset + 4, ToUInt16(b));
                break;

            case PixelFormat.Rgba64:
                WriteUInt16(row, offset, ToUInt16(r));
                WriteUInt16(row, offset + 2, ToUInt16(g));
                WriteUInt16(row, offset + 4, ToUInt16(b));
                WriteUInt16(row, offset + 6, ToUInt16(a));
                break;

            case PixelFormat.RgbFloat32:
                WriteSingle(row, offset, r);
                WriteSingle(row, offset + 4, g);
                WriteSingle(row, offset + 8, b);
                break;

            case PixelFormat.RgbaFloat32:
                WriteSingle(row, offset, r);
                WriteSingle(row, offset + 4, g);
                WriteSingle(row, offset + 8, b);
                WriteSingle(row, offset + 12, a);
                break;

            case PixelFormat.GrayFloat32:
                WriteSingle(row, offset, r * 0.299f + g * 0.587f + b * 0.114f);
                break;

            case PixelFormat.Cmyk32:
                var k = 1 - Math.Max(r, Math.Max(g, b));
                if (k >= 1)
                {
                    row[offset] = row[offset + 1] = row[offset + 2] = 0;
                }
                else
                {
                    row[offset] = ToByte((1 - r - k) / (1 - k));
                    row[offset + 1] = ToByte((1 - g - k) / (1 - k));
                    row[offset + 2] = ToByte((1 - b - k) / (1 - k));
                }
                row[offset + 3] = ToByte(k);
                break;

            default:
                ImagePixels.Write(row, offset, format, ToByte(r), ToByte(g), ToByte(b), ToByte(a));
                break;
        }
    }

    private static Single Clamp01(Single value) => value < 0 ? 0 : value > 1 ? 1 : value;

    private static Byte ToByte(Single value) => (Byte)Math.Round(Clamp01(value) * 255);

    private static UInt16 ToUInt16(Single value) => (UInt16)Math.Round(Clamp01(value) * 65535);

    private static UInt16 ReadUInt16(ReadOnlySpan<Byte> row, Int32 offset) => (UInt16)(row[offset] | row[offset + 1] << 8);

    private static void WriteUInt16(Span<Byte> row, Int32 offset, UInt16 value)
    {
        row[offset] = (Byte)value;
        row[offset + 1] = (Byte)(value >> 8);
    }

    private static void WriteSingle(Span<Byte> row, Int32 offset, Single value)
    {
        var bytes = BitConverter.GetBytes(value);
        new ReadOnlySpan<Byte>(bytes).CopyTo(row.Slice(offset, 4));
    }
}
