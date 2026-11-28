using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Drawing;

/// <summary>曲线、多边形与渐变填充</summary>
/// <remarks>
/// 与 <see cref="ImageCanvas"/> 的直线/矩形一致，超出画布的部分自动裁剪，32 位格式按 Alpha 混合。
/// 圆与椭圆用整数中点算法描边，填充走扫描线；多边形填充使用奇偶规则。
/// </remarks>
public sealed partial class ImageCanvas
{
    #region 圆与椭圆
    /// <summary>绘制圆边框</summary>
    /// <param name="centerX">圆心 X 坐标</param>
    /// <param name="centerY">圆心 Y 坐标</param>
    /// <param name="radius">半径（像素），小于 0 时忽略</param>
    /// <param name="color">颜色</param>
    public void DrawCircle(Int32 centerX, Int32 centerY, Int32 radius, ImageColor color)
    {
        if (radius < 0) return;
        if (radius == 0)
        {
            SetPixel(centerX, centerY, color);
            return;
        }

        var x = radius;
        var y = 0;
        var err = 1 - radius;
        while (x >= y)
        {
            PlotCircle(centerX, centerY, x, y, color);
            y++;
            if (err < 0)
                err += 2 * y + 1;
            else
            {
                x--;
                err += 2 * (y - x) + 1;
            }
        }
    }

    /// <summary>填充圆</summary>
    /// <param name="centerX">圆心 X 坐标</param>
    /// <param name="centerY">圆心 Y 坐标</param>
    /// <param name="radius">半径（像素），小于 0 时忽略</param>
    /// <param name="color">颜色，32 位格式按 Alpha 混合</param>
    public void FillCircle(Int32 centerX, Int32 centerY, Int32 radius, ImageColor color)
    {
        if (radius < 0) return;

        var pixels = Frame.GetPixelSpan();
        var top = Math.Max(0, centerY - radius);
        var bottom = Math.Min(Height - 1, centerY + radius);
        var radiusSquared = (Int64)radius * radius;

        for (var py = top; py <= bottom; py++)
        {
            var dy = py - centerY;
            var remain = radiusSquared - (Int64)dy * dy;
            if (remain < 0) continue;

            var span = (Int32)Math.Sqrt(remain);
            var left = Math.Max(0, centerX - span);
            var right = Math.Min(Width - 1, centerX + span);
            for (var px = left; px <= right; px++) SetPixel(pixels, px, py, color);
        }
    }

    /// <summary>绘制椭圆边框</summary>
    /// <param name="centerX">中心 X 坐标</param>
    /// <param name="centerY">中心 Y 坐标</param>
    /// <param name="radiusX">水平半径（像素）</param>
    /// <param name="radiusY">垂直半径（像素）</param>
    /// <param name="color">颜色</param>
    public void DrawEllipse(Int32 centerX, Int32 centerY, Int32 radiusX, Int32 radiusY, ImageColor color)
    {
        if (radiusX < 0 || radiusY < 0) return;
        if (radiusX == 0) DrawLine(centerX, centerY - radiusY, centerX, centerY + radiusY, color);
        else if (radiusY == 0) DrawLine(centerX - radiusX, centerY, centerX + radiusX, centerY, color);
        else if (radiusX == radiusY) DrawCircle(centerX, centerY, radiusX, color);
        else
        {
            // 参数化描边，步长按最大半径换算成弧长；取 4 的倍数保证上下左右四个端点被精确采样
            var steps = Math.Max(8, (Int32)(2 * Math.PI * Math.Max(radiusX, radiusY)));
            steps = (steps + 3) / 4 * 4;
            for (var i = 0; i < steps; i++)
            {
                var angle = 2 * Math.PI * i / steps;
                var x = centerX + (Int32)Math.Round(radiusX * Math.Cos(angle));
                var y = centerY + (Int32)Math.Round(radiusY * Math.Sin(angle));
                SetPixel(x, y, color);
            }
        }
    }

