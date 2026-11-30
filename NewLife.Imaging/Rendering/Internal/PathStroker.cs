using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering.Internal;

/// <summary>路径描边器，把中心线折线转换为填充轮廓</summary>
/// <remarks>
/// 对每段折线生成矩形，拐角按线帽/拐角样式补齐，虚线先按弧长切分，
/// 最终所有片段统一成正向环绕，交给非零规则填充。
/// 描边在设备空间进行，线宽由调用方按画布变换缩放后传入。
/// </remarks>
internal static class PathStroker
{
    #region 描边
    /// <summary>把折线轮廓转换为描边填充轮廓</summary>
    /// <param name="contours">折线轮廓（设备空间）</param>
    /// <param name="closed">每条轮廓是否闭合</param>
    /// <param name="halfWidth">线宽一半（设备像素）</param>
    /// <param name="cap">线帽样式</param>
    /// <param name="join">拐角样式</param>
    /// <param name="miterLimit">斜接限制</param>
    /// <param name="dashArray">虚线模式（设备像素），null 或空表示实线</param>
    /// <param name="dashPhase">虚线起始相位（设备像素）</param>
    /// <returns>用于非零规则填充的轮廓集合</returns>
    public static List<ImagePointF[]> CreateStroke(ImagePointF[][] contours, Boolean[] closed, Single halfWidth, RenderLineCap cap, RenderLineJoin join, Single miterLimit, Single[] dashArray, Single dashPhase)
    {
        var result = new List<ImagePointF[]>();
        if (contours == null || halfWidth <= 0) return result;
        if (miterLimit <= 0) miterLimit = 4;

        var dashes = NormalizeDashes(dashArray);

        for (var i = 0; i < contours.Length; i++)
        {
            var points = RemoveDuplicates(contours[i]);
            if (points.Count == 0) continue;

            var isClosed = closed != null && i < closed.Length && closed[i];

            if (dashes != null)
            {
                foreach (var dash in SplitDashes(points, isClosed, dashes, dashPhase))
                {
                    StrokePolyline(result, dash, false, halfWidth, cap, join, miterLimit);
                }
            }
            else
            {
                StrokePolyline(result, points, isClosed, halfWidth, cap, join, miterLimit);
            }
        }

        return result;
    }
    #endregion

    #region 折线描边
    private static void StrokePolyline(List<ImagePointF[]> result, List<ImagePointF> points, Boolean closed, Single halfWidth, RenderLineCap cap, RenderLineJoin join, Single miterLimit)
    {
        var count = points.Count;
        if (count == 0) return;

        // 孤立点：圆头画圆点，方头画方块，平头忽略
        if (count == 1)
        {
            if (cap == RenderLineCap.Round)
            {
                var center = points[0];
                AddArcFan(result, center, halfWidth, 0, Math.PI * 2);
            }
            else if (cap == RenderLineCap.Square)
            {
                var p = points[0];
                var square = new List<ImagePointF>
                {
                    new(p.X - halfWidth, p.Y - halfWidth),
                    new(p.X + halfWidth, p.Y - halfWidth),
                    new(p.X + halfWidth, p.Y + halfWidth),
                    new(p.X - halfWidth, p.Y + halfWidth),
                };
                AddPolygon(result, square);
            }

            return;
        }

        var segmentCount = closed ? count : count - 1;
        for (var i = 0; i < segmentCount; i++)
        {
            var p0 = points[i];
            var p1 = points[(i + 1) % count];
            AddSegmentQuad(result, p0, p1, halfWidth);
        }

        if (closed)
        {
            for (var i = 0; i < count; i++)
            {
                var prev = points[(i + count - 1) % count];
                var current = points[i];
                var next = points[(i + 1) % count];
                AddJoin(result, prev, current, next, halfWidth, join, miterLimit);
            }
        }
        else
        {
            for (var i = 1; i < count - 1; i++)
            {
                AddJoin(result, points[i - 1], points[i], points[i + 1], halfWidth, join, miterLimit);
            }

            AddCap(result, points[0], points[1], halfWidth, cap);
            AddCap(result, points[count - 1], points[count - 2], halfWidth, cap);
        }
    }

    private static void AddSegmentQuad(List<ImagePointF[]> result, ImagePointF p0, ImagePointF p1, Single halfWidth)
    {
        var dx = p1.X - p0.X;
        var dy = p1.Y - p0.Y;
        var length = (Single)Math.Sqrt(dx * dx + dy * dy);
        if (length <= 1e-6) return;

        var nx = -dy / length * halfWidth;
        var ny = dx / length * halfWidth;

        AddPolygon(result, new List<ImagePointF>
        {
            new(p0.X + nx, p0.Y + ny),
            new(p1.X + nx, p1.Y + ny),
            new(p1.X - nx, p1.Y - ny),
            new(p0.X - nx, p0.Y - ny),
        });
    }

