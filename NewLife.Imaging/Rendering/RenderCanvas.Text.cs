using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Rendering;

/// <summary>渲染画布的文字绘制</summary>
public sealed partial class RenderCanvas
{
    #region 度量
    /// <summary>测量单行文本宽度</summary>
    /// <param name="text">文本内容</param>
    /// <param name="font">字体</param>
    /// <returns>宽度（像素）</returns>
    public Single MeasureText(String text, RenderFont font)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));

        return RenderTextLayout.Create(text, new RenderFontCollection(font)).Width;
    }

    /// <summary>测量文本宽度</summary>
    /// <param name="text">文本内容</param>
    /// <param name="fonts">字体集合</param>
    /// <returns>不换行时的最大行宽（像素）</returns>
    public Single MeasureText(String text, RenderFontCollection fonts)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));

        return RenderTextLayout.Create(text, fonts).Width;
    }
    #endregion

    #region 绘制
    /// <summary>绘制单行文本，基线对齐到指定坐标</summary>
    /// <param name="text">文本内容</param>
    /// <param name="x">起点 X 坐标（用户空间）</param>
    /// <param name="y">基线 Y 坐标（用户空间）</param>
    /// <param name="font">字体</param>
    /// <param name="paint">画笔</param>
    public void DrawText(String text, Single x, Single y, RenderFont font, RenderPaint paint) =>
        DrawText(text, x, y, new RenderFontCollection(font), paint);

    /// <summary>绘制单行文本，基线对齐到指定坐标，按字体集合逐字回退</summary>
    /// <param name="text">文本内容</param>
    /// <param name="x">起点 X 坐标（用户空间）</param>
    /// <param name="y">第一条基线的 Y 坐标（用户空间）</param>
    /// <param name="fonts">字体集合</param>
    /// <param name="paint">画笔</param>
    public void DrawText(String text, Single x, Single y, RenderFontCollection fonts, RenderPaint paint)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));

        var layout = RenderTextLayout.Create(text, fonts);
        var offset = layout.Lines.Count > 0 ? layout.Lines[0].Baseline : 0;
        DrawTextLayout(layout, x, y - offset, paint);
    }

    /// <summary>绘制排版结果，起点对齐到排版左上角</summary>
    /// <param name="layout">排版结果</param>
    /// <param name="x">起点 X 坐标（用户空间）</param>
    /// <param name="y">起点 Y 坐标（用户空间）</param>
    /// <param name="paint">画笔</param>
    public void DrawTextLayout(RenderTextLayout layout, Single x, Single y, RenderPaint paint)
    {
        if (layout == null) throw new ArgumentNullException(nameof(layout));

        var state = RenderPaintState.FromPaint(paint);
        var batch = !_state.ClipsDirty;
        if (batch) _suspendDirty = true;

        try
        {
            foreach (var line in layout.Lines)
            {
                var penX = x + line.X;
                var baseline = y + line.Baseline;

                foreach (var glyph in line.Glyphs)
                {
                    DrawGlyph(glyph.Font, glyph.GlyphIndex, penX + glyph.X, baseline, state);
                }
            }
        }
        finally
        {
            if (batch) _suspendDirty = false;
        }

        if (batch && _textLeft < _textRight && _textTop < _textBottom) AddDirty(_textLeft, _textTop, _textRight, _textBottom);
        FlushTextDirty();
    }

    /// <summary>重置字形批处理的覆盖范围</summary>
    private void FlushTextDirty()
    {
        _textLeft = Int32.MaxValue;
        _textTop = Int32.MaxValue;
        _textRight = Int32.MinValue;
        _textBottom = Int32.MinValue;
    }

    private Boolean _suspendDirty;
    private Int32 _textLeft = Int32.MaxValue;
    private Int32 _textTop = Int32.MaxValue;
    private Int32 _textRight = Int32.MinValue;
    private Int32 _textBottom = Int32.MinValue;

    /// <summary>字形位置缓存：左、上、右、下（像素）</summary>
    private readonly Dictionary<Int64, (Single Left, Single Top, Single Right, Single Bottom)> _glyphBounds = [];

    private void DrawGlyph(RenderFont font, Int32 glyphIndex, Single penX, Single baseline, RenderPaintState paint)
    {
        var transform = _state.Matrix;
        var shear = font.Italic ? RenderFont.ItalicShear : 0;

        // 字形折线按字号缓存；这里只需拼上“倾斜 + 平移”，再叠加画布变换
        var (contours, closed) = font.GetGlyphContoursPixels(glyphIndex);
        if (contours.Length == 0) return;

        var glyphMatrix = new ImageMatrix(1, 0, shear, -1, penX, baseline).Multiply(transform);
        DrawContours(contours, closed, glyphMatrix, baseline, paint);

        if (font.Bold)
        {
            var boldMatrix = new ImageMatrix(1, 0, shear, -1, penX + font.BoldOffset, baseline).Multiply(transform);
            DrawContours(contours, closed, boldMatrix, baseline, paint);
        }
    }

    /// <summary>绘制一个字形；同一行字形共用基线，直接复用逆矩阵，避免逐字形求逆</summary>
    private void DrawContours(ImagePointF[][] contours, Boolean[] closed, ImageMatrix matrix, Single baseline, RenderPaintState paint)
    {
        if (!CanDraw(contours, matrix)) return;

        RecordTextDirty(contours, matrix);

        var list = new ImagePointF[contours.Length][];
        for (var i = 0; i < contours.Length; i++)
        {
            var source = contours[i];
            var points = new ImagePointF[source.Length];
            for (var j = 0; j < source.Length; j++)
            {
                matrix.TransformPoint(source[j].X, source[j].Y, out var x, out var y);
                points[j] = new ImagePointF(x, y);
            }
            list[i] = points;
        }

        DrawGeometry(list, closed, paint, ImageFillRule.NonZero, baseline);
    }

    private Boolean CanDraw(ImagePointF[][] contours, ImageMatrix matrix) => CanDraw(contours, matrix, out _, out _, out _, out _);

    /// <summary>批处理模式：记录字形覆盖范围，整段文字画完只登记一个包围盒</summary>
    private void RecordTextDirty(ImagePointF[][] contours, ImageMatrix matrix)
    {
        if (_suspendDirty && CanDraw(contours, matrix, out var left, out var top, out var right, out var bottom))
        {
            if (left < _textLeft) _textLeft = left;
            if (top < _textTop) _textTop = top;
            if (right > _textRight) _textRight = right;
            if (bottom > _textBottom) _textBottom = bottom;
        }
    }

    /// <summary>判断字形是否与裁剪区相交，并返回设备空间包围盒（像素）</summary>
    private Boolean CanDraw(ImagePointF[][] contours, ImageMatrix matrix, out Int32 left, out Int32 top, out Int32 right, out Int32 bottom)
    {
        var key = (Int64)matrix.GetHashCode() ^ ((Int64)contours.Length << 40);
        if (!_glyphBounds.TryGetValue(key, out var bounds))
        {
            if (_glyphBounds.Count >= 8192) _glyphBounds.Clear();

            var minX = Single.MaxValue;
            var minY = Single.MaxValue;
            var maxX = Single.MinValue;
            var maxY = Single.MinValue;
            foreach (var contour in contours)
            {
                foreach (var point in contour)
                {
                    matrix.TransformPoint(point.X, point.Y, out var x, out var y);
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            bounds = (minX, minY, maxX, maxY);
            _glyphBounds[key] = bounds;
        }

        left = (Int32)Math.Floor(bounds.Left);
        top = (Int32)Math.Floor(bounds.Top);
        right = (Int32)Math.Ceiling(bounds.Right);
        bottom = (Int32)Math.Ceiling(bounds.Bottom);

        return bounds.Right > _state.ClipLeft && bounds.Left < _state.ClipRight && bounds.Bottom > _state.ClipTop && bounds.Top < _state.ClipBottom;
    }

    /// <summary>取反矩阵缓存键：上一帧/上一字形的矩阵未变化时可直接复用逆矩阵</summary>
    private ImageMatrix _lastMatrix;
    private ImageMatrix _lastInverse;

    /// <summary>同一行的字形只差水平平移时，复用上一矩阵的逆矩阵再补平移，避免逐字形求逆</summary>
    private ImageMatrix GetInverse(ImageMatrix matrix, Single originY)
    {
        if (matrix.M11 == _lastMatrix.M11 && matrix.M12 == _lastMatrix.M12 && matrix.M21 == _lastMatrix.M21 &&
            matrix.M22 == _lastMatrix.M22 && matrix.OffsetY == _lastMatrix.OffsetY)
        {
            // 逆矩阵对平移是线性的：仅 X 平移变化 dx 时，逆矩阵的平移分量变为 -dx × (i11, i21)
            var dx = matrix.OffsetX - _lastMatrix.OffsetX;
            var i11 = _lastInverse.M11;
            var i21 = _lastInverse.M21;
            var inverse = new ImageMatrix(i11, _lastInverse.M12, i21, _lastInverse.M22, -dx * i11, _lastInverse.OffsetY - dx * i21);
            _lastMatrix = matrix;
            _lastInverse = inverse;

            return inverse;
        }

        return GetInverse(matrix);
    }

    /// <summary>矩阵求逆，按矩阵值缓存，字形逐个绘制时避免重复求逆</summary>
    private ImageMatrix GetInverse(ImageMatrix matrix)
    {
        if (matrix.M11 == _lastMatrix.M11 && matrix.M12 == _lastMatrix.M12 && matrix.M21 == _lastMatrix.M21 &&
            matrix.M22 == _lastMatrix.M22 && matrix.OffsetX == _lastMatrix.OffsetX && matrix.OffsetY == _lastMatrix.OffsetY)
            return _lastInverse;

        matrix.TryInvert(out var inverse);
        _lastMatrix = matrix;
        _lastInverse = inverse;

        return inverse;
    }
    #endregion
}