    /// <summary>填充椭圆</summary>
    /// <param name="centerX">中心 X 坐标</param>
    /// <param name="centerY">中心 Y 坐标</param>
    /// <param name="radiusX">水平半径（像素），必须大于 0</param>
    /// <param name="radiusY">垂直半径（像素），必须大于 0</param>
    /// <param name="color">颜色，32 位格式按 Alpha 混合</param>
    public void FillEllipse(Int32 centerX, Int32 centerY, Int32 radiusX, Int32 radiusY, ImageColor color)
    {
        if (radiusX <= 0 || radiusY <= 0) return;

        var pixels = Frame.GetPixelSpan();
        var top = Math.Max(0, centerY - radiusY);
        var bottom = Math.Min(Height - 1, centerY + radiusY);
        var rx = radiusX * (Double)radiusX;
        var ry = radiusY * (Double)radiusY;

        for (var py = top; py <= bottom; py++)
        {
            var dy = py - centerY;
            var remain = 1 - dy * dy / ry;
            if (remain < 0) continue;

            var span = (Int32)Math.Sqrt(remain * rx);
            var left = Math.Max(0, centerX - span);
            var right = Math.Min(Width - 1, centerX + span);
            for (var px = left; px <= right; px++) SetPixel(pixels, px, py, color);
        }
    }

    private void PlotCircle(Int32 centerX, Int32 centerY, Int32 x, Int32 y, ImageColor color)
    {
        SetPixel(centerX + x, centerY + y, color);
        SetPixel(centerX - x, centerY + y, color);
        SetPixel(centerX + x, centerY - y, color);
        SetPixel(centerX - x, centerY - y, color);
        SetPixel(centerX + y, centerY + x, color);
        SetPixel(centerX - y, centerY + x, color);
        SetPixel(centerX + y, centerY - x, color);
        SetPixel(centerX - y, centerY - x, color);
    }
    #endregion

    #region 多边形
    /// <summary>绘制多边形边框</summary>
    /// <param name="points">顶点坐标，按顺序依次连线并闭合，长度小于 2 时忽略</param>
    /// <param name="color">颜色</param>
    public void DrawPolygon(ImagePoint[] points, ImageColor color)
    {
        if (points == null) throw new ArgumentNullException(nameof(points));
        if (points.Length < 2) return;

        for (var i = 0; i < points.Length; i++)
        {
            var next = (i + 1) % points.Length;
            DrawLine(points[i].X, points[i].Y, points[next].X, points[next].Y, color);
        }
    }

