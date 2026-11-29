using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Processing;

/// <summary>图像处理器：画布扩展、任意角旋转与色彩通道调整</summary>
/// <remarks>与主文件一致，所有方法不修改源帧并返回新帧，像素格式与源保持一致。</remarks>
public static partial class ImageProcessor
{
    #region 画布扩展
    /// <summary>四周等量扩展画布</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="padding">四周扩展的像素数</param>
    /// <param name="fill">填充色，默认全透明</param>
    /// <returns>扩展后的新图像帧</returns>
    public static ImageFrame ExpandCanvas(ImageFrame source, Int32 padding, ImageColor fill = default) => ExpandCanvas(source, padding, padding, padding, padding, ImagePaddingMode.Constant, fill);

    /// <summary>按四边不同宽度扩展画布</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="left">左侧扩展像素数</param>
    /// <param name="top">顶部扩展像素数</param>
    /// <param name="right">右侧扩展像素数</param>
    /// <param name="bottom">底部扩展像素数</param>
    /// <param name="fill">填充色，默认全透明</param>
    /// <returns>扩展后的新图像帧</returns>
    public static ImageFrame ExpandCanvas(ImageFrame source, Int32 left, Int32 top, Int32 right, Int32 bottom, ImageColor fill = default) =>
        ExpandCanvas(source, left, top, right, bottom, ImagePaddingMode.Constant, fill);

    /// <summary>按四边不同宽度扩展画布并指定填充方式</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="left">左侧扩展像素数</param>
    /// <param name="top">顶部扩展像素数</param>
    /// <param name="right">右侧扩展像素数</param>
    /// <param name="bottom">底部扩展像素数</param>
    /// <param name="mode">填充方式：常量色或边缘像素复制</param>
    /// <param name="fill">常量填充色</param>
    /// <returns>扩展后的新图像帧</returns>
    public static ImageFrame ExpandCanvas(ImageFrame source, Int32 left, Int32 top, Int32 right, Int32 bottom, ImagePaddingMode mode, ImageColor fill = default)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (left < 0) throw new ArgumentOutOfRangeException(nameof(left), left, "Left must not be negative");
        if (top < 0) throw new ArgumentOutOfRangeException(nameof(top), top, "Top must not be negative");
        if (right < 0) throw new ArgumentOutOfRangeException(nameof(right), right, "Right must not be negative");
        if (bottom < 0) throw new ArgumentOutOfRangeException(nameof(bottom), bottom, "Bottom must not be negative");

        var width = checked(source.Width + left + right);
        var height = checked(source.Height + top + bottom);
        var format = source.Format;
        var bytes = format.GetBytesPerPixel();
        var result = new ImageFrame(width, height, format);
        var dst = result.GetPixelSpan();
        var src = source.GetPixelSpan();
        var rowBytes = width * bytes;

        if (mode == ImagePaddingMode.Constant)
        {
            var fillRow = new Byte[rowBytes];
            for (var x = 0; x < width; x++) ImagePixels.Write(fillRow, x * bytes, format, fill.R, fill.G, fill.B, fill.A);
            for (var y = 0; y < height; y++) fillRow.CopyTo(dst.Slice(y * result.Stride, rowBytes));
        }
        else
        {
            // 边缘复制：每行先填左右边缘，再整段拷贝源行
            for (var y = 0; y < height; y++)
            {
                var sy = y - top;
                if (sy < 0) sy = 0;
                else if (sy >= source.Height) sy = source.Height - 1;

                var srcRow = src.Slice(sy * source.Stride, source.Width * bytes);
                var dstRow = dst.Slice(y * result.Stride, rowBytes);

                ImagePixels.Read(srcRow, 0, format, out var lr, out var lg, out var lb, out var la);
                for (var x = 0; x < left; x++) ImagePixels.Write(dstRow, x * bytes, format, lr, lg, lb, la);

                srcRow.CopyTo(dstRow.Slice(left * bytes, source.Width * bytes));

                ImagePixels.Read(srcRow, (source.Width - 1) * bytes, format, out var rr, out var rg, out var rb, out var ra);
                for (var x = 0; x < right; x++) ImagePixels.Write(dstRow, (left + source.Width + x) * bytes, format, rr, rg, rb, ra);
            }

            return result;
        }

        for (var y = 0; y < source.Height; y++)
        {
            src.Slice(y * source.Stride, source.Width * bytes).CopyTo(dst.Slice((y + top) * result.Stride + left * bytes, source.Width * bytes));
        }

