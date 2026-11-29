using System.Collections.Concurrent;
using NewLife.Imaging.Drawing;

namespace NewLife.Imaging.Fonts;

/// <summary>基于 TrueType 字体轮廓的字形来源</summary>
/// <remarks>
/// 按指定像素大小把字形轮廓栅格化为 8 位覆盖率位图，可直接交给 <see cref="ImageCanvas.DrawGlyph"/> 或验证码使用。
/// 位图高度统一为行高，字形墨迹按基线对齐，因此同一来源的不同字符可以并排排版。
/// 支持合成加粗（横向加宽 1/24 em）与合成倾斜（12° 错切）；字形按码点缓存，实例线程安全。
/// </remarks>
public sealed class TtfGlyphSource : IGlyphSource
{
    #region 属性
    /// <summary>字体</summary>
    public TrueTypeFont Font { get; }

    /// <summary>字号（像素）</summary>
    public Single PixelSize { get; }

    /// <summary>是否合成加粗</summary>
    public Boolean Bold { get; }

    /// <summary>是否合成倾斜</summary>
    public Boolean Italic { get; }

    /// <summary>行高（像素），等于升部加降部</summary>
    public Int32 LineHeight { get; }

    /// <summary>基线到行顶的距离（像素）</summary>
    public Int32 Ascent { get; }

    /// <summary>基线到行底的距离（像素），正值</summary>
    public Int32 Descent { get; }
    #endregion

    #region 字段
    private const Single ItalicShear = 0.21f;

    private readonly Single _scale;
    private readonly Int32 _boldOffset;
    private readonly ConcurrentDictionary<Int32, BitmapGlyph> _cache = new();
    #endregion

    #region 构造
    /// <summary>基于已解析字体实例化字形来源</summary>
    /// <param name="font">字体</param>
    /// <param name="pixelSize">字号（像素）</param>
    /// <param name="bold">是否合成加粗</param>
    /// <param name="italic">是否合成倾斜</param>
    public TtfGlyphSource(TrueTypeFont font, Single pixelSize, Boolean bold = false, Boolean italic = false)
    {
        if (font == null) throw new ArgumentNullException(nameof(font));
        if (pixelSize <= 0) throw new ArgumentOutOfRangeException(nameof(pixelSize), pixelSize, "Pixel size must be positive");
        if (!font.HasOutlines) throw new NotSupportedException("Only TrueType outlines (glyf/loca) are supported; CFF fonts are not");

        Font = font;
        PixelSize = pixelSize;
        Bold = bold;
        Italic = italic;

        _scale = pixelSize / font.UnitsPerEm;
        _boldOffset = bold ? Math.Max(1, (Int32)Math.Round(pixelSize / 24f)) : 0;

        var ascent = (Int32)Math.Round(font.Ascender * _scale);
        var descent = (Int32)Math.Round(-font.Descender * _scale);
        if (ascent <= 0) ascent = (Int32)Math.Round(pixelSize * 0.8f);
        if (descent <= 0) descent = (Int32)Math.Round(pixelSize * 0.2f);

        Ascent = ascent;
        Descent = descent;
        LineHeight = ascent + descent;
    }

    /// <summary>从字体文件创建字形来源</summary>
    /// <param name="path">字体文件路径</param>
    /// <param name="pixelSize">字号（像素）</param>
    /// <param name="bold">是否合成加粗</param>
    /// <param name="italic">是否合成倾斜</param>
    /// <returns>字形来源</returns>
    public static TtfGlyphSource FromFile(String path, Single pixelSize, Boolean bold = false, Boolean italic = false) =>
        new(TrueTypeFont.LoadFromFile(path), pixelSize, bold, italic);
    #endregion

    #region 方法
    /// <summary>尝试获取字符字形</summary>
    /// <param name="ch">字符</param>
    /// <param name="glyph">字形</param>
    /// <returns>字体收录该字符时返回 true</returns>
    public Boolean TryGetGlyph(Char ch, out BitmapGlyph glyph) => TryGetGlyph((Int32)ch, out glyph);

