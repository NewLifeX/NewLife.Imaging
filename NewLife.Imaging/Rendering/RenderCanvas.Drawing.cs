using NewLife.Imaging.Drawing;
using NewLife.Imaging.Rendering.Internal;

namespace NewLife.Imaging.Rendering;

/// <summary>渲染画布的图形绘制</summary>
public sealed partial class RenderCanvas
{
    #region 路径
    /// <summary>用画笔填充路径</summary>
    /// <param name="path">用户空间路径</param>
    /// <param name="paint">画笔，忽略其中的描边参数</param>
    /// <param name="fillRule">填充规则，默认非零</param>
    public void FillPath(ImagePath path, RenderPaint paint, ImageFillRule fillRule = ImageFillRule.NonZero)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        var state = RenderPaintState.FromPaint(paint);
        var contours = path.FlattenContours(_state.Matrix, 0.25f);
        FillContours(contours, state, fillRule);
    }

    /// <summary>按画笔样式绘制路径（填充、描边或两者）</summary>
    /// <param name="path">用户空间路径</param>
    /// <param name="paint">画笔</param>
    /// <param name="fillRule">填充规则，默认非零</param>
    public void DrawPath(ImagePath path, RenderPaint paint, ImageFillRule fillRule = ImageFillRule.NonZero)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));

        var state = RenderPaintState.FromPaint(paint);
        var contours = path.FlattenContours(_state.Matrix, 0.25f, out var closed);
        DrawGeometry(contours, closed, state, fillRule);
    }
    #endregion

    #region 矩形与椭圆
    /// <summary>填充矩形</summary>
    /// <param name="rect">用户空间矩形</param>
    /// <param name="paint">画笔</param>
    public void FillRect(ImageRectF rect, RenderPaint paint)
    {
        if (rect.IsEmpty) return;

        var state = RenderPaintState.FromPaint(paint);
        var matrix = _state.Matrix;

        // 轴对齐矩形走专用路径，避免通用扫描线的边表与多次逐行扫描
        if (matrix.M12 == 0 && matrix.M21 == 0)
        {
            matrix.TransformPoint(rect.X, rect.Y, out var x0, out var y0);
            matrix.TransformPoint(rect.Right, rect.Bottom, out var x1, out var y1);
            if (x0 > x1) (x0, x1) = (x1, x0);
            if (y0 > y1) (y0, y1) = (y1, y0);

            FillAxisAlignedRect(x0, y0, x1, y1, state);

            return;
        }

        FillContours(CreateRectContours(rect), state, ImageFillRule.NonZero);
    }

    /// <summary>填充矩形</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="paint">画笔</param>
    public void FillRect(Single x, Single y, Single width, Single height, RenderPaint paint) =>
        FillRect(new ImageRectF(x, y, width, height), paint);

    /// <summary>按画笔样式绘制矩形（填充、描边或两者）</summary>
    /// <param name="rect">用户空间矩形</param>
    /// <param name="paint">画笔</param>
    public void DrawRect(ImageRectF rect, RenderPaint paint)
    {
        var state = RenderPaintState.FromPaint(paint);
        DrawGeometry(CreateRectContours(rect), [true], state, ImageFillRule.NonZero);
    }

    /// <summary>按画笔样式绘制矩形（填充、描边或两者）</summary>
    /// <param name="x">左上角 X 坐标</param>
    /// <param name="y">左上角 Y 坐标</param>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="paint">画笔</param>
    public void DrawRect(Single x, Single y, Single width, Single height, RenderPaint paint) =>
        DrawRect(new ImageRectF(x, y, width, height), paint);

    /// <summary>填充椭圆</summary>
    /// <param name="centerX">中心 X 坐标</param>
    /// <param name="centerY">中心 Y 坐标</param>
    /// <param name="radiusX">X 方向半径</param>
    /// <param name="radiusY">Y 方向半径</param>
    /// <param name="paint">画笔</param>
    public void FillOval(Single centerX, Single centerY, Single radiusX, Single radiusY, RenderPaint paint)
    {
        var state = RenderPaintState.FromPaint(paint);
        FillContours(CreateEllipseContours(centerX, centerY, radiusX, radiusY), state, ImageFillRule.NonZero);
    }

    /// <summary>按画笔样式绘制椭圆（填充、描边或两者）</summary>
    /// <param name="centerX">中心 X 坐标</param>
    /// <param name="centerY">中心 Y 坐标</param>
    /// <param name="radiusX">X 方向半径</param>
    /// <param name="radiusY">Y 方向半径</param>
    /// <param name="paint">画笔</param>
    public void DrawOval(Single centerX, Single centerY, Single radiusX, Single radiusY, RenderPaint paint)
    {
        var state = RenderPaintState.FromPaint(paint);
        DrawGeometry(CreateEllipseContours(centerX, centerY, radiusX, radiusY), [true], state, ImageFillRule.NonZero);
    }
    #endregion

    #region 直线
    /// <summary>绘制直线，按画笔的线宽、线帽与拐角描边</summary>
    /// <param name="x0">起点 X 坐标</param>
    /// <param name="y0">起点 Y 坐标</param>
    /// <param name="x1">终点 X 坐标</param>
    /// <param name="y1">终点 Y 坐标</param>
    /// <param name="paint">画笔，忽略其中的填充参数</param>
    public void DrawLine(Single x0, Single y0, Single x1, Single y1, RenderPaint paint)
    {
        var state = RenderPaintState.FromPaint(paint);

        var matrix = _state.Matrix;
        matrix.TransformPoint(x0, y0, out var dx0, out var dy0);
        matrix.TransformPoint(x1, y1, out var dx1, out var dy1);

        var contours = new[] { new[] { new ImagePointF(dx0, dy0), new ImagePointF(dx1, dy1) } };
        StrokeContours(contours, [false], state);
    }
    #endregion

    #region 实现
    private void DrawGeometry(ImagePointF[][] contours, Boolean[] closed, RenderPaintState paint, ImageFillRule fillRule, Single originY = 0)
    {
        switch (paint.Style)
        {
            case RenderPaintStyle.Stroke:
                StrokeContours(contours, closed, paint);
                break;

            case RenderPaintStyle.FillAndStroke:
                FillContours(contours, paint, fillRule);
                StrokeContours(contours, closed, paint);
                break;

            default:
                FillContours(contours, paint, fillRule);
                break;
        }
    }

    private void FillContours(ImagePointF[][] contours, RenderPaintState paint, ImageFillRule fillRule, Single originY = 0)
    {
        if (contours == null || contours.Length == 0) return;

        var state = _state;
        var left = state.ClipLeft;
        var top = state.ClipTop;
        var right = state.ClipRight;
        var bottom = state.ClipBottom;

        // 取轮廓包围盒：脏区登记需要它，空包围盒直接跳过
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

        left = Math.Max(left, (Int32)Math.Floor(minX));
        top = Math.Max(top, (Int32)Math.Floor(minY));
        right = Math.Min(right, (Int32)Math.Ceiling(maxX));
        bottom = Math.Min(bottom, (Int32)Math.Ceiling(maxY));
        if (left >= right || top >= bottom) return;

        var noClip = !state.ClipsDirty && state.Mask == null;
        if (!noClip) AddDirty(left, top, right, bottom);
        else if (_suspendDirty)
        {
            if (left < _textLeft) _textLeft = left;
            if (top < _textTop) _textTop = top;
            if (right > _textRight) _textRight = right;
            if (bottom > _textBottom) _textBottom = bottom;
        }

        var inverse = GetInverse(state.Matrix, originY);

        // 裁剪区未被修改且无蒙版时，栅格化范围等于绘制区域，逐 span 精确登记脏区
        PathRasterizer.Fill(contours, fillRule, left, top, right, bottom, paint.AntiAlias, (y, x, coverage, offset, count) =>
        {
            if (noClip && !_suspendDirty) AddDirty(x, y, x + count, y + 1);

            SpanBlender.BlendSpan(_target, y, x, coverage, offset, count, paint, inverse, state.Mask);
        });
    }

    private void StrokeContours(ImagePointF[][] contours, Boolean[] closed, RenderPaintState paint)
    {
        var scale = GetMatrixScale(_state.Matrix);
        if (scale <= 0) return;

        var width = paint.StrokeWidth * scale;
        if (width <= 0) return;

        var dashes = paint.DashArray;
        Single[] deviceDashes = null;
        if (dashes != null && dashes.Length > 0)
        {
            deviceDashes = new Single[dashes.Length];
            for (var i = 0; i < dashes.Length; i++) deviceDashes[i] = dashes[i] * scale;
        }

        var pieces = PathStroker.CreateStroke(contours, closed, width / 2, paint.StrokeCap, paint.StrokeJoin, paint.MiterLimit, deviceDashes, paint.DashPhase * scale);
        if (pieces.Count == 0) return;

        FillContours(pieces.ToArray(), paint, ImageFillRule.NonZero);
    }

    private ImagePointF[][] CreateRectContours(ImageRectF rect)
    {
        if (rect.IsEmpty) return [];

        var matrix = _state.Matrix;
        var points = new ImagePointF[4];
        matrix.TransformPoint(rect.X, rect.Y, out var x0, out var y0);
        matrix.TransformPoint(rect.Right, rect.Y, out var x1, out var y1);
        matrix.TransformPoint(rect.Right, rect.Bottom, out var x2, out var y2);
        matrix.TransformPoint(rect.X, rect.Bottom, out var x3, out var y3);
        points[0] = new ImagePointF(x0, y0);
        points[1] = new ImagePointF(x1, y1);
        points[2] = new ImagePointF(x2, y2);
        points[3] = new ImagePointF(x3, y3);

        return [points];
    }

    private void FillAxisAlignedRect(Single x0, Single y0, Single x1, Single y1, RenderPaintState paint)
    {
        var state = _state;
        var left = Math.Max(state.ClipLeft, (Int32)Math.Floor(x0));
        var top = Math.Max(state.ClipTop, (Int32)Math.Floor(y0));
        var right = Math.Min(state.ClipRight, (Int32)Math.Ceiling(x1));
        var bottom = Math.Min(state.ClipBottom, (Int32)Math.Ceiling(y1));
        if (left >= right || top >= bottom) return;

        var noClip = !state.ClipsDirty && state.Mask == null;
        if (!noClip) AddDirty(left, top, right, bottom);
        else if (_suspendDirty)
        {
            if (left < _textLeft) _textLeft = left;
            if (top < _textTop) _textTop = top;
            if (right > _textRight) _textRight = right;
            if (bottom > _textBottom) _textBottom = bottom;
        }

        // 整数对齐 + 不透明纯色 + SourceOver + 无路径裁剪：整行直接写，不建覆盖率
        var aligned = x0 == (Single)Math.Floor(x0) && x1 == (Single)Math.Floor(x1) &&
            y0 == (Single)Math.Floor(y0) && y1 == (Single)Math.Floor(y1);
        if (aligned && paint.IsSolid && paint.BlendMode == RenderBlendMode.SourceOver && paint.Opacity >= 1 && paint.Color.A == 255 && state.Mask == null)
        {
            for (var y = top; y < bottom; y++)
                SpanBlender.FillOpaqueRow(_target, y, left, right - left, paint.Color);

            if (noClip) AddDirty(left, top, right, bottom);

            return;
        }

        var width = right - left;
        var coverage = new Byte[width];
        var inverse = GetInverse(state.Matrix);

        for (var y = top; y < bottom; y++)
        {
            var vertical = Overlap(y, y + 1, y0, y1);
            if (vertical <= 0) continue;

            var runStart = -1;
            for (var i = 0; i < width; i++)
            {
                var horizontal = Overlap(left + i, left + i + 1, x0, x1);
                var value = horizontal * vertical;

                if (!paint.AntiAlias)
                    coverage[i] = value >= 0.5 ? (Byte)255 : (Byte)0;
                else if (value <= 0)
                    coverage[i] = 0;
                else if (value >= 1)
                    coverage[i] = 255;
                else
                    coverage[i] = (Byte)(value * 255 + 0.5);

                if (noClip)
                {
                    if (coverage[i] != 0)
                    {
                        if (runStart < 0) runStart = i;
                    }
                    else if (runStart >= 0)
                    {
                        AddDirty(left + runStart, y, left + i, y + 1);
                        runStart = -1;
                    }
                }
            }
            if (noClip && runStart >= 0) AddDirty(left + runStart, y, right, y + 1);

            SpanBlender.BlendSpan(_target, y, left, coverage, 0, width, paint, inverse, state.Mask);
        }
    }

    private static Single Overlap(Single a0, Single a1, Single b0, Single b1)
    {
        var start = a0 > b0 ? a0 : b0;
        var end = a1 < b1 ? a1 : b1;

        return end > start ? end - start : 0;
    }

    private ImagePointF[][] CreateEllipseContours(Single centerX, Single centerY, Single radiusX, Single radiusY)
    {
        if (radiusX <= 0 || radiusY <= 0) return [];

        var path = new ImagePath();
        path.AddEllipse(centerX, centerY, radiusX, radiusY);

        return path.FlattenContours(_state.Matrix, 0.25f);
    }

    private static Single GetMatrixScale(ImageMatrix matrix)
    {
        var scaleX = (Single)Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12);
        var scaleY = (Single)Math.Sqrt(matrix.M21 * matrix.M21 + matrix.M22 * matrix.M22);
        var scale = (scaleX + scaleY) / 2;
        if (Single.IsNaN(scale) || scale <= 1e-6f) return 0;

        return scale;
    }
    #endregion
}
