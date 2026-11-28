namespace NewLife.Imaging.Processing;

/// <summary>像素读写辅助，集中处理各像素格式的通道布局与颜色运算</summary>
/// <remarks>供像素处理与绘制原语共用，避免同一套通道布局在多处重复实现。</remarks>
internal static class ImagePixels
{
    #region 读写
    /// <summary>读取一个像素并展开为 RGBA，源格式不含 Alpha 通道时返回 255</summary>
    /// <param name="data">像素缓冲区</param>
    /// <param name="offset">像素起始字节偏移</param>
    /// <param name="format">像素格式</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">透明分量</param>
    public static void Read(ReadOnlySpan<Byte> data, Int32 offset, PixelFormat format, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        switch (format)
        {
            case PixelFormat.Gray8:
                r = g = b = data[offset];
                a = 255;
                break;

            case PixelFormat.Rgb24:
                r = data[offset];
                g = data[offset + 1];
                b = data[offset + 2];
                a = 255;
                break;

            case PixelFormat.Bgr24:
                b = data[offset];
                g = data[offset + 1];
                r = data[offset + 2];
                a = 255;
                break;

            case PixelFormat.Rgba32:
                r = data[offset];
                g = data[offset + 1];
                b = data[offset + 2];
                a = data[offset + 3];
                break;

            case PixelFormat.Bgra32:
                b = data[offset];
                g = data[offset + 1];
                r = data[offset + 2];
                a = data[offset + 3];
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported pixel format");
        }
    }

    /// <summary>写入一个像素，目标格式不含 Alpha 通道时忽略 Alpha</summary>
    /// <param name="data">像素缓冲区</param>
    /// <param name="offset">像素起始字节偏移</param>
    /// <param name="format">像素格式</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">透明分量</param>
    public static void Write(Span<Byte> data, Int32 offset, PixelFormat format, Byte r, Byte g, Byte b, Byte a)
    {
        switch (format)
        {
            case PixelFormat.Gray8:
                data[offset] = ToGray(r, g, b);
                break;

            case PixelFormat.Rgb24:
                data[offset] = r;
                data[offset + 1] = g;
                data[offset + 2] = b;
                break;

            case PixelFormat.Bgr24:
                data[offset] = b;
                data[offset + 1] = g;
                data[offset + 2] = r;
                break;

            case PixelFormat.Rgba32:
                data[offset] = r;
                data[offset + 1] = g;
                data[offset + 2] = b;
                data[offset + 3] = a;
                break;

            case PixelFormat.Bgra32:
                data[offset] = b;
                data[offset + 1] = g;
                data[offset + 2] = r;
                data[offset + 3] = a;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported pixel format");
        }
    }

    /// <summary>按 Source Over 规则写入一个像素，仅 32 位格式参与 Alpha 合成</summary>
    /// <remarks>
    /// 不透明像素与非 32 位格式走直接写入的快速路径；半透明像素按
    /// αo = αs + αd(1-αs)、Co = (Cs·αs + Cd·αd(1-αs)) / αo 合成，
    /// 源全透明时保持目标像素不变。
    /// </remarks>
    /// <param name="data">像素缓冲区</param>
    /// <param name="offset">像素起始字节偏移</param>
    /// <param name="format">像素格式</param>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <param name="a">透明分量</param>
    public static void Blend(Span<Byte> data, Int32 offset, PixelFormat format, Byte r, Byte g, Byte b, Byte a)
    {
        if (a == 255 || format == PixelFormat.Gray8 || format == PixelFormat.Rgb24 || format == PixelFormat.Bgr24)
        {
            Write(data, offset, format, r, g, b, a);
            return;
        }
        if (a == 0) return;

        var rgba = format == PixelFormat.Rgba32;
        var da = data[offset + 3];
        var outAlpha = a + da * (255 - a) / 255;
        if (outAlpha <= 0) return;

        var dr = data[offset + (rgba ? 0 : 2)];
        var dg = data[offset + 1];
        var db = data[offset + (rgba ? 2 : 0)];
        var nr = Mix(r, dr, a, da, outAlpha);
        var ng = Mix(g, dg, a, da, outAlpha);
        var nb = Mix(b, db, a, da, outAlpha);

        if (outAlpha > 255) outAlpha = 255;
        if (rgba)
        {
            data[offset] = nr;
            data[offset + 1] = ng;
            data[offset + 2] = nb;
            data[offset + 3] = (Byte)outAlpha;
        }
        else
        {
            data[offset] = nb;
            data[offset + 1] = ng;
            data[offset + 2] = nr;
            data[offset + 3] = (Byte)outAlpha;
        }
    }
    #endregion

    #region 辅助
    /// <summary>按 BT.601 加权计算灰度值（0.299R + 0.587G + 0.114B）</summary>
    /// <param name="r">红色分量</param>
    /// <param name="g">绿色分量</param>
    /// <param name="b">蓝色分量</param>
    /// <returns>灰度值</returns>
    public static Byte ToGray(Byte r, Byte g, Byte b) => (Byte)((r * 19595 + g * 38470 + b * 7471 + 0x8000) >> 16);

    private static Byte Mix(Byte src, Byte dst, Int32 sa, Int32 da, Int32 outAlpha)
    {
        var value = (src * sa * 255 + dst * da * (255 - sa)) / (255 * outAlpha);

        return value >= 255 ? (Byte)255 : (Byte)value;
    }
    #endregion
}

