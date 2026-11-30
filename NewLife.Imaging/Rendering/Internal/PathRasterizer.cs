using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering.Internal;

/// <summary>覆盖率 span 接收器</summary>
/// <param name="y">行号</param>
/// <param name="x">span 起始列</param>
/// <param name="coverage">覆盖率缓冲区</param>
/// <param name="offset">span 在缓冲区中的起始偏移</param>
/// <param name="count">span 像素数</param>
internal delegate void CoverageSpanSink(Int32 y, Int32 x, Byte[] coverage, Int32 offset, Int32 count);

/// <summary>扫描线路径栅格化器</summary>
/// <remarks>
/// 把折线轮廓转换为逐行覆盖率：每像素纵向取 4 条子扫描线，横向按精确覆盖长度累加，
/// 支持非零与奇偶两种填充规则，输出 0~255 的覆盖率 span。
/// </remarks>
internal static class PathRasterizer
{
    #region 栅格化
    /// <summary>把轮廓栅格化为覆盖率 span 并逐行回调</summary>
    /// <param name="contours">折线轮廓，每条按首尾相连闭合处理</param>
    /// <param name="fillRule">填充规则</param>
    /// <param name="left">左边界（含）</param>
    /// <param name="top">上边界（含）</param>
    /// <param name="right">右边界（不含）</param>
    /// <param name="bottom">下边界（不含）</param>
    /// <param name="antiAlias">是否启用抗锯齿；关闭时按 50% 阈值取整</param>
    /// <param name="sink">span 接收器，在栅格化过程中同步调用</param>
    public static void Fill(ImagePointF[][] contours, ImageFillRule fillRule, Int32 left, Int32 top, Int32 right, Int32 bottom, Boolean antiAlias, CoverageSpanSink sink)
    {
        if (contours == null || contours.Length == 0) return;
        if (left < 0) left = 0;
        if (top < 0) top = 0;
        if (left >= right || top >= bottom) return;

        var edges = BuildEdges(contours);
        if (edges.Length == 0) return;

        var width = right - left;
        var coverage = new Double[width];
        var delta = new Double[width + 1];
        var rowCoverage = new Byte[width];
        var crossings = new List<Crossing>(16);
        var active = new List<Edge>(edges.Length);

        Array.Sort(edges, static (a, b) => a.MinY.CompareTo(b.MinY));
        var nextEdge = 0;

        const Int32 subSamples = 4;

        for (var y = top; y < bottom; y++)
        {
            var rowTop = y;
            var rowBottom = y + 1;
            while (nextEdge < edges.Length && edges[nextEdge].MinY < rowBottom) active.Add(edges[nextEdge++]);

            // 移除已经结束的边，就地压缩
            var writeIndex = 0;
            for (var i = 0; i < active.Count; i++)
            {
                var edge = active[i];
                if (edge.MaxY > rowTop) active[writeIndex++] = edge;
            }
            if (writeIndex < active.Count) active.RemoveRange(writeIndex, active.Count - writeIndex);
            if (active.Count == 0 && nextEdge >= edges.Length) break;

            Array.Clear(coverage, 0, width);
            Array.Clear(delta, 0, width + 1);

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
                        AddSpan(coverage, delta, left, width, crossings[i].X, crossings[i + 1].X, 1.0 / subSamples);
                }
                else
                {
                    var winding = 0;
                    for (var i = 0; i + 1 < crossings.Count; i++)
                    {
                        winding += crossings[i].Direction;
                        if (winding != 0)
                            AddSpan(coverage, delta, left, width, crossings[i].X, crossings[i + 1].X, 1.0 / subSamples);
                    }
                }
            }

            // 一次遍历完成差分前缀和、覆盖率取整与连续区段回调，减少每行扫描
            var runStart = -1;
            var accumulate = 0.0;
            for (var i = 0; i < width; i++)
            {
                accumulate += delta[i];
                var value = coverage[i] + accumulate;
                Int32 level;
                if (value <= 0)
                    level = 0;
                else if (antiAlias)
                    level = value >= 1 ? 255 : (Int32)(value * 255 + 0.5);
                else
                    level = value >= 0.5 ? 255 : 0;

                rowCoverage[i] = (Byte)level;
                if (level != 0)
                {
                    if (runStart < 0) runStart = i;
                }
                else if (runStart >= 0)
                {
                    sink(y, left + runStart, rowCoverage, runStart, i - runStart);
                    runStart = -1;
                }
            }
            if (runStart >= 0) sink(y, left + runStart, rowCoverage, runStart, width - runStart);
        }
    }
    #endregion

    #region 辅助
    private static Edge[] BuildEdges(ImagePointF[][] contours)
    {
        var edges = new List<Edge>();
        foreach (var contour in contours)
        {
            if (contour.Length < 2) continue;

            for (var i = 0; i < contour.Length; i++)
            {
                var start = contour[i];
                var end = contour[(i + 1) % contour.Length];
                if (start.Y == end.Y) continue;

                edges.Add(new Edge(start.X, start.Y, end.X, end.Y));
            }
        }

        return edges.ToArray();
    }

    private static void AddSpan(Double[] coverage, Double[] delta, Int32 left, Int32 width, Double startX, Double endX, Double weight)
    {
        if (endX <= startX) return;

        var right = left + width;
        if (startX < left) startX = left;
        if (endX > right) endX = right;
        if (endX <= startX) return;

        var first = (Int32)Math.Floor(startX) - left;
        var last = (Int32)Math.Ceiling(endX) - left;
        if (first < 0) first = 0;
        if (last > width) last = width;
        if (first >= last) return;

        if (last - first == 1)
        {
            coverage[first] += (endX - startX) * weight;

            return;
        }

        coverage[first] += (Math.Min(endX, left + first + 1) - startX) * weight;
        coverage[last - 1] += (endX - Math.Max(startX, left + last - 1)) * weight;

        // 两个端点之间至少还有 1 个整像素时用差分数组累积
        if (last - 1 > first + 1)
        {
            delta[first + 1] += weight;
            delta[last - 1] -= weight;
        }
    }

    private readonly struct Edge
    {
        public readonly Single X0;
        public readonly Single Y0;
        public readonly Single X1;
        public readonly Single Y1;

        public Edge(Single x0, Single y0, Single x1, Single y1)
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