    private static void AddJoin(List<ImagePointF[]> result, ImagePointF prev, ImagePointF current, ImagePointF next, Single halfWidth, RenderLineJoin join, Single miterLimit)
    {
        var d1 = Normalize(prev, current, out var len1);
        var d2 = Normalize(current, next, out var len2);
        if (len1 <= 1e-6 || len2 <= 1e-6) return;

        for (var side = -1; side <= 1; side += 2)
        {
            var n1 = new ImagePointF(-d1.Y * halfWidth * side, d1.X * halfWidth * side);
            var n2 = new ImagePointF(-d2.Y * halfWidth * side, d2.X * halfWidth * side);

            var p1 = new ImagePointF(current.X + n1.X, current.Y + n1.Y);
            var p2 = new ImagePointF(current.X + n2.X, current.Y + n2.Y);

            switch (join)
            {
                case RenderLineJoin.Round:
                    AddRoundJoin(result, current, n1, n2, halfWidth);
                    break;

                case RenderLineJoin.Bevel:
                    AddTriangle(result, current, p1, p2);
                    break;

                default:
                    AddMiterJoin(result, current, p1, p2, d1, d2, halfWidth, miterLimit);
                    break;
            }
        }
    }

    private static void AddMiterJoin(List<ImagePointF[]> result, ImagePointF current, ImagePointF p1, ImagePointF p2, ImagePointF d1, ImagePointF d2, Single halfWidth, Single miterLimit)
    {
        var cross = d1.X * d2.Y - d1.Y * d2.X;
        if (Math.Abs(cross) <= 1e-6)
        {
            AddTriangle(result, current, p1, p2);

            return;
        }

        var ex = p2.X - p1.X;
        var ey = p2.Y - p1.Y;
        var t = (ex * d2.Y - ey * d2.X) / cross;
        var mx = p1.X + t * d1.X;
        var my = p1.Y + t * d1.Y;

        var miterX = mx - current.X;
        var miterY = my - current.Y;
        var miterLength = (Single)Math.Sqrt(miterX * miterX + miterY * miterY);

        if (miterLength > miterLimit * halfWidth)
        {
            AddTriangle(result, current, p1, p2);

            return;
        }

        AddPolygon(result, new List<ImagePointF>
        {
            p1,
            new(mx, my),
            p2,
            current,
        });
    }

    private static void AddRoundJoin(List<ImagePointF[]> result, ImagePointF center, ImagePointF n1, ImagePointF n2, Single halfWidth)
    {
        var a1 = Math.Atan2(n1.Y, n1.X);
        var a2 = Math.Atan2(n2.Y, n2.X);
        var sweep = a2 - a1;

        // 取短弧，保持与两段法线的实际夹角一致
        if (sweep > Math.PI) sweep -= Math.PI * 2;
        if (sweep < -Math.PI) sweep += Math.PI * 2;

        AddArcFan(result, center, halfWidth, a1, sweep);
    }

    private static void AddCap(List<ImagePointF[]> result, ImagePointF end, ImagePointF inner, Single halfWidth, RenderLineCap cap)
    {
        if (cap == RenderLineCap.Butt) return;

        var dx = end.X - inner.X;
        var dy = end.Y - inner.Y;
        var length = (Single)Math.Sqrt(dx * dx + dy * dy);
        if (length <= 1e-6) return;

        // 指向端点外侧的方向：从内侧点指向端点
        var dirX = dx / length;
        var dirY = dy / length;

        var nx = -dirY * halfWidth;
        var ny = dirX * halfWidth;

        if (cap == RenderLineCap.Square)
        {
            AddPolygon(result, new List<ImagePointF>
            {
                new(end.X + nx, end.Y + ny),
                new(end.X + nx + dirX * halfWidth, end.Y + ny + dirY * halfWidth),
                new(end.X - nx + dirX * halfWidth, end.Y - ny + dirY * halfWidth),
                new(end.X - nx, end.Y - ny),
            });

            return;
        }

        // 圆帽：从一侧法线经外侧方向扫到另一侧法线
        var a1 = Math.Atan2(ny, nx);
        var mid1 = a1 + Math.PI / 2;
        var mid2 = a1 - Math.PI / 2;
        var useFirst = Math.Cos(mid1) * dirX + Math.Sin(mid1) * dirY >= Math.Cos(mid2) * dirX + Math.Sin(mid2) * dirY;
        var sweep = useFirst ? Math.PI : -Math.PI;

        AddArcFan(result, end, halfWidth, a1, sweep);
    }
    #endregion

    #region 虚线
    private static Single[] NormalizeDashes(Single[] dashArray)
    {
        if (dashArray == null || dashArray.Length == 0) return null;

        var total = 0f;
        foreach (var value in dashArray)
        {
            if (value < 0) return null;

            total += value;
        }
        if (total <= 1e-6) return null;

        return dashArray;
    }

