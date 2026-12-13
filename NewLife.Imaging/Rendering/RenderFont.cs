using System.Collections.Concurrent;

using NewLife.Imaging.Drawing;
using NewLife.Imaging.Fonts;

namespace NewLife.Imaging.Rendering;

/// <summary>渲染字体，把一个 TrueType 字体按指定字号包装为绘制资源</summary>
/// <remarks>
/// 文字绘制复用字形轮廓：TrueType 轮廓转成 <see cref="ImagePath"/> 后走路径栅格器，
/// 因此填充、描边、仿射与抗锯齿和普通图形完全一致。
/// 合成加粗按 1/24 em 横向叠印，合成倾斜按 12° 错切；字形路径按字形索引缓存，实例可跨线程共享。
/// </remarks>
public sealed class RenderFont
{
    #region 属性
    /// <summary>底层 TrueType 字体</summary>
    public TrueTypeFont Font { get; }

    /// <summary>字号（像素）</summary>
    public Single Size { get; }

    /// <summary>是否合成加粗</summary>
    public Boolean Bold { get; }

    /// <summary>是否合成倾斜</summary>
    public Boolean Italic { get; }

    /// <summary>字体单位到像素的缩放比例</summary>
    public Single PixelScale => Size / Font.UnitsPerEm;

    /// <summary>基线以上的升部（像素）</summary>
    public Single Ascent
    {
        get
        {
            var ascent = Font.Ascender * PixelScale;

            return ascent > 0 ? ascent : Size * 0.8f;
        }
    }

    /// <summary>基线以下的降部（像素），正值</summary>
    public Single Descent
    {
        get
        {
            var descent = -Font.Descender * PixelScale;

            return descent > 0 ? descent : Size * 0.2f;
        }
    }

    /// <summary>行高（像素）</summary>
    public Single LineHeight => Ascent + Descent + Math.Max(0, Font.LineGap * PixelScale);

    /// <summary>合成加粗的横向偏移（像素），未加粗时为 0</summary>
    public Single BoldOffset => Bold ? Math.Max(1, Size / 24f) : 0;

    /// <summary>合成倾斜的错切系数</summary>
    internal const Single ItalicShear = 0.21f;

    private readonly ConcurrentDictionary<Int32, ImagePath> _paths = new();
    #endregion

