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

    private void DrawGlyph(RenderFont font, Int32 glyphIndex, Single penX, Single baseline, RenderPaintState paint)
    {
        if (!font.TryGetGlyphPath(glyphIndex, out var path)) return;

        var scale = font.PixelScale;
        var shear = font.Italic ? RenderFont.ItalicShear : 0;
        var glyphMatrix = new ImageMatrix(scale, 0, shear * scale, -scale, penX, baseline);
        var contours = path.FlattenContours(glyphMatrix.Multiply(_state.Matrix), 0.25f, out var closed);
        DrawGeometry(contours, closed, paint, ImageFillRule.NonZero);

        if (font.Bold)
        {
            var boldX = penX + font.BoldOffset;
            var boldMatrix = new ImageMatrix(scale, 0, shear * scale, -scale, boldX, baseline);
            var boldContours = path.FlattenContours(boldMatrix.Multiply(_state.Matrix), 0.25f, out var boldClosed);
            DrawGeometry(boldContours, boldClosed, paint, ImageFillRule.NonZero);
        }
    }
    #endregion
}