    private static List<List<ImagePointF>> SplitDashes(List<ImagePointF> points, Boolean closed, Single[] dashes, Single phase)
    {
        var result = new List<List<ImagePointF>>();
        var source = points;
        var count = source.Count;
        if (count < 2) return result;

        // 闭合轮廓补上收尾段
        if (closed)
        {
            source = new List<ImagePointF>(points) { points[0] };
            count++;
        }

        var total = 0f;
        foreach (var value in dashes) total += value;
        if (total <= 1e-6) return result;

        phase %= total;
        if (phase < 0) phase += total;

        var index = 0;
        var remaining = dashes[0];
        while (phase >= remaining && remaining > 0 && index < dashes.Length)
        {
            phase -= remaining;
            index = (index + 1) % dashes.Length;
            remaining = dashes[index];
        }
        remaining -= phase;

        var on = index % 2 == 0;
        List<ImagePointF> current = on ? [] : null;

        void Flush()
        {
            if (current != null && current.Count >= 2) result.Add(current);
            current = null;
        }

        void Advance()
        {
            index = (index + 1) % dashes.Length;
            remaining = dashes[index];
            var nextOn = index % 2 == 0;
            if (on && !nextOn) Flush();
            if (!on && nextOn) current = [];
            on = nextOn;
        }

        for (var i = 0; i + 1 < count; i++)
        {
            var p0 = source[i];
            var p1 = source[i + 1];
            var dx = p1.X - p0.X;
            var dy = p1.Y - p0.Y;
            var length = (Single)Math.Sqrt(dx * dx + dy * dy);
            if (length <= 1e-6) continue;

            var pos = 0f;
            while (pos < length - 1e-6)
            {
                if (remaining <= 1e-6) Advance();

                var step = Math.Min(remaining, length - pos);
                var t0 = pos / length;
                var t1 = (pos + step) / length;

                if (on)
                {
                    if (current.Count == 0) current.Add(new ImagePointF(p0.X + dx * t0, p0.Y + dy * t0));
                    current.Add(new ImagePointF(p0.X + dx * t1, p0.Y + dy * t1));
                }

                pos += step;
                remaining -= step;
            }
        }

        Flush();

        return result;
    }
    #endregion

    #region 辅助
    private static List<ImagePointF> RemoveDuplicates(ImagePointF[] points)
    {
        var result = new List<ImagePointF>(points.Length);
        foreach (var point in points)
        {
            if (result.Count > 0)
            {
                var last = result[result.Count - 1];
                if (Math.Abs(last.X - point.X) <= 1e-6 && Math.Abs(last.Y - point.Y) <= 1e-6) continue;
            }

            result.Add(point);
        }

        return result;
    }

    private static ImagePointF Normalize(ImagePointF from, ImagePointF to, out Single length)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        length = (Single)Math.Sqrt(dx * dx + dy * dy);
        if (length <= 1e-6) return default;

        return new ImagePointF(dx / length, dy / length);
    }

    private static void AddTriangle(List<ImagePointF[]> result, ImagePointF a, ImagePointF b, ImagePointF c) =>
        AddPolygon(result, [a, b, c]);

    private static void AddArcFan(List<ImagePointF[]> result, ImagePointF center, Single radius, Double startAngle, Double sweep)
    {
        if (Math.Abs(sweep) <= 1e-9) return;

        var steps = Math.Max(2, (Int32)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 8)));
        var prev = new ImagePointF(
            center.X + radius * (Single)Math.Cos(startAngle),
            center.Y + radius * (Single)Math.Sin(startAngle));

        for (var i = 1; i <= steps; i++)
        {
            var angle = startAngle + sweep * i / steps;
            var next = new ImagePointF(
                center.X + radius * (Single)Math.Cos(angle),
                center.Y + radius * (Single)Math.Sin(angle));

            AddTriangle(result, center, prev, next);
            prev = next;
        }
    }

    private static void AddPolygon(List<ImagePointF[]> result, List<ImagePointF> points)
    {
        if (points.Count < 3) return;

        // 去掉与首点重合的末点
        var last = points[points.Count - 1];
        var first = points[0];
        if (Math.Abs(last.X - first.X) <= 1e-9 && Math.Abs(last.Y - first.Y) <= 1e-9)
            points.RemoveAt(points.Count - 1);
        if (points.Count < 3) return;

        var area = SignedArea(points);
        if (Math.Abs(area) <= 1e-9) return;

        if (area < 0) points.Reverse();

        result.Add(points.ToArray());
    }

    private static Double SignedArea(List<ImagePointF> points)
    {
        var area = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var p0 = points[i];
            var p1 = points[(i + 1) % points.Count];
            area += p0.X * p1.Y - p1.X * p0.Y;
        }

        return area / 2;
    }
    #endregion
}
