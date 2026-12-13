using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Rendering.Internal;

/// <summary>span 混合器，把覆盖率与画笔颜色混合进渲染目标</summary>
/// <remarks>
/// 覆盖率来自 <see cref="PathRasterizer"/>，混合前先与裁剪蒙版相乘；
/// 纯色不透明全覆盖率且无蒙版时走整行填充快速路径，其余情况逐像素按混合模式合成。
/// </remarks>
internal static class SpanBlender
{
    #region 混合
    /// <summary>混合一个覆盖率 span</summary>
    /// <param name="target">渲染目标</param>
    /// <param name="y">行号</param>
    /// <param name="x">起始列</param>
    /// <param name="coverage">覆盖率缓冲区</param>
    /// <param name="offset">span 在缓冲区中的起始偏移</param>
    /// <param name="count">像素数</param>
    /// <param name="paint">画笔快照</param>
    /// <param name="inverse">画布变换的逆矩阵，用于把设备坐标映射回用户空间</param>
    /// <param name="clipMask">裁剪蒙版，null 表示无路径裁剪</param>
    public static void BlendSpan(IRenderTarget target, Int32 y, Int32 x, Byte[] coverage, Int32 offset, Int32 count, RenderPaintState paint, ImageMatrix inverse, Byte[] clipMask)
    {
        if (count <= 0) return;
        if (x < 0) { count += x; offset -= x; x = 0; }
        if (x + count > target.Width) count = target.Width - x;
        if (count <= 0) return;

        var format = target.Format;
        var bpp = format.GetBytesPerPixel();
        var pixels = target.GetPixelSpan();
        var rowOffset = y * target.Stride;
        var maskBase = clipMask != null ? y * target.Width + x : 0;
        var opacity = paint.Opacity;
        var shader = paint.Shader;
        var solid = paint.Color;
        var isIdentity = inverse.IsIdentity;
        var isRgba = format == PixelFormat.Rgba32;
        var isBgra = format == PixelFormat.Bgra32;
        var canFastFill = shader == null && paint.BlendMode == RenderBlendMode.SourceOver && opacity >= 1 && solid.A == 255 && clipMask == null;
        var canKernel = opacity >= 1 && solid.A == 255 && shader == null && paint.BlendMode == RenderBlendMode.SourceOver && clipMask == null && (isRgba || isBgra) && opacity >= 1 && solid.A == 255;

        // 渐变类着色器按行求出采样基准，行内逐像素只做一次加法推进参数（FX-3）
        var gradient = shader as RenderGradientShader;
        var useRowT = false;
        Double t = 0;
        Double step = 0;
        if (gradient != null)
        {
            var sample = gradient.GetRowSample(y, x + 0.5f, y + 0.5f, isIdentity ? ImageMatrix.Identity : inverse);
            if (sample.IsValid)
            {
                useRowT = true;
                t = sample.T0;
                step = sample.Step;
            }
        }

        for (var i = 0; i < count;)
        {
            // 不透明纯色 SourceOver 的全覆盖区段走整行填充，由 BCL 向量化
            if (canFastFill && coverage[offset + i] == 255)
            {
                var start = i;
                while (i < count && coverage[offset + i] == 255) i++;

                FillRow(target, y, x + start, i - start, solid);
                if (useRowT) t += step * (i - start);
                continue;
            }

            var cov = (Int32)coverage[offset + i];
            if (clipMask != null) cov = cov * clipMask[maskBase + i] / 255;

            if (cov != 0)
            {
                Byte sr;
                Byte sg;
                Byte sb;
                Byte sa;
                if (shader == null)
                {
                    sr = solid.R;
                    sg = solid.G;
                    sb = solid.B;
                    sa = solid.A;
                }
                else if (useRowT)
                {
                    gradient.SampleRow(t, out sr, out sg, out sb, out sa);
                }
                else if (isIdentity)
                {
                    shader.GetColorAt(x + i + 0.5f, y + 0.5f, out sr, out sg, out sb, out sa);
                }
                else
                {
                    var px = x + i + 0.5f;
                    var py = y + 0.5f;
                    inverse.TransformPoint(px, py, out px, out py);

                    shader.GetColorAt(px, py, out sr, out sg, out sb, out sa);
                }

                var alpha = sa == 255 && opacity >= 1 ? cov : (Int32)(sa * opacity * cov / 255 + 0.5);
                if (alpha > 255) alpha = 255;

                if (alpha > 0)
                {
                    var pixelOffset = rowOffset + (x + i) * bpp;
                    if (canKernel && clipMask == null && coverage[offset + i] == 255)
                    {
                        // 常量颜色 + 常量 Alpha 的 SourceOver：逐像素独立，剩余区段整行向量合成
                        Span<Byte> rowBytes = pixels;
                        var blended = ImageBlendKernel.BlendConstant(rowBytes.Slice(pixelOffset), format, count - i, solid, alpha);
                        if (blended)
                            i = count;
                        else
                            ImagePixels.Blend(pixels, pixelOffset, format, sr, sg, sb, (Byte)alpha);
                    }
                    else if (paint.BlendMode == RenderBlendMode.SourceOver)
                    {
                        ImagePixels.Blend(pixels, pixelOffset, format, sr, sg, sb, (Byte)alpha);
                    }
                    else
                    {
                        ImagePixels.Read(pixels, pixelOffset, format, out var dr, out var dg, out var db, out var da);

                        BlendModeCalculator.Blend(
                            paint.BlendMode,
                            sr / 255.0, sg / 255.0, sb / 255.0, alpha / 255.0,
                            dr / 255.0, dg / 255.0, db / 255.0, da / 255.0,
                            out var rr, out var rg, out var rb, out var ra);

                        ImagePixels.Write(pixels, pixelOffset, format, ToByte(rr), ToByte(rg), ToByte(rb), ToByte(ra));
                    }
                }
            }

            if (useRowT) t += step;

            i++;
        }
    }
    #endregion

    #region 辅助
    /// <summary>用不透明纯色填充一整行区段，32 位格式走向量化整行写入</summary>
    /// <param name="target">渲染目标</param>
    /// <param name="y">行号</param>
    /// <param name="x">起始列</param>
    /// <param name="count">像素数</param>
    /// <param name="color">颜色</param>
    /// <returns>目标格式支持整行写入时返回 true</returns>
    internal static Boolean FillOpaqueRow(IRenderTarget target, Int32 y, Int32 x, Int32 count, ImageColor color) => FillRow(target, y, x, count, color);

    private static Boolean FillRow(IRenderTarget target, Int32 y, Int32 x, Int32 count, ImageColor color)
    {
        if (count <= 0) return true;

        var bpp = target.Format.GetBytesPerPixel();
        var offset = y * target.Stride + x * bpp;

        return ImageBlendKernel.FillRow(target.GetPixelSpan().Slice(offset), target.Format, count, color);
    }

    private static Byte ToByte(Double value)
    {
        if (value <= 0) return 0;
        if (value >= 1) return 255;

        return (Byte)(value * 255 + 0.5);
    }
    #endregion
}
