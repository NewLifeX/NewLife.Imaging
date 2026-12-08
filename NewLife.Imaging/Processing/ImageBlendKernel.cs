using System.Runtime.InteropServices;

using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Processing;

/// <summary>像素混合的行内向量内核</summary>
/// <remarks>
/// 只提供可逐像素无损向量化的运算：常量颜色整行填充与常量 Alpha 的 SourceOver 合成。
/// 所有目标框架都走这里，运行时分派到硬件 SIMD（AVX2/NEON）或受 BCL 向量化的普通循环，
/// 两条路径逐像素结果完全一致；色彩空间混合与非整行运算仍走标量路径。
/// </remarks>
internal static class ImageBlendKernel
{
    /// <summary>用不透明颜色填充整行区段</summary>
    /// <param name="row">以区段第一个像素开头的行缓冲，长度不小于 <paramref name="count"/> 乘每像素字节数</param>
    /// <param name="format">像素格式，只支持 Rgba32/Bgra32/Rgb24/Bgr24/Gray8</param>
    /// <param name="count">像素数</param>
    /// <param name="color">颜色，使用前三个分量</param>
    /// <returns>格式支持时返回 true，未写入任何像素</returns>
    public static Boolean FillRow(Span<Byte> row, PixelFormat format, Int32 count, ImageColor color)
    {
        if (count <= 0) return true;

        var bpp = format.GetBytesPerPixel();
        var length = count * bpp;
        if (row.Length < length) return false;

        switch (format)
        {
            case PixelFormat.Rgba32:
                {
                    var packed = (UInt32)(color.R | color.G << 8 | color.B << 16 | color.A << 24);
                    Fill32(MemoryMarshal.Cast<Byte, UInt32>(row.Slice(0, length)), packed);

                    return true;
                }

            case PixelFormat.Bgra32:
                {
                    var packed = (UInt32)(color.B | color.G << 8 | color.R << 16 | color.A << 24);
                    Fill32(MemoryMarshal.Cast<Byte, UInt32>(row.Slice(0, length)), packed);

                    return true;
                }

            case PixelFormat.Gray8:
                row.Slice(0, count).Fill(ImagePixels.ToGray(color.R, color.G, color.B));

                return true;

            case PixelFormat.Rgb24:
                {
                    for (var offset = 0; offset < length; offset += 3)
                    {
                        row[offset] = color.R;
                        row[offset + 1] = color.G;
                        row[offset + 2] = color.B;
                    }

                    return true;
                }

            case PixelFormat.Bgr24:
                {
                    for (var offset = 0; offset < length; offset += 3)
                    {
                        row[offset] = color.B;
                        row[offset + 1] = color.G;
                        row[offset + 2] = color.R;
                    }

                    return true;
                }

            default:
                return false;
        }
    }

    /// <summary>常量 Alpha 的 SourceOver 合成</summary>
    /// <param name="row">以区段第一个像素开头的行缓冲，长度不小于 <paramref name="count"/> 乘每像素字节数</param>
    /// <param name="format">像素格式，只支持 Rgba32/Bgra32</param>
    /// <param name="count">像素数</param>
    /// <param name="color">源颜色，Alpha 取 255</param>
    /// <param name="alpha">源 Alpha（0~255）</param>
    /// <returns>格式支持时返回 true</returns>
    /// <remarks>按通道展开为 32 位槽后逐像素计算，乘除都是逐通道整数运算，便于整体向量化。</remarks>
    public static Boolean BlendConstant(Span<Byte> row, PixelFormat format, Int32 count, ImageColor color, Int32 alpha)
    {
        if (count <= 0) return true;
        if (format != PixelFormat.Rgba32 && format != PixelFormat.Bgra32) return false;

        var length = count * 4;
        if (row.Length < length) return false;

        var pixels = MemoryMarshal.Cast<Byte, UInt32>(row.Slice(0, length));
        var rgba = format == PixelFormat.Rgba32;
        var src = rgba
            ? (UInt32)(color.R | color.G << 8 | color.B << 16)
            : (UInt32)(color.B | color.G << 8 | color.R << 16);

        if (alpha >= 255)
        {
            Fill32(pixels, src | 0xFF000000u);

            return true;
        }
        if (alpha <= 0) return true;

        var inverse = (UInt32)(255 - alpha);
        var a = (UInt32)alpha;
        Span<UInt32> src4 = [src & 0xFF, src >> 8 & 0xFF, src >> 16 & 0xFF];
        Span<UInt32> dst4 = stackalloc UInt32[4];
        for (var i = 0; i < count; i++)
        {
            var value = pixels[i];
            dst4[0] = value & 0xFF;
            dst4[1] = value >> 8 & 0xFF;
            dst4[2] = value >> 16 & 0xFF;
            dst4[3] = value >> 24;

            var result = 0u;
            for (var c = 0; c < 3; c++)
                result |= (src4[c] * a + dst4[c] * inverse) / 255 << (c * 8);

            // 不透明源覆盖后目标 Alpha 恒为 255
            result |= 0xFF000000u;
            pixels[i] = result;
        }

        return true;
    }
    /// <summary>按 32 位整数整段填充</summary>
    /// <param name="pixels">像素缓冲</param>
    /// <param name="value">像素值</param>
    public static void Fill32(Span<UInt32> pixels, UInt32 value) => pixels.Fill(value);
}