    /// <summary>填充多边形</summary>
    /// <param name="points">顶点坐标，长度小于 3 时忽略</param>
    /// <param name="color">颜色，32 位格式按 Alpha 混合</param>
    /// <remarks>扫描线 + 奇偶规则，支持凹多边形；自相交区域按奇偶翻转。</remarks>
    public void FillPolygon(ImagePoint[] points, ImageColor color)
    {
        if (points == null) throw new ArgumentNullException(nameof(points));
        if (points.Length < 3) return;

        var minY = Int32.MaxValue;
        var maxY = Int32.MinValue;
        foreach (var point in points)
        {
            if (point.Y < minY) minY = point.Y;
            if (point.Y > maxY) maxY = point.Y;
        }

        var top = Math.Max(0, minY);
        var bottom = Math.Min(Height - 1, maxY);
        if (top > bottom) return;

        var pixels = Frame.GetPixelSpan();
        var intersections = new Double[points.Length];
        for (var py = top; py <= bottom; py++)
        {
            var count = 0;
            var scanY = py + 0.5;
            for (var i = 0; i < points.Length; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Length];
                if (a.Y == b.Y) continue;
                if (scanY < Math.Min(a.Y, b.Y) || scanY >= Math.Max(a.Y, b.Y)) continue;

                var ratio = (scanY - a.Y) / (b.Y - a.Y);
                intersections[count++] = a.X + ratio * (b.X - a.X);
            }

            if (count < 2) continue;
            Array.Sort(intersections, 0, count);

            for (var i = 0; i + 1 < count; i += 2)
            {
                var left = (Int32)Math.Ceiling(Math.Max(0, intersections[i]));
                var right = (Int32)Math.Floor(Math.Min(Width - 1, intersections[i + 1]));
                for (var px = left; px <= right; px++) SetPixel(pixels, px, py, color);
            }
        }
    }
    #endregion

    #region 图像绘制
    /// <summary>把源图像缩放绘制到画布上</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="x">目标左上角 X 坐标</param>
    /// <param name="y">目标左上角 Y 坐标</param>
    /// <param name="width">目标宽度（像素），必须大于 0</param>
    /// <param name="height">目标高度（像素），必须大于 0</param>
    /// <remarks>双线性采样，格式不同时先转换为画布格式；受裁剪区域与蒙版约束。</remarks>
    public void DrawImage(ImageFrame source, Int32 x, Int32 y, Int32 width, Int32 height)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive");

        var frame = source.Format == Frame.Format ? source : ImageProcessor.Convert(source, Frame.Format);
        var pixels = Frame.GetPixelSpan();
        var bytes = _bytesPerPixel;
        var scaleX = (Double)frame.Width / width;
        var scaleY = (Double)frame.Height / height;

        for (var dy = 0; dy < height; dy++)
        {
            var ty = y + dy;
            if (ty < 0 || ty >= Height) continue;

            var sy = (dy + 0.5) * scaleY - 0.5;
            var y0 = Math.Max(0, (Int32)Math.Floor(sy));
            var y1 = Math.Min(frame.Height - 1, y0 + 1);
            var wy = Math.Max(0, sy - y0);

            for (var dx = 0; dx < width; dx++)
            {
                var tx = x + dx;
                if (tx < 0 || tx >= Width) continue;

                var sx = (dx + 0.5) * scaleX - 0.5;
                var x0 = Math.Max(0, (Int32)Math.Floor(sx));
                var x1 = Math.Min(frame.Width - 1, x0 + 1);
                var wx = Math.Max(0, sx - x0);

                ImagePixels.Read(frame.GetPixelSpan(), y0 * frame.Stride + x0 * bytes, frame.Format, out var r00, out var g00, out var b00, out var a00);
                ImagePixels.Read(frame.GetPixelSpan(), y0 * frame.Stride + x1 * bytes, frame.Format, out var r10, out var g10, out var b10, out var a10);
                ImagePixels.Read(frame.GetPixelSpan(), y1 * frame.Stride + x0 * bytes, frame.Format, out var r01, out var g01, out var b01, out var a01);
                ImagePixels.Read(frame.GetPixelSpan(), y1 * frame.Stride + x1 * bytes, frame.Format, out var r11, out var g11, out var b11, out var a11);

                SetPixel(pixels, tx, ty, new ImageColor(
                    Mix(r00, r10, r01, r11, wx, wy),
                    Mix(g00, g10, g01, g11, wx, wy),
                    Mix(b00, b10, b01, b11, wx, wy),
                    Mix(a00, a10, a01, a11, wx, wy)));
            }
        }
    }

    /// <summary>把源图像指定区域绘制到画布</summary>
    /// <param name="source">源图像帧</param>
    /// <param name="sourceX">源区域左上角 X 坐标</param>
    /// <param name="sourceY">源区域左上角 Y 坐标</param>
    /// <param name="sourceWidth">源区域宽度</param>
    /// <param name="sourceHeight">源区域高度</param>
    /// <param name="x">目标左上角 X 坐标</param>
    /// <param name="y">目标左上角 Y 坐标</param>
    /// <remarks>区域超出源图时自动裁剪；按逐像素拷贝绘制，不做缩放。</remarks>
    public void DrawImage(ImageFrame source, Int32 sourceX, Int32 sourceY, Int32 sourceWidth, Int32 sourceHeight, Int32 x, Int32 y)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));

        var left = Math.Max(0, sourceX);
        var top = Math.Max(0, sourceY);
        var right = Math.Min(source.Width, sourceX + sourceWidth);
        var bottom = Math.Min(source.Height, sourceY + sourceHeight);
        if (right <= left || bottom <= top) return;

        var frame = source.Format == Frame.Format ? source : ImageProcessor.Convert(source, Frame.Format);
        var pixels = Frame.GetPixelSpan();
        var srcPixels = frame.GetPixelSpan();
        var bytes = _bytesPerPixel;

        for (var sy = top; sy < bottom; sy++)
        {
            var ty = y + sy - top;
            if (ty < 0 || ty >= Height) continue;

            for (var sx = left; sx < right; sx++)
            {
                var tx = x + sx - left;
                if (tx < 0 || tx >= Width) continue;

                ImagePixels.Read(srcPixels, sy * frame.Stride + sx * bytes, frame.Format, out var r, out var g, out var b, out var a);
                SetPixel(pixels, tx, ty, new ImageColor(r, g, b, a));
            }
        }
    }

    private static Byte Mix(Byte v00, Byte v10, Byte v01, Byte v11, Double wx, Double wy)
    {
        var top = v00 + (v10 - v00) * wx;
        var bottom = v01 + (v11 - v01) * wx;
        var value = top + (bottom - top) * wy;

        return value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);
    }
    #endregion

    #region 渐变
    /// <summary>线性渐变填充</summary>
    /// <param name="x">矩形左上角 X 坐标</param>
    /// <param name="y">矩形左上角 Y 坐标</param>
    /// <param name="width">宽度，小于等于 0 时忽略</param>
    /// <param name="height">高度，小于等于 0 时忽略</param>
    /// <param name="stops">色标，至少 1 个，按 Offset 升序</param>
    /// <param name="vertical">为 true 时沿垂直方向渐变，否则沿水平方向</param>
    public void FillLinearGradient(Int32 x, Int32 y, Int32 width, Int32 height, ImageGradientStop[] stops, Boolean vertical = false)
    {
        if (stops == null) throw new ArgumentNullException(nameof(stops));
        if (stops.Length == 0) throw new ArgumentException("At least one gradient stop is required", nameof(stops));
        if (width <= 0 || height <= 0) return;

        var pixels = Frame.GetPixelSpan();
        var length = vertical ? height : width;
        if (length <= 0) return;

        var left = Math.Max(x, 0);
        var top = Math.Max(y, 0);
        var right = Math.Min((Int32)Math.Min((Int64)x + width, Int32.MaxValue), Width);
        var bottom = Math.Min((Int32)Math.Min((Int64)y + height, Int32.MaxValue), Height);

        for (var py = top; py < bottom; py++)
        {
            for (var px = left; px < right; px++)
            {
                var position = vertical ? (py - y + 0.5) / height : (px - x + 0.5) / width;
                SetPixel(pixels, px, py, SampleGradient(stops, position));
            }
        }
    }

    /// <summary>线性渐变填充（两色便捷版）</summary>
    /// <param name="x">矩形左上角 X 坐标</param>
    /// <param name="y">矩形左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="start">起点颜色</param>
    /// <param name="end">终点颜色</param>
    /// <param name="vertical">为 true 时沿垂直方向渐变</param>
    public void FillLinearGradient(Int32 x, Int32 y, Int32 width, Int32 height, ImageColor start, ImageColor end, Boolean vertical = false) =>
        FillLinearGradient(x, y, width, height, [new ImageGradientStop(0, start), new ImageGradientStop(1, end)], vertical);

    /// <summary>径向渐变填充</summary>
    /// <param name="centerX">圆心 X 坐标</param>
    /// <param name="centerY">圆心 Y 坐标</param>
    /// <param name="radius">半径（像素），必须大于 0</param>
    /// <param name="stops">色标，至少 1 个，Offset 0 为圆心、1 为半径处</param>
    public void FillRadialGradient(Int32 centerX, Int32 centerY, Int32 radius, ImageGradientStop[] stops)
    {
        if (stops == null) throw new ArgumentNullException(nameof(stops));
        if (stops.Length == 0) throw new ArgumentException("At least one gradient stop is required", nameof(stops));
        if (radius <= 0) return;

        var pixels = Frame.GetPixelSpan();
        var top = Math.Max(0, centerY - radius);
        var bottom = Math.Min(Height - 1, centerY + radius);
        var left = Math.Max(0, centerX - radius);
        var right = Math.Min(Width - 1, centerX + radius);
        var radiusSquared = (Double)radius * radius;

        for (var py = top; py <= bottom; py++)
        {
            var dy = py - centerY;
            for (var px = left; px <= right; px++)
            {
                var dx = px - centerX;
                var distance = Math.Sqrt((dx * dx + dy * dy) / radiusSquared);
                if (distance > 1) continue;

                SetPixel(pixels, px, py, SampleGradient(stops, distance));
            }
        }
    }

    /// <summary>径向渐变填充（两色便捷版）</summary>
    /// <param name="centerX">圆心 X 坐标</param>
    /// <param name="centerY">圆心 Y 坐标</param>
    /// <param name="radius">半径（像素）</param>
    /// <param name="inner">圆心颜色</param>
    /// <param name="outer">边缘颜色</param>
    public void FillRadialGradient(Int32 centerX, Int32 centerY, Int32 radius, ImageColor inner, ImageColor outer) =>
        FillRadialGradient(centerX, centerY, radius, [new ImageGradientStop(0, inner), new ImageGradientStop(1, outer)]);

    private static ImageColor SampleGradient(ImageGradientStop[] stops, Double position)
    {
        if (position <= stops[0].Offset) return stops[0].Color;
        var last = stops.Length - 1;
        if (position >= stops[last].Offset) return stops[last].Color;

        for (var i = 0; i < last; i++)
        {
            var start = stops[i];
            var end = stops[i + 1];
            if (position < start.Offset || position > end.Offset) continue;

            var span = end.Offset - start.Offset;
            var ratio = span <= 0 ? 0 : (position - start.Offset) / span;

            return ImageColor.FromArgb(
                Lerp(start.Color.A, end.Color.A, ratio),
                Lerp(start.Color.R, end.Color.R, ratio),
                Lerp(start.Color.G, end.Color.G, ratio),
                Lerp(start.Color.B, end.Color.B, ratio));
        }

        return stops[last].Color;
    }

    private static Byte Lerp(Byte start, Byte end, Double ratio)
    {
        var value = start + (end - start) * ratio;

        return value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);
    }
    #endregion
}