    /// <summary>按 Unicode 码点获取字形</summary>
    /// <param name="codePoint">Unicode 码点</param>
    /// <param name="glyph">字形</param>
    /// <returns>字体收录该码点且存在可栅格化轮廓时返回 true</returns>
    public Boolean TryGetGlyph(Int32 codePoint, out BitmapGlyph glyph)
    {
        glyph = default;

        var index = Font.GetGlyphIndex(codePoint);
        if (index <= 0) return false;

        glyph = _cache.GetOrAdd(index, Render);

        return glyph.Width > 0;
    }

    /// <summary>测量字符串的排版宽度</summary>
    /// <param name="text">文本</param>
    /// <returns>排版宽度（像素），未收录字符按 0 计入</returns>
    public Int32 MeasureText(String text)
    {
        if (String.IsNullOrEmpty(text)) return 0;

        var width = 0;
        foreach (var ch in text)
        {
            var index = Font.GetGlyphIndex(ch);
            if (index <= 0) continue;

            width += GetAdvance(index);
        }

        return width;
    }
    #endregion

    #region 栅格化
    private Int32 GetAdvance(Int32 glyphIndex)
    {
        var advance = (Int32)Math.Round(Font.GetAdvanceWidth(glyphIndex) * _scale) + _boldOffset;

        return advance > 0 ? advance : 1;
    }

    private BitmapGlyph Render(Int32 glyphIndex)
    {
        var advance = GetAdvance(glyphIndex);
        if (!Font.TryGetPath(glyphIndex, out var path) || path.CommandCount == 0)
            return new BitmapGlyph(1, LineHeight, advance, new Byte[LineHeight]);

        var bounds = path.GetBounds();
        if (bounds.Width <= 0 && bounds.Height <= 0) return new BitmapGlyph(1, LineHeight, advance, new Byte[LineHeight]);

        var shear = Italic ? ItalicShear : 0f;
        var left = bounds.X;
        var right = bounds.X + bounds.Width;
        if (shear != 0)
        {
            // 错切后四个角点的 X 范围
            var x0 = bounds.X + shear * bounds.Y;
            var x1 = bounds.X + shear * (bounds.Y + bounds.Height);
            var x2 = bounds.X + bounds.Width + shear * bounds.Y;
            var x3 = bounds.X + bounds.Width + shear * (bounds.Y + bounds.Height);
            left = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3));
            right = Math.Max(Math.Max(x0, x1), Math.Max(x2, x3));
        }

        // 轮廓可能超出升部/降部（如重音符号），按实际墨迹扩边，避免裁切
        var inkTop = (bounds.Y + bounds.Height) * _scale;
        var inkBottom = bounds.Y * _scale;
        var extraTop = inkTop > Ascent ? (Int32)Math.Ceiling(inkTop - Ascent) : 0;
        var extraBottom = -inkBottom > Descent ? (Int32)Math.Ceiling(-inkBottom - Descent) : 0;

        var width = (Int32)Math.Ceiling((right - left) * _scale) + _boldOffset;
        var height = LineHeight + extraTop + extraBottom;
        if (width <= 0) width = 1;
        if (width > 4096 || height > 4096 || height <= 0) return new BitmapGlyph(1, LineHeight, advance, new Byte[LineHeight]);

        var frame = ImageFrame.Create(width, height, PixelFormat.Rgba32);
        var canvas = new ImageCanvas(frame);
        var matrix = new ImageMatrix(
            _scale, 0,
            shear * _scale, -_scale,
            -left * _scale,
            Ascent + extraTop);
        var color = ImageColor.FromArgb(255, 255, 255, 255);
        canvas.FillPath(path, matrix, color, ImageFillRule.NonZero);

        // 合成加粗：横向再叠一层偏移 1/24 em 的墨迹
        if (_boldOffset > 0)
        {
            var boldMatrix = new ImageMatrix(
                _scale, 0,
                shear * _scale, -_scale,
                -left * _scale + _boldOffset,
                Ascent + extraTop);
            canvas.FillPath(path, boldMatrix, color, ImageFillRule.NonZero);
        }

        var coverage = new Byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var row = frame.GetRowSpan(y);
            for (var x = 0; x < width; x++) coverage[y * width + x] = row[x * 4 + 3];
        }

        return new BitmapGlyph(width, height, advance, coverage);
    }
    #endregion
}
