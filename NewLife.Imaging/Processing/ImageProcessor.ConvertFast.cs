using System.Runtime.InteropServices;

namespace NewLife.Imaging.Processing;

/// <summary>像素格式转换的 8 位快速路径</summary>
/// <remarks>
/// 通用转换逐像素走 <see cref="ImagePixels.Read"/> 与 <see cref="ImagePixels.Write"/> 的双层 switch，
/// 在解码后统一转换为 RGBA32 时成为主要开销。此处的按格式对特化实现把分支提到行循环之外，
/// 32 位目标用 UInt32 整像素写入，避免逐通道读写。
/// </remarks>
public static partial class ImageProcessor
{
    #region 快速路径
    /// <summary>行级像素转换委托，避免装箱与泛型对 ref 结构的限制</summary>
    private delegate void RowConverter(ReadOnlySpan<Byte> source, Span<Byte> destination);

    /// <summary>按格式对选择特化转换；无特化实现时返回空，由调用方回退到通用路径</summary>
    private static ImageFrame ConvertFast(ImageFrame source, PixelFormat target)
    {
        RowConverter converter = (source.Format, target) switch
        {
            (PixelFormat.Gray8, PixelFormat.Rgb24) => GrayToRgb,
            (PixelFormat.Gray8, PixelFormat.Bgr24) => GrayToRgb,
            (PixelFormat.Gray8, PixelFormat.Rgba32) => GrayToRgba,
            (PixelFormat.Gray8, PixelFormat.Bgra32) => GrayToRgba,
            (PixelFormat.Rgb24, PixelFormat.Bgr24) => RgbToBgr,
            (PixelFormat.Bgr24, PixelFormat.Rgb24) => RgbToBgr,
            (PixelFormat.Rgb24, PixelFormat.Rgba32) => RgbToRgba,
            (PixelFormat.Bgr24, PixelFormat.Rgba32) => BgrToRgba,
            (PixelFormat.Rgb24, PixelFormat.Bgra32) => RgbToBgra,
            (PixelFormat.Bgr24, PixelFormat.Bgra32) => BgrToBgra,
            (PixelFormat.Rgba32, PixelFormat.Bgra32) => RgbaToBgra,
            (PixelFormat.Bgra32, PixelFormat.Rgba32) => RgbaToBgra,
            (PixelFormat.Rgba32, PixelFormat.Rgb24) => RgbaToRgb,
            (PixelFormat.Rgba32, PixelFormat.Bgr24) => RgbaToBgr,
            (PixelFormat.Bgra32, PixelFormat.Rgb24) => BgraToRgb,
            (PixelFormat.Bgra32, PixelFormat.Bgr24) => BgraToBgr,
            (PixelFormat.Rgb24, PixelFormat.Gray8) => RgbToGray,
            (PixelFormat.Bgr24, PixelFormat.Gray8) => BgrToGray,
            (PixelFormat.Rgba32, PixelFormat.Gray8) => RgbaToGray,
            (PixelFormat.Bgra32, PixelFormat.Gray8) => BgraToGray,
            _ => null,
        };
        if (converter == null) return null;

        var srcBytes = GetBytesPerPixel(source.Format, nameof(source));
        var dstBytes = GetBytesPerPixel(target, nameof(target));
        var width = source.Width;
        var height = source.Height;
        var result = new ImageFrame(width, height, target);
        var srcData = source.GetPixelSpan();
        var srcStride = source.Stride;
        var dstData = result.GetPixelSpan();
        var dstStride = result.Stride;
        var rowBytes = width * dstBytes;

        for (var y = 0; y < height; y++)
        {
            var srcRow = srcData.Slice(y * srcStride, width * srcBytes);
            var dstRow = dstData.Slice(y * dstStride, rowBytes);
            converter(srcRow, dstRow);
        }

        return result;
    }
    #endregion

