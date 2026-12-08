using NewLife.Imaging.Drawing;
using NewLife.Imaging.Processing;
using NewLife.Imaging.Rendering.Internal;

namespace NewLife.Imaging.Rendering;

/// <summary>渲染画布的图片绘制</summary>
public sealed partial class RenderCanvas
{
    #region 图片绘制
    /// <summary>在指定位置按原始尺寸绘制图片</summary>
    /// <param name="source">源图片</param>
    /// <param name="x">左上角 X 坐标（用户空间）</param>
    /// <param name="y">左上角 Y 坐标（用户空间）</param>
    /// <param name="paint">画笔，用于不透明度与混合模式，可为 null</param>
    public void DrawImage(ImageFrame source, Single x, Single y, RenderPaint paint = null)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        DrawImage(source, ImageMatrix.CreateTranslation(x, y), RenderSamplingMode.Nearest, paint);
    }

    /// <summary>把图片绘制到指定矩形区域</summary>
    /// <param name="source">源图片</param>
    /// <param name="dest">目标矩形（用户空间）</param>
    /// <param name="paint">画笔，用于不透明度与混合模式，可为 null</param>
    /// <param name="sampling">采样模式，默认双线性</param>
    public void DrawImage(ImageFrame source, ImageRectF dest, RenderPaint paint = null, RenderSamplingMode sampling = RenderSamplingMode.Bilinear)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (dest.IsEmpty || source.Width <= 0 || source.Height <= 0) return;

        var matrix = ImageMatrix
            .CreateScale(dest.Width / source.Width, dest.Height / source.Height)
            .Multiply(ImageMatrix.CreateTranslation(dest.X, dest.Y));

        DrawImage(source, matrix, sampling, paint);
    }

    /// <summary>用仿射矩阵把图片坐标映射到用户空间后绘制</summary>
    /// <param name="source">源图片</param>
    /// <param name="matrix">图片像素坐标到用户空间的变换矩阵</param>
    /// <param name="sampling">采样模式</param>
    /// <param name="paint">画笔，用于不透明度与混合模式，可为 null</param>
    public void DrawImage(ImageFrame source, ImageMatrix matrix, RenderSamplingMode sampling, RenderPaint paint = null)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (source.Width <= 0 || source.Height <= 0) return;

        var state = _state;
        var total = matrix.Multiply(state.Matrix);
        if (!total.TryInvert(out var inverse)) return;

        // 图片四角映射到设备空间后取包围盒
        total.TransformPoint(0, 0, out var x0, out var y0);
        total.TransformPoint(source.Width, 0, out var x1, out var y1);
        total.TransformPoint(source.Width, source.Height, out var x2, out var y2);
        total.TransformPoint(0, source.Height, out var x3, out var y3);

        var minX = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3));
        var minY = Math.Min(Math.Min(y0, y1), Math.Min(y2, y3));
        var maxX = Math.Max(Math.Max(x0, x1), Math.Max(x2, x3));
        var maxY = Math.Max(Math.Max(y0, y1), Math.Max(y2, y3));

        var left = Math.Max(state.ClipLeft, (Int32)Math.Floor(minX));
        var top = Math.Max(state.ClipTop, (Int32)Math.Floor(minY));
        var right = Math.Min(state.ClipRight, (Int32)Math.Ceiling(maxX));
        var bottom = Math.Min(state.ClipBottom, (Int32)Math.Ceiling(maxY));
        if (left >= right || top >= bottom) return;

        // 包围盒包含空白时脏区会被放大，但只会更保守，不会漏掉已改写像素
        AddDirty(left, top, right, bottom);

        var ps = paint == null
            ? new RenderPaintState { Color = ImageColor.White, Opacity = 1, BlendMode = RenderBlendMode.SourceOver }
            : RenderPaintState.FromPaint(paint);
        var paintAlpha = ps.Color.A / 255f * ps.Opacity;

        var targetFormat = _target.Format;
        var targetBpp = targetFormat.GetBytesPerPixel();
        var targetPixels = _target.GetPixelSpan();
        var sourceFormat = source.Format;
        var sourceBpp = sourceFormat.GetBytesPerPixel();
        var sourcePixels = source.GetPixelSpan();
        var sourceWidth = source.Width;
        var sourceHeight = source.Height;
        var mask = state.Mask;

        for (var y = top; y < bottom; y++)
        {
            var rowOffset = y * _target.Stride;
            var maskRow = y * Width;

            for (var x = left; x < right; x++)
            {
                inverse.TransformPoint(x + 0.5f, y + 0.5f, out var ix, out var iy);

                Byte sr;
                Byte sg;
                Byte sb;
                Byte sa;
                if (sampling == RenderSamplingMode.Nearest)
                {
                    var px = (Int32)Math.Floor(ix);
                    var py = (Int32)Math.Floor(iy);
                    if ((UInt32)px >= (UInt32)sourceWidth || (UInt32)py >= (UInt32)sourceHeight) continue;

                    ImagePixels.Read(sourcePixels, py * source.Stride + px * sourceBpp, sourceFormat, out sr, out sg, out sb, out sa);
                }
                else
                {
                    if (ix < -1 || iy < -1 || ix > sourceWidth || iy > sourceHeight) continue;

                    SampleBilinear(sourcePixels, source.Stride, sourceFormat, sourceBpp, sourceWidth, sourceHeight, ix - 0.5f, iy - 0.5f, out sr, out sg, out sb, out sa);
                }

                var coverage = mask != null ? (Int32)mask[maskRow + x] : 255;
                if (coverage == 0) continue;

                var alpha = (Int32)(sa * paintAlpha * coverage / 255 + 0.5);
                if (alpha <= 0) continue;
                if (alpha > 255) alpha = 255;

                var pixelOffset = rowOffset + x * targetBpp;
                if (ps.BlendMode == RenderBlendMode.SourceOver)
                {
                    ImagePixels.Blend(targetPixels, pixelOffset, targetFormat, sr, sg, sb, (Byte)alpha);
                }
                else
                {
                    ImagePixels.Read(targetPixels, pixelOffset, targetFormat, out var dr, out var dg, out var db, out var da);

                    BlendModeCalculator.Blend(
                        ps.BlendMode,
                        sr / 255.0, sg / 255.0, sb / 255.0, alpha / 255.0,
                        dr / 255.0, dg / 255.0, db / 255.0, da / 255.0,
                        out var rr, out var rg, out var rb, out var ra);

                    ImagePixels.Write(targetPixels, pixelOffset, targetFormat, ToByte(rr), ToByte(rg), ToByte(rb), ToByte(ra));
                }
            }
        }
    }

    private static void SampleBilinear(ReadOnlySpan<Byte> pixels, Int32 stride, PixelFormat format, Int32 bpp, Int32 width, Int32 height, Single x, Single y, out Byte r, out Byte g, out Byte b, out Byte a)
    {
        var x0 = (Int32)Math.Floor(x);
        var y0 = (Int32)Math.Floor(y);
        var fx = x - x0;
        var fy = y - y0;

        var x1 = x0 + 1;
        var y1 = y0 + 1;
        if (x0 < 0) x0 = 0;
        if (y0 < 0) y0 = 0;
        if (x1 >= width) x1 = width - 1;
        if (y1 >= height) y1 = height - 1;
        if (x0 >= width) x0 = width - 1;
        if (y0 >= height) y0 = height - 1;

        ImagePixels.Read(pixels, y0 * stride + x0 * bpp, format, out var r00, out var g00, out var b00, out var a00);
        ImagePixels.Read(pixels, y0 * stride + x1 * bpp, format, out var r10, out var g10, out var b10, out var a10);
        ImagePixels.Read(pixels, y1 * stride + x0 * bpp, format, out var r01, out var g01, out var b01, out var a01);
        ImagePixels.Read(pixels, y1 * stride + x1 * bpp, format, out var r11, out var g11, out var b11, out var a11);

        r = LerpChannel(r00, r10, r01, r11, fx, fy);
        g = LerpChannel(g00, g10, g01, g11, fx, fy);
        b = LerpChannel(b00, b10, b01, b11, fx, fy);
        a = LerpChannel(a00, a10, a01, a11, fx, fy);
    }

    private static Byte LerpChannel(Byte c00, Byte c10, Byte c01, Byte c11, Single fx, Single fy)
    {
        var top = c00 + (c10 - c00) * fx;
        var bottom = c01 + (c11 - c01) * fx;
        var value = top + (bottom - top) * fy;
        if (value <= 0) return 0;
        if (value >= 255) return 255;

        return (Byte)(value + 0.5f);
    }

    private static Byte ToByte(Double value)
    {
        if (value <= 0) return 0;
        if (value >= 1) return 255;

        return (Byte)(value * 255 + 0.5);
    }
    #endregion
}
