namespace NewLife.Imaging.Drawing;

/// <summary>画布矢量路径填充与折线描边</summary>
/// <remarks>
/// 路径先按容差折线化，再用扫描线求交计算覆盖率，支持非零与奇偶两种填充规则。
/// 纵向每个像素取 4 条子扫描线，横向按精确覆盖长度累加，因此斜边与曲边有抗锯齿效果。
/// 填充结果受裁剪区与蒙版约束，颜色按现有 Alpha 规则混合。
/// </remarks>
public sealed partial class ImageCanvas
{
    #region 路径填充
    /// <summary>用纯色填充闭合路径</summary>
    /// <param name="path">路径</param>
    /// <param name="color">填充颜色</param>
    /// <param name="fillRule">填充规则，默认非零</param>
    public void FillPath(ImagePath path, ImageColor color, ImageFillRule fillRule = ImageFillRule.NonZero) =>
        FillPath(path, ImageMatrix.Identity, color, fillRule);

    /// <summary>用纯色填充变换后的闭合路径</summary>
    /// <param name="path">路径</param>
    /// <param name="transform">仿射变换，先于折线化应用</param>
    /// <param name="color">填充颜色</param>
    /// <param name="fillRule">填充规则，默认非零</param>
    public void FillPath(ImagePath path, ImageMatrix transform, ImageColor color, ImageFillRule fillRule = ImageFillRule.NonZero)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        FillContours(path.FlattenContours(transform), null, false, color, fillRule);
    }

    /// <summary>用线性渐变填充闭合路径</summary>
    /// <param name="path">路径</param>
    /// <param name="stops">色标，至少 1 个，按 Offset 升序</param>
    /// <param name="vertical">为 true 时沿垂直方向渐变，否则沿水平方向</param>
    /// <param name="fillRule">填充规则，默认非零</param>
    public void FillPath(ImagePath path, ImageGradientStop[] stops, Boolean vertical = false, ImageFillRule fillRule = ImageFillRule.NonZero) =>
        FillPath(path, ImageMatrix.Identity, stops, vertical, fillRule);

    /// <summary>用线性渐变填充变换后的闭合路径</summary>
    /// <param name="path">路径</param>
    /// <param name="transform">仿射变换，先于折线化应用</param>
    /// <param name="stops">色标，至少 1 个，按 Offset 升序</param>
    /// <param name="vertical">为 true 时沿垂直方向渐变，否则沿水平方向</param>
    /// <param name="fillRule">填充规则，默认非零</param>
    public void FillPath(ImagePath path, ImageMatrix transform, ImageGradientStop[] stops, Boolean vertical = false, ImageFillRule fillRule = ImageFillRule.NonZero)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (stops == null) throw new ArgumentNullException(nameof(stops));
        if (stops.Length == 0) throw new ArgumentException("At least one gradient stop is required", nameof(stops));

        FillContours(path.FlattenContours(transform), stops, vertical, default, fillRule);
    }
    #endregion

    #region 折线描边
    /// <summary>沿路径绘制抗锯齿折线</summary>
    /// <param name="path">路径</param>
    /// <param name="color">线条颜色</param>
    /// <param name="tolerance">折线化容差（像素）</param>
    /// <remarks>只绘制 1 像素宽度的折线，不做线宽、线帽与拐角处理；每条子路径首尾相连。</remarks>
    public void DrawPath(ImagePath path, ImageColor color, Single tolerance = 0.5f)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        foreach (var contour in path.FlattenContours(tolerance))
        {
            if (contour.Length < 2) continue;

            for (var i = 0; i < contour.Length; i++)
            {
                var start = contour[i];
                var end = contour[(i + 1) % contour.Length];
                DrawLineAntiAliased(
                    (Int32)Math.Round(start.X), (Int32)Math.Round(start.Y),
                    (Int32)Math.Round(end.X), (Int32)Math.Round(end.Y), color);
            }
        }
    }

    /// <summary>绘制二次贝塞尔曲线</summary>
    /// <param name="x0">起点 X 坐标</param>
    /// <param name="y0">起点 Y 坐标</param>
    /// <param name="controlX">控制点 X 坐标</param>
    /// <param name="controlY">控制点 Y 坐标</param>
    /// <param name="x1">终点 X 坐标</param>
    /// <param name="y1">终点 Y 坐标</param>
    /// <param name="color">线条颜色</param>
    /// <param name="tolerance">折线化容差（像素）</param>
    public void DrawBezier(Single x0, Single y0, Single controlX, Single controlY, Single x1, Single y1, ImageColor color, Single tolerance = 0.5f)
    {
        var path = new ImagePath();
        path.MoveTo(x0, y0);
        path.QuadTo(controlX, controlY, x1, y1);

        var points = path.Flatten(tolerance);
        for (var i = 1; i < points.Length; i++)
        {
            DrawLineAntiAliased(
                (Int32)Math.Round(points[i - 1].X), (Int32)Math.Round(points[i - 1].Y),
                (Int32)Math.Round(points[i].X), (Int32)Math.Round(points[i].Y), color);
        }
    }
    #endregion

    #region 填充实现
    private void FillContours(ImagePointF[][] contours, ImageGradientStop[] stops, Boolean vertical, ImageColor color, ImageFillRule fillRule)
    {
        if (contours == null || contours.Length == 0) return;

        var minX = Single.MaxValue;
        var minY = Single.MaxValue;
        var maxX = Single.MinValue;
        var maxY = Single.MinValue;
        foreach (var contour in contours)
        {
            foreach (var point in contour)
            {
                if (point.X < minX) minX = point.X;
                if (point.Y < minY) minY = point.Y;
                if (point.X > maxX) maxX = point.X;
                if (point.Y > maxY) maxY = point.Y;
            }
        }
        if (minX > maxX || minY > maxY) return;

        var gradientLeft = minX;
        var gradientTop = minY;
        var gradientWidth = maxX - minX;
        var gradientHeight = maxY - minY;

        var left = Math.Max(0, (Int32)Math.Floor(minX));
        var top = Math.Max(0, (Int32)Math.Floor(minY));
        var right = Math.Min(Width, (Int32)Math.Ceiling(maxX));
        var bottom = Math.Min(Height, (Int32)Math.Ceiling(maxY));

        var clip = Clip;
        left = Math.Max(left, clip.X);
        top = Math.Max(top, clip.Y);
        right = Math.Min(right, clip.X + clip.Width);
        bottom = Math.Min(bottom, clip.Y + clip.Height);
        if (left >= right || top >= bottom) return;

        var edges = BuildEdges(contours);
        if (edges.Length == 0) return;

        // 按上边界排序，逐行维护活动边表，避免每行扫描全部边
        Array.Sort(edges, static (a, b) => a.MinY.CompareTo(b.MinY));
        var active = new List<PathEdge>(edges.Length);
        var nextEdge = 0;

        const Int32 subSamples = 4;
        var width = right - left;
        var coverage = new Double[width];
        var crossings = new List<Crossing>(16);

        for (var y = top; y < bottom; y++)
        {
            var rowTop = y;
            var rowBottom = y + 1;
            while (nextEdge < edges.Length && edges[nextEdge].MinY < rowBottom) active.Add(edges[nextEdge++]);

            // 移除已经结束的边：就地压缩，避免闭包与多次 RemoveAt
            var writeIndex = 0;
            for (var i = 0; i < active.Count; i++)
            {
                var edge = active[i];
                if (edge.MaxY > rowTop) active[writeIndex++] = edge;
            }
            if (writeIndex < active.Count) active.RemoveRange(writeIndex, active.Count - writeIndex);

            Array.Clear(coverage, 0, width);

            for (var s = 0; s < subSamples; s++)
            {
                var sampleY = y + (s + 0.5) / subSamples;
                crossings.Clear();

                foreach (var edge in active)
                {
                    var inside = edge.Y0 < edge.Y1
                        ? sampleY >= edge.Y0 && sampleY < edge.Y1
                        : sampleY >= edge.Y1 && sampleY < edge.Y0;
                    if (!inside) continue;

                    var ratio = (sampleY - edge.Y0) / (edge.Y1 - edge.Y0);
                    crossings.Add(new Crossing(edge.X0 + ratio * (edge.X1 - edge.X0), edge.Y1 > edge.Y0 ? 1 : -1));
                }
                if (crossings.Count < 2) continue;

                crossings.Sort(static (a, b) => a.X.CompareTo(b.X));

                if (fillRule == ImageFillRule.EvenOdd)
                {
                    for (var i = 0; i + 1 < crossings.Count; i += 2)
                        AddSpan(coverage, left, width, crossings[i].X, crossings[i + 1].X, 1.0 / subSamples);
                }
                else
                {
                    var winding = 0;
                    for (var i = 0; i + 1 < crossings.Count; i++)
                    {
                        winding += crossings[i].Direction;
                        if (winding != 0)
                            AddSpan(coverage, left, width, crossings[i].X, crossings[i + 1].X, 1.0 / subSamples);
                    }
                }
            }

            for (var i = 0; i < width; i++)
            {
                var value = coverage[i];
                if (value <= 0) continue;
                if (value > 1) value = 1;

                var x = left + i;
                var pixelColor = stops == null
                    ? color
                    : SampleGradient(stops, vertical
                        ? (gradientHeight <= 0 ? 0 : (y + 0.5 - gradientTop) / gradientHeight)
                        : (gradientWidth <= 0 ? 0 : (x + 0.5 - gradientLeft) / gradientWidth));

                PlotCoverage(x, y, pixelColor, value);
            }
        }
    }

    private static PathEdge[] BuildEdges(ImagePointF[][] contours)
    {
        var edges = new List<PathEdge>();
        foreach (var contour in contours)
        {
            if (contour.Length < 3) continue;

            for (var i = 0; i < contour.Length; i++)
            {
                var start = contour[i];
                var end = contour[(i + 1) % contour.Length];
                if (start.Y == end.Y) continue;

                edges.Add(new PathEdge(start.X, start.Y, end.X, end.Y));
            }
        }

        return edges.ToArray();
    }

    private static void AddSpan(Double[] coverage, Int32 left, Int32 width, Double startX, Double endX, Double weight)
    {
        if (endX <= startX) return;

        var right = left + width;
        if (startX < left) startX = left;
        if (endX > right) endX = right;
        if (endX <= startX) return;

        var first = (Int32)Math.Floor(startX);
        var last = (Int32)Math.Ceiling(endX);
        for (var x = first; x < last; x++)
        {
            var cover = Math.Min(endX, x + 1) - Math.Max(startX, x);
            if (cover <= 0) continue;

            coverage[x - left] += cover * weight;
        }
    }

    private readonly struct PathEdge
    {
        public readonly Single X0;
        public readonly Single Y0;
        public readonly Single X1;
        public readonly Single Y1;

        public PathEdge(Single x0, Single y0, Single x1, Single y1)
        {
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
        }

        public Single MinY => Y0 < Y1 ? Y0 : Y1;

        public Single MaxY => Y0 < Y1 ? Y1 : Y0;
    }

    private readonly struct Crossing
    {
        public readonly Double X;
        public readonly Int32 Direction;

        public Crossing(Double x, Int32 direction)
        {
            X = x;
            Direction = direction;
        }
    }
    #endregion
}