    #region 转换实现
    private static void GrayToRgb(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, o = 0; x < s.Length; x++, o += 3)
        {
            var v = s[x];
            d[o] = v;
            d[o + 1] = v;
            d[o + 2] = v;
        }
    }

    private static void GrayToRgba(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        var dst = MemoryMarshal.Cast<Byte, UInt32>(d);
        for (var x = 0; x < dst.Length; x++) dst[x] = s[x] * 0x010101u | 0xFF000000u;
    }

    private static void RgbToBgr(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, o = 0; x < s.Length; x += 3, o += 3)
        {
            d[o] = s[x + 2];
            d[o + 1] = s[x + 1];
            d[o + 2] = s[x];
        }
    }

    private static void RgbToRgba(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        var dst = MemoryMarshal.Cast<Byte, UInt32>(d);
        for (Int32 x = 0, o = 0; x < dst.Length; x++, o += 3)
            dst[x] = (UInt32)s[o] | (UInt32)s[o + 1] << 8 | (UInt32)s[o + 2] << 16 | 0xFF000000u;
    }

    private static void BgrToRgba(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        var dst = MemoryMarshal.Cast<Byte, UInt32>(d);
        for (Int32 x = 0, o = 0; x < dst.Length; x++, o += 3)
            dst[x] = (UInt32)s[o + 2] | (UInt32)s[o + 1] << 8 | (UInt32)s[o] << 16 | 0xFF000000u;
    }

    private static void RgbToBgra(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        var dst = MemoryMarshal.Cast<Byte, UInt32>(d);
        for (Int32 x = 0, o = 0; x < dst.Length; x++, o += 3)
            dst[x] = (UInt32)s[o + 2] | (UInt32)s[o + 1] << 8 | (UInt32)s[o] << 16 | 0xFF000000u;
    }

    private static void BgrToBgra(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        var dst = MemoryMarshal.Cast<Byte, UInt32>(d);
        for (Int32 x = 0, o = 0; x < dst.Length; x++, o += 3)
            dst[x] = (UInt32)s[o] | (UInt32)s[o + 1] << 8 | (UInt32)s[o + 2] << 16 | 0xFF000000u;
    }

    private static void RgbaToBgra(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        var src = MemoryMarshal.Cast<Byte, UInt32>(s);
        var dst = MemoryMarshal.Cast<Byte, UInt32>(d);
        for (var x = 0; x < dst.Length; x++)
        {
            var v = src[x];
            dst[x] = (v & 0xFF00FF00u) | ((v & 0x00FF0000u) >> 16) | ((v & 0x000000FFu) << 16);
        }
    }

    private static void RgbaToRgb(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, si = 0, di = 0; di < d.Length; x++, si += 4, di += 3)
        {
            d[di] = s[si];
            d[di + 1] = s[si + 1];
            d[di + 2] = s[si + 2];
        }
    }

    private static void RgbaToBgr(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, si = 0, di = 0; di < d.Length; x++, si += 4, di += 3)
        {
            d[di] = s[si + 2];
            d[di + 1] = s[si + 1];
            d[di + 2] = s[si];
        }
    }

    private static void BgraToRgb(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, si = 0, di = 0; di < d.Length; x++, si += 4, di += 3)
        {
            d[di] = s[si + 2];
            d[di + 1] = s[si + 1];
            d[di + 2] = s[si];
        }
    }

    private static void BgraToBgr(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 si = 0, di = 0; di < d.Length; si += 4, di += 3)
        {
            d[di] = s[si];
            d[di + 1] = s[si + 1];
            d[di + 2] = s[si + 2];
        }
    }

    private static void RgbToGray(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, o = 0; x < d.Length; x++, o += 3)
            d[x] = ImagePixels.ToGray(s[o], s[o + 1], s[o + 2]);
    }

    private static void BgrToGray(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, o = 0; x < d.Length; x++, o += 3)
            d[x] = ImagePixels.ToGray(s[o + 2], s[o + 1], s[o]);
    }

    private static void RgbaToGray(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, o = 0; x < d.Length; x++, o += 4)
            d[x] = ImagePixels.ToGray(s[o], s[o + 1], s[o + 2]);
    }

    private static void BgraToGray(ReadOnlySpan<Byte> s, Span<Byte> d)
    {
        for (Int32 x = 0, o = 0; x < d.Length; x++, o += 4)
            d[x] = ImagePixels.ToGray(s[o + 2], s[o + 1], s[o]);
    }
    #endregion
}