    #region 构造
    /// <summary>用字体与字号创建渲染字体</summary>
    /// <param name="font">TrueType 字体</param>
    /// <param name="size">字号（像素）</param>
    /// <param name="bold">是否合成加粗</param>
    /// <param name="italic">是否合成倾斜</param>
    public RenderFont(TrueTypeFont font, Single size, Boolean bold = false, Boolean italic = false)
    {
        if (font == null) throw new ArgumentNullException(nameof(font));
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size), size, "Font size must be positive");
        if (!font.HasOutlines) throw new NotSupportedException("Only TrueType outlines (glyf/loca) are supported; CFF fonts are not");

        Font = font;
        Size = size;
        Bold = bold;
        Italic = italic;
    }

    /// <summary>从字体文件创建渲染字体</summary>
    /// <param name="path">字体文件路径</param>
    /// <param name="size">字号（像素）</param>
    /// <param name="bold">是否合成加粗</param>
    /// <param name="italic">是否合成倾斜</param>
    /// <returns>渲染字体</returns>
    public static RenderFont FromFile(String path, Single size, Boolean bold = false, Boolean italic = false) =>
        new(TrueTypeFont.LoadFromFile(path), size, bold, italic);
    #endregion

    #region 度量
    /// <summary>获取码点对应的字形索引，0 表示未收录</summary>
    /// <param name="codePoint">Unicode 码点</param>
    /// <returns>字形索引</returns>
    public Int32 GetGlyphIndex(Int32 codePoint) => Font.GetGlyphIndex(codePoint);

    /// <summary>获取字形步进宽度（像素，含合成加粗偏移）</summary>
    /// <param name="glyphIndex">字形索引</param>
    /// <returns>步进宽度，非负</returns>
    public Single GetAdvance(Int32 glyphIndex)
    {
        var advance = Font.GetAdvanceWidth(glyphIndex) * PixelScale + BoldOffset;
        if (advance <= 0) advance = Size * 0.25f;

        return advance;
    }

    /// <summary>获取两个字形的字距调整值（像素）</summary>
    /// <param name="leftGlyphIndex">左侧字形索引</param>
    /// <param name="rightGlyphIndex">右侧字形索引</param>
    /// <returns>字距调整值，没有调整时返回 0</returns>
    public Single GetKerning(Int32 leftGlyphIndex, Int32 rightGlyphIndex) =>
        Font.GetKerning(leftGlyphIndex, rightGlyphIndex) * PixelScale;

    internal Boolean TryGetGlyphPath(Int32 glyphIndex, out ImagePath path)
    {
        path = null;
        if (glyphIndex < 0 || glyphIndex >= Font.GlyphCount) return false;

        path = _paths.GetOrAdd(glyphIndex, index => Font.TryGetPath(index, out var p) ? p : new ImagePath());

        return path.CommandCount > 0;
    }

    /// <summary>字形步进宽度缓存：排版换行时对同一字形的测量是热点</summary>
    private readonly ConcurrentDictionary<Int32, Single> _advances = new();

    /// <summary>获取字形步进宽度（像素），按字形缓存，包含合成加粗偏移</summary>
    /// <param name="glyphIndex">字形索引</param>
    /// <returns>步进宽度，非负</returns>
    internal Single GetCachedAdvance(Int32 glyphIndex)
    {
        if (_advances.TryGetValue(glyphIndex, out var advance)) return advance;

        advance = GetAdvance(glyphIndex);
        if (_advances.Count >= MaxContourCache) _advances.Clear();
        _advances[glyphIndex] = advance;

        return advance;
    }

    /// <summary>获取字形折线轮廓（字体单位坐标，已按固定容差细分），结果随字形缓存</summary>
    /// <param name="glyphIndex">字形索引</param>
    /// <param name="contours">折线轮廓，未收录的字形为空数组</param>
    /// <param name="closed">每条轮廓是否显式闭合</param>
    /// <returns>字形是否可绘制</returns>
    internal Boolean TryGetGlyphContours(Int32 glyphIndex, out ImagePointF[][] contours, out Boolean[] closed)
    {
        contours = [];
        closed = [];

        if (!_unitContours.TryGetValue(glyphIndex, out var entry))
        {
            if (!TryGetGlyphPath(glyphIndex, out var path)) return false;

            var flattened = path.FlattenContours(ImageMatrix.Identity, GlyphTolerance, out var c);
            entry = (flattened, c);
            if (_unitContours.Count >= MaxContourCache) _unitContours.Clear();
            _unitContours[glyphIndex] = entry;
        }

        contours = entry.Contours;
        closed = entry.Closed;

        return contours.Length > 0;
    }

    /// <summary>把字形折线的设计单位缩放到像素单位，结果随字号缓存</summary>
    /// <param name="glyphIndex">字形索引</param>
    /// <returns>像素单位的折线轮廓</returns>
    internal (ImagePointF[][] Contours, Boolean[] Closed) GetGlyphContoursPixels(Int32 glyphIndex)
    {
        if (_pixelContours.TryGetValue(glyphIndex, out var entry)) return entry;

        if (!TryGetGlyphContours(glyphIndex, out var contours, out var closed)) return ([], []);

        var scale = PixelScale;
        var pixels = new ImagePointF[contours.Length][];
        for (var i = 0; i < contours.Length; i++)
        {
            var source = contours[i];
            var mapped = new ImagePointF[source.Length];
            for (var j = 0; j < source.Length; j++) mapped[j] = new ImagePointF(source[j].X * scale, source[j].Y * scale);
            pixels[i] = mapped;
        }

        entry = (pixels, closed);
        if (_pixelContours.Count >= MaxContourCache) _pixelContours.Clear();
        _pixelContours[glyphIndex] = entry;

        return entry;
    }

    /// <summary>字形折线容差（像素）</summary>
    internal const Single GlyphTolerance = 0.25f;

    private const Int32 MaxContourCache = 4096;

    /// <summary>字形折线原始结果（字体单位坐标），与画布变换无关</summary>
    private readonly ConcurrentDictionary<Int32, (ImagePointF[][] Contours, Boolean[] Closed)> _unitContours = new();
    private readonly ConcurrentDictionary<Int32, (ImagePointF[][] Contours, Boolean[] Closed)> _pixelContours = new();
    #endregion
}