        return result;
    }
    #endregion

    #region 任意角旋转
    /// <summary>按任意角度旋转图像帧，画布自动放大以容纳整幅图像</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="degrees">顺时针旋转角度（度）</param>
    /// <param name="background">旋转后空白区域的填充色，默认全透明</param>
    /// <returns>旋转后的新图像帧，像素格式与源一致</returns>
    /// <remarks>反向映射 + 双线性采样，边缘外侧返回填充色。</remarks>
    public static ImageFrame Rotate(ImageFrame source, Double degrees, ImageColor background = default)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (Double.IsNaN(degrees)) throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "Degrees must be a number");

        var angle = degrees * Math.PI / 180;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);

        var srcWidth = source.Width;
        var srcHeight = source.Height;
        var centerX = srcWidth * 0.5;
        var centerY = srcHeight * 0.5;

        // 旋转后包围盒
        var width = Math.Max(1, (Int32)Math.Ceiling(Math.Abs(srcWidth * cos) + Math.Abs(srcHeight * sin)));
        var height = Math.Max(1, (Int32)Math.Ceiling(Math.Abs(srcWidth * sin) + Math.Abs(srcHeight * cos)));
        var targetCenterX = width * 0.5;
        var targetCenterY = height * 0.5;

        var format = source.Format;
        var bytes = format.GetBytesPerPixel();
        var result = new ImageFrame(width, height, format);
        var dstStride = result.Stride;

        void RotateRow(Int32 dy)
        {
            var src = source.GetPixelSpan();
            var dst = result.GetPixelSpan();
            var row = dy * dstStride;
            var ny = dy + 0.5 - targetCenterY;
            for (var dx = 0; dx < width; dx++)
            {
                var nx = dx + 0.5 - targetCenterX;

                // 反向旋转到源坐标（像素中心对齐）
                var sx = nx * cos + ny * sin + centerX - 0.5;
                var sy = -nx * sin + ny * cos + centerY - 0.5;

                if (sx < -0.5 || sy < -0.5 || sx > srcWidth - 0.5 || sy > srcHeight - 0.5)
                {
                    ImagePixels.Write(dst, row + dx * bytes, format, background.R, background.G, background.B, background.A);
                    continue;
                }

                var x0 = (Int32)Math.Floor(sx);
                var y0 = (Int32)Math.Floor(sy);
                var wx = sx - x0;
                var wy = sy - y0;
                var x1 = Math.Min(x0 + 1, srcWidth - 1);
                var y1 = Math.Min(y0 + 1, srcHeight - 1);
                if (x0 < 0) x0 = 0;
                if (y0 < 0) y0 = 0;

                ImagePixels.Read(src, y0 * source.Stride + x0 * bytes, format, out var r00, out var g00, out var b00, out var a00);
                ImagePixels.Read(src, y0 * source.Stride + x1 * bytes, format, out var r10, out var g10, out var b10, out var a10);
                ImagePixels.Read(src, y1 * source.Stride + x0 * bytes, format, out var r01, out var g01, out var b01, out var a01);
                ImagePixels.Read(src, y1 * source.Stride + x1 * bytes, format, out var r11, out var g11, out var b11, out var a11);

                var r = Interpolate(Interpolate(r00, r10, wx), Interpolate(r01, r11, wx), wy);
                var g = Interpolate(Interpolate(g00, g10, wx), Interpolate(g01, g11, wx), wy);
                var b = Interpolate(Interpolate(b00, b10, wx), Interpolate(b01, b11, wx), wy);
                var a = Interpolate(Interpolate(a00, a10, wx), Interpolate(a01, a11, wx), wy);

                ImagePixels.Write(dst, row + dx * bytes, format, r, g, b, a);
            }
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, RotateRow);
        else
            for (var dy = 0; dy < height; dy++) RotateRow(dy);

        return result;
    }
    #endregion

    #region 色彩调整
    /// <summary>伽马校正</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="gamma">伽马值，必须大于 0；小于 1 提亮，大于 1 压暗</param>
    /// <returns>校正后的新图像帧，像素格式与源一致</returns>
    public static ImageFrame AdjustGamma(ImageFrame source, Double gamma)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (Double.IsNaN(gamma) || gamma <= 0) throw new ArgumentOutOfRangeException(nameof(gamma), gamma, "Gamma must be greater than zero");

        var table = new Byte[256];
        for (var i = 0; i < 256; i++)
        {
            var value = Math.Pow(i / 255d, gamma) * 255;
            table[i] = value >= 255 ? (Byte)255 : (Byte)(value + 0.5);
        }

        return ApplyLut(source, table, table, table);
    }

    /// <summary>饱和度调整</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="factor">饱和度系数，0 为灰度，1 为原图，大于 1 增强</param>
    /// <returns>调整后的新图像帧，像素格式与源一致，Alpha 通道不变</returns>
    public static ImageFrame AdjustSaturation(ImageFrame source, Double factor)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (Double.IsNaN(factor) || factor < 0 || factor > 10)
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "Saturation factor must be between 0 and 10");

        var format = source.Format;
        var bytes = format.GetBytesPerPixel();
        var result = new ImageFrame(source.Width, source.Height, format);
        var srcStride = source.Stride;
        var dstStride = result.Stride;

        void AdjustRow(Int32 y)
        {
            var src = source.GetPixelSpan();
            var dst = result.GetPixelSpan();
            var row = y * srcStride;
            var target = y * dstStride;
            for (var x = 0; x < source.Width; x++)
            {
                ImagePixels.Read(src, row + x * bytes, format, out var r, out var g, out var b, out var a);
                var gray = ImagePixels.ToGray(r, g, b);

                ImagePixels.Write(dst, target + x * bytes, format,
                    ToByteEx(gray + (r - gray) * factor),
                    ToByteEx(gray + (g - gray) * factor),
                    ToByteEx(gray + (b - gray) * factor),
                    a);
            }
        }

        if (UseParallel(source.Width, source.Height))
            Parallel.For(0, source.Height, AdjustRow);
        else
            for (var y = 0; y < source.Height; y++) AdjustRow(y);

        return result;
    }

    /// <summary>逐通道增益</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="red">红色通道增益，1 表示不变</param>
    /// <param name="green">绿色通道增益，1 表示不变</param>
    /// <param name="blue">蓝色通道增益，1 表示不变</param>
    /// <returns>调整后的新图像帧，像素格式与源一致，Alpha 通道不变</returns>
    public static ImageFrame AdjustChannels(ImageFrame source, Double red, Double green, Double blue)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (Double.IsNaN(red) || red < 0 || red > 10) throw new ArgumentOutOfRangeException(nameof(red), red, "Red gain must be between 0 and 10");
        if (Double.IsNaN(green) || green < 0 || green > 10) throw new ArgumentOutOfRangeException(nameof(green), green, "Green gain must be between 0 and 10");
        if (Double.IsNaN(blue) || blue < 0 || blue > 10) throw new ArgumentOutOfRangeException(nameof(blue), blue, "Blue gain must be between 0 and 10");

        var tableR = new Byte[256];
        var tableG = new Byte[256];
        var tableB = new Byte[256];
        for (var i = 0; i < 256; i++)
        {
            tableR[i] = ToByteEx(i * red);
            tableG[i] = ToByteEx(i * green);
            tableB[i] = ToByteEx(i * blue);
        }

        return ApplyLut(source, tableR, tableG, tableB);
    }

    private static Byte ToByteEx(Double value) => value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);

    /// <summary>Catmull-Rom 三次插值权重</summary>
    private static Double CubicWeight(Double x)
    {
        x = Math.Abs(x);
        if (x <= 1) return 1.5 * x * x * x - 2.5 * x * x + 1;
        if (x < 2) return -0.5 * x * x * x + 2.5 * x * x - 4 * x + 2;

        return 0;
    }

    /// <summary>双三次缩放：4×4 邻域加权，边界按边缘像素钳位</summary>
    private static ImageFrame ResizeBicubic(ImageFrame source, Int32 width, Int32 height)
    {
        var format = source.Format;
        var bytes = format.GetBytesPerPixel();
        var srcWidth = source.Width;
        var srcHeight = source.Height;
        var result = new ImageFrame(width, height, format);
        var srcStride = source.Stride;
        var dstStride = result.Stride;

        var scaleX = (Double)srcWidth / width;
        var scaleY = (Double)srcHeight / height;

        void ResizeRow(Int32 y)
        {
            var src = source.GetPixelSpan();
            var dst = result.GetPixelSpan();
            var weightsX = new Double[4];
            var weightsY = new Double[4];
            var sy = (y + 0.5) * scaleY - 0.5;
            var baseY = (Int32)Math.Floor(sy);
            for (var i = 0; i < 4; i++) weightsY[i] = CubicWeight(sy - (baseY - 1 + i));

            var row = y * dstStride;
            for (var x = 0; x < width; x++)
            {
                var sx = (x + 0.5) * scaleX - 0.5;
                var baseX = (Int32)Math.Floor(sx);
                for (var i = 0; i < 4; i++) weightsX[i] = CubicWeight(sx - (baseX - 1 + i));

                var r = 0d;
                var g = 0d;
                var b = 0d;
                var a = 0d;
                var total = 0d;
                for (var ky = 0; ky < 4; ky++)
                {
                    var py = baseY - 1 + ky;
                    if (py < 0) py = 0;
                    else if (py >= srcHeight) py = srcHeight - 1;

                    for (var kx = 0; kx < 4; kx++)
                    {
                        var px = baseX - 1 + kx;
                        if (px < 0) px = 0;
                        else if (px >= srcWidth) px = srcWidth - 1;

                        var weight = weightsX[kx] * weightsY[ky];
                        ImagePixels.Read(src, py * srcStride + px * bytes, format, out var sr, out var sg, out var sb, out var sa);
                        r += sr * weight;
                        g += sg * weight;
                        b += sb * weight;
                        a += sa * weight;
                        total += weight;
                    }
                }

                if (total <= 0) total = 1;
                ImagePixels.Write(dst, row + x * bytes, format, ToByteEx(r / total), ToByteEx(g / total), ToByteEx(b / total), ToByteEx(a / total));
            }
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, ResizeRow);
        else
            for (var y = 0; y < height; y++) ResizeRow(y);

        return result;
    }

    /// <summary>面积平均缩放：按源像素覆盖比例累加，放大时退化为双线性</summary>
    private static ImageFrame ResizeArea(ImageFrame source, Int32 width, Int32 height)
    {
        if (width >= source.Width || height >= source.Height) return Resize(source, width, height, ImageResizeMode.Bilinear);

        var format = source.Format;
        var bytes = format.GetBytesPerPixel();
        var srcWidth = source.Width;
        var srcHeight = source.Height;
        var srcStride = source.Stride;
        var result = new ImageFrame(width, height, format);
        var dstStride = result.Stride;

        var scaleX = (Double)srcWidth / width;
        var scaleY = (Double)srcHeight / height;

        void ResizeRow(Int32 y)
        {
            var src = source.GetPixelSpan();
            var dst = result.GetPixelSpan();
            var y0 = y * scaleY;
            var y1 = Math.Min(srcHeight, (y + 1) * scaleY);
            var row = y * dstStride;
            for (var x = 0; x < width; x++)
            {
                var x0 = x * scaleX;
                var x1 = Math.Min(srcWidth, (x + 1) * scaleX);

                var r = 0d;
                var g = 0d;
                var b = 0d;
                var a = 0d;
                var total = 0d;
                for (var py = (Int32)y0; py < (Int32)Math.Ceiling(y1); py++)
                {
                    var overlapY = Math.Min(y1, py + 1) - Math.Max(y0, py);
                    if (overlapY <= 0) continue;

                    for (var px = (Int32)x0; px < (Int32)Math.Ceiling(x1); px++)
                    {
                        var overlapX = Math.Min(x1, px + 1) - Math.Max(x0, px);
                        if (overlapX <= 0) continue;

                        var weight = overlapX * overlapY;
                        ImagePixels.Read(src, py * srcStride + px * bytes, format, out var sr, out var sg, out var sb, out var sa);
                        r += sr * weight;
                        g += sg * weight;
                        b += sb * weight;
                        a += sa * weight;
                        total += weight;
                    }
                }

                if (total <= 0) total = 1;
                ImagePixels.Write(dst, row + x * bytes, format, ToByteEx(r / total), ToByteEx(g / total), ToByteEx(b / total), ToByteEx(a / total));
            }
        }

        if (UseParallel(width, height))
            Parallel.For(0, height, ResizeRow);
        else
            for (var y = 0; y < height; y++) ResizeRow(y);

        return result;
    }
    #endregion
}

/// <summary>画布扩展填充方式</summary>
public enum ImagePaddingMode
{
    /// <summary>用常量色填充扩展区域</summary>
    Constant = 0,

    /// <summary>复制最近的边缘像素，适合无缝延展</summary>
    Edge = 1,
}
