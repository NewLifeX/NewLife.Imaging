using NewLife.Imaging.Processing;

namespace NewLife.Imaging.Drawing;

/// <summary>抗锯齿绘制</summary>
/// <remarks>
/// 线条使用 Xiaolin Wu 算法的覆盖率混合，圆按到圆周的距离做 1 像素羽化。
/// 覆盖率会乘到颜色 Alpha 上：32 位格式做 Alpha 混合，24 位与灰阶格式按覆盖率与目标像素插值。
/// </remarks>
public sealed partial class ImageCanvas
{
    #region 抗锯齿线条
    /// <summary>绘制抗锯齿直线</summary>
    /// <param name="x0">起点 X 坐标</param>
    /// <param name="y0">起点 Y 坐标</param>
    /// <param name="x1">终点 X 坐标</param>
    /// <param name="y1">终点 Y 坐标</param>
    /// <param name="color">颜色</param>
    public void DrawLineAntiAliased(Int32 x0, Int32 y0, Int32 x1, Int32 y1, ImageColor color)
    {
        // 斜率过陡时交换 x/y，让驱动轴取较长的一侧
        if (Math.Abs(y1 - y0) > Math.Abs(x1 - x0))
        {
            if (y0 > y1)
            {
                (x0, x1) = (x1, x0);
                (y0, y1) = (y1, y0);
            }

            DrawWuLine(y0, x0, y1, x1, color, true);
            return;
        }

        if (x0 > x1)
        {
            (x0, x1) = (x1, x0);
            (y0, y1) = (y1, y0);
        }

        DrawWuLine(x0, y0, x1, y1, color, false);
    }

    /// <summary>Wu 抗锯齿线：沿驱动轴逐列推进，按小数部分给相邻两像素分配覆盖率</summary>
    /// <param name="driver0">驱动轴起点</param>
    /// <param name="compute0">计算轴起点</param>
    /// <param name="driver1">驱动轴终点</param>
    /// <param name="compute1">计算轴终点</param>
    /// <param name="color">颜色</param>
    /// <param name="steep">驱动轴是否为 Y 轴</param>
    private void DrawWuLine(Int32 driver0, Int32 compute0, Int32 driver1, Int32 compute1, ImageColor color, Boolean steep)
    {
        var length = driver1 - driver0;
        if (length <= 0)
        {
            PlotCoverage(steep ? compute0 : driver0, steep ? driver0 : compute0, color, 1);

            return;
        }

        var gradient = (Double)(compute1 - compute0) / length;
        var value = (Double)compute0;

        for (var driver = driver0; driver <= driver1; driver++)
        {
            var basis = (Int32)Math.Floor(value);
            var fraction = value - basis;

            PlotCoverage(steep ? basis : driver, steep ? driver : basis, color, 1 - fraction);
            PlotCoverage(steep ? basis + 1 : driver, steep ? driver : basis + 1, color, fraction);

            value += gradient;
        }
    }
    #endregion

    #region 抗锯齿圆与多边形
    /// <summary>绘制抗锯齿圆</summary>
    /// <param name="centerX">圆心 X 坐标</param>
    /// <param name="centerY">圆心 Y 坐标</param>
    /// <param name="radius">半径（像素），必须大于 0</param>
    /// <param name="color">颜色</param>
    /// <remarks>按像素中心到圆周的距离做线性覆盖，边缘过渡 1 像素。</remarks>
    public void DrawCircleAntiAliased(Int32 centerX, Int32 centerY, Int32 radius, ImageColor color)
    {
        if (radius <= 0) return;

        var outer = radius + 1;
        var top = Math.Max(0, centerY - outer);
        var bottom = Math.Min(Height - 1, centerY + outer);
        var left = Math.Max(0, centerX - outer);
        var right = Math.Min(Width - 1, centerX + outer);

        for (var py = top; py <= bottom; py++)
        {
            var dy = py + 0.5 - centerY;
            for (var px = left; px <= right; px++)
            {
                var dx = px + 0.5 - centerX;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                var coverage = 1 - Math.Abs(distance - radius);
                if (coverage <= 0) continue;

                PlotCoverage(px, py, color, Math.Min(1, coverage));
            }
        }
    }

    /// <summary>绘制抗锯齿多边形边框</summary>
    /// <param name="points">顶点坐标，长度小于 2 时忽略</param>
    /// <param name="color">颜色</param>
    public void DrawPolygonAntiAliased(ImagePoint[] points, ImageColor color)
    {
        if (points == null) throw new ArgumentNullException(nameof(points));
        if (points.Length < 2) return;

        for (var i = 0; i < points.Length; i++)
        {
            var next = (i + 1) % points.Length;
            DrawLineAntiAliased(points[i].X, points[i].Y, points[next].X, points[next].Y, color);
        }
    }
    #endregion

    #region 辅助
    /// <summary>按覆盖率混合一个像素，受裁剪区与蒙版约束</summary>
    private void PlotCoverage(Int32 x, Int32 y, ImageColor color, Double coverage)
    {
        if (coverage <= 0) return;

        var frame = Frame;
        if ((UInt32)x >= (UInt32)frame.Width || (UInt32)y >= (UInt32)frame.Height) return;
        if (!InClip(x, y)) return;

        var pixels = frame.GetPixelSpan();
        var offset = y * frame.Stride + x * _bytesPerPixel;
        var format = frame.Format;

        if (format == PixelFormat.Rgba32 || format == PixelFormat.Bgra32)
        {
            var alpha = coverage >= 1 ? color.A : (Byte)(color.A * coverage);
            alpha = ApplyMask(x, y, alpha);
            if (alpha == 0) return;

            ImagePixels.Blend(pixels, offset, format, color.R, color.G, color.B, alpha);
            return;
        }

        // 无 Alpha 通道：按覆盖率与目标像素插值
        var maskCoverage = _mask == null ? coverage : coverage * _mask.GetPixelSpan()[y * _mask.Stride + x] / 255.0;
        if (maskCoverage <= 0) return;
        if (maskCoverage > 1) maskCoverage = 1;

        ImagePixels.Read(pixels, offset, format, out var dr, out var dg, out var db, out _);
        ImagePixels.Write(pixels, offset, format,
            MixColor(dr, color.R, maskCoverage),
            MixColor(dg, color.G, maskCoverage),
            MixColor(db, color.B, maskCoverage),
            (Byte)255);
    }

    private static Byte MixColor(Byte from, Byte to, Double coverage)
    {
        var value = from + (to - from) * coverage;

        return value <= 0 ? (Byte)0 : value >= 255 ? (Byte)255 : (Byte)(value + 0.5);
    }
    #endregion
}