/// <summary>渐变颜色停靠点</summary>
public readonly struct ImageGradientStop
{
    /// <summary>位置，0 表示渐变起点，1 表示终点</summary>
    public Double Offset { get; }

    /// <summary>该位置的颜色</summary>
    public ImageColor Color { get; }

    /// <summary>创建颜色停靠点</summary>
    /// <param name="offset">位置（0~1）</param>
    /// <param name="color">颜色</param>
    public ImageGradientStop(Double offset, ImageColor color)
    {
        Offset = offset;
        Color = color;
    }
}

/// <summary>二维整数坐标点</summary>
public readonly struct ImagePoint : IEquatable<ImagePoint>
{
    /// <summary>X 坐标</summary>
    public Int32 X { get; }

    /// <summary>Y 坐标</summary>
    public Int32 Y { get; }

    /// <summary>创建坐标点</summary>
    /// <param name="x">X 坐标</param>
    /// <param name="y">Y 坐标</param>
    public ImagePoint(Int32 x, Int32 y)
    {
        X = x;
        Y = y;
    }

    /// <summary>判断坐标是否相同</summary>
    /// <param name="other">另一个坐标点</param>
    public Boolean Equals(ImagePoint other) => X == other.X && Y == other.Y;

    /// <inheritdoc/>
    public override Boolean Equals(Object obj) => obj is ImagePoint other && Equals(other);

    /// <inheritdoc/>
    public override Int32 GetHashCode() => (X << 16) ^ Y;

    /// <inheritdoc/>
    public override String ToString() => $"({X}, {Y})";
}
