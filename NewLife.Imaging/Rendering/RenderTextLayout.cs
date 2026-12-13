namespace NewLife.Imaging.Rendering;

/// <summary>文本对齐方式</summary>
public enum RenderTextAlignment
{
    /// <summary>左对齐</summary>
    Left = 0,

    /// <summary>居中</summary>
    Center = 1,

    /// <summary>右对齐</summary>
    Right = 2
}

/// <summary>排版后的单个字形</summary>
public readonly struct RenderTextGlyph
{
    /// <summary>Unicode 码点</summary>
    public Int32 CodePoint { get; }

    /// <summary>实际使用的字体</summary>
    public RenderFont Font { get; }

    /// <summary>字形索引</summary>
    public Int32 GlyphIndex { get; }

    /// <summary>相对行首的 X 偏移</summary>
    public Single X { get; }

    /// <summary>创建字形</summary>
    /// <param name="codePoint">Unicode 码点</param>
    /// <param name="font">字体</param>
    /// <param name="glyphIndex">字形索引</param>
    /// <param name="x">相对行首的 X 偏移</param>
    public RenderTextGlyph(Int32 codePoint, RenderFont font, Int32 glyphIndex, Single x)
    {
        CodePoint = codePoint;
        Font = font;
        GlyphIndex = glyphIndex;
        X = x;
    }
}

/// <summary>排版后的一行文字</summary>
public sealed class RenderTextLine
{
    /// <summary>字形序列</summary>
    public IReadOnlyList<RenderTextGlyph> Glyphs { get; }

    /// <summary>行宽（像素）</summary>
    public Single Width { get; internal set; }

    /// <summary>行首相对排版起点的 X 偏移，由对齐方式决定</summary>
    public Single X { get; internal set; }

    /// <summary>基线相对排版起点的 Y 偏移</summary>
    public Single Baseline { get; internal set; }

    internal RenderTextLine(IReadOnlyList<RenderTextGlyph> glyphs, Single width)
    {
        Glyphs = glyphs;
        Width = width;
    }
}

/// <summary>文本排版结果</summary>
/// <remarks>
/// 支持按宽度自动换行、左/中/右对齐与多段落（换行符分段）。
/// 换行机会：空白字符处优先断开，中文等无空白文本在任意字符处断开；
/// 不做连字、双向文字与复杂脚本整形。
/// </remarks>
public sealed class RenderTextLayout
{
    #region 属性
    /// <summary>所有行</summary>
    public IReadOnlyList<RenderTextLine> Lines { get; }

    /// <summary>排版宽度（像素）</summary>
    public Single Width { get; }

    /// <summary>排版高度（像素）</summary>
    public Single Height { get; }

    /// <summary>行高（像素）</summary>
    public Single LineHeight { get; }
    #endregion

    #region 构造
    private RenderTextLayout(List<RenderTextLine> lines, Single width, Single height, Single lineHeight)
    {
        Lines = lines;
        Width = width;
        Height = height;
        LineHeight = lineHeight;
    }
    #endregion

    #region 排版
    /// <summary>按宽度、对齐方式与行高排版文本</summary>
    /// <param name="text">文本内容，换行符分段</param>
    /// <param name="fonts">字体集合，第一个为默认字体</param>
    /// <param name="maxWidth">最大行宽（像素），默认不换行</param>
    /// <param name="alignment">对齐方式，默认左对齐</param>
    /// <param name="lineHeight">行高（像素），0 表示使用默认字体的行高</param>
    /// <returns>排版结果</returns>
    public static RenderTextLayout Create(String text, RenderFontCollection fonts, Single maxWidth = Single.MaxValue, RenderTextAlignment alignment = RenderTextAlignment.Left, Single lineHeight = 0)
    {
        if (fonts == null) throw new ArgumentNullException(nameof(fonts));

        if (lineHeight <= 0) lineHeight = fonts.DefaultFont.LineHeight;
        if (maxWidth < 0) maxWidth = 0;

        var lines = new List<RenderTextLine>();
        if (!String.IsNullOrEmpty(text))
        {
            var start = 0;
            for (var i = 0; i <= text.Length; i++)
            {
                if (i != text.Length && text[i] != '\n') continue;

                var paragraph = text.Substring(start, i - start).TrimEnd('\r');
                WrapParagraph(paragraph, fonts, maxWidth, lines);
                start = i + 1;
            }
        }

        var width = 0f;
        foreach (var line in lines)
        {
            if (line.Width > width) width = line.Width;
        }

        var ascent = fonts.DefaultFont.Ascent;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            line.Baseline = ascent + i * lineHeight;
            line.X = alignment switch
            {
                RenderTextAlignment.Center => (width - line.Width) / 2,
                RenderTextAlignment.Right => width - line.Width,
                _ => 0,
            };
        }

        return new RenderTextLayout(lines, width, lines.Count * lineHeight, lineHeight);
    }

    private static void WrapParagraph(String paragraph, RenderFontCollection fonts, Single maxWidth, List<RenderTextLine> lines)
    {
        var startCount = lines.Count;
        var pending = new List<TextRun>();
        var lastSpace = -1;
        // 行宽增量维护：每加入一个字只前进一步，不再对整行重新测量（FX-2）
        var width = 0f;
        var wrap = maxWidth < Single.MaxValue;

        foreach (var run in Enumerate(paragraph, fonts))
        {
            if (pending.Count > 0) width += Advance(pending[pending.Count - 1], run);
            pending.Add(run);
            width += run.Font.GetCachedAdvance(run.GlyphIndex);
            if (run.IsSpace) lastSpace = pending.Count - 1;

            while (wrap && pending.Count > 1 && width > maxWidth)
            {
                var breakIndex = lastSpace >= 0 ? lastSpace : pending.Count - 1;
                if (breakIndex <= 0) breakIndex = 1;

                lines.Add(CreateLine(pending, 0, breakIndex));

                var remove = lastSpace >= 0 ? breakIndex + 1 : breakIndex;
                pending.RemoveRange(0, remove);
                lastSpace = FindLastSpace(pending);
                width = Measure(pending, 0, pending.Count);
            }
        }

        if (pending.Count > 0)
            lines.Add(CreateLine(pending, 0, pending.Count));
        else if (lines.Count == startCount)
            lines.Add(CreateLine([], 0, 0));
    }

    private static IEnumerable<TextRun> Enumerate(String text, RenderFontCollection fonts)
    {
        for (var i = 0; i < text.Length; i++)
        {
            Int32 codePoint;
            if (Char.IsHighSurrogate(text[i]) && i + 1 < text.Length && Char.IsLowSurrogate(text[i + 1]))
            {
                codePoint = Char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }
            else
            {
                codePoint = text[i];
            }

            var font = fonts.FindFont(codePoint);
            var glyphIndex = font.GetGlyphIndex(codePoint);
            var isSpace = codePoint == ' ' || codePoint == '\t' || codePoint == 0x3000;

            yield return new TextRun(codePoint, font, glyphIndex, isSpace);
        }
    }

    private static RenderTextLine CreateLine(List<TextRun> runs, Int32 start, Int32 count)
    {
        var glyphs = new List<RenderTextGlyph>(count);
        var x = 0f;
        RenderFont previousFont = null;
        var previousGlyph = -1;

        for (var i = start; i < start + count; i++)
        {
            var run = runs[i];
            if (previousFont == run.Font) x += run.Font.GetKerning(previousGlyph, run.GlyphIndex);

            glyphs.Add(new RenderTextGlyph(run.CodePoint, run.Font, run.GlyphIndex, x));
            x += run.Font.GetCachedAdvance(run.GlyphIndex);

            previousFont = run.Font;
            previousGlyph = run.GlyphIndex;
        }

        return new RenderTextLine(glyphs, x);
    }

    private static Single Measure(List<TextRun> runs, Int32 start, Int32 count)
    {
        var width = 0f;
        RenderFont previousFont = null;
        var previousGlyph = -1;

        for (var i = start; i < start + count; i++)
        {
            var run = runs[i];
            if (previousFont == run.Font) width += run.Font.GetKerning(previousGlyph, run.GlyphIndex);

            width += run.Font.GetCachedAdvance(run.GlyphIndex);

            previousFont = run.Font;
            previousGlyph = run.GlyphIndex;
        }

        return width;
    }

    private static Single Advance(TextRun previous, TextRun current)
    {
        var width = current.Font.GetCachedAdvance(current.GlyphIndex);
        if (previous.Font == current.Font) width += current.Font.GetKerning(previous.GlyphIndex, current.GlyphIndex);

        return width;
    }

    private static Int32 FindLastSpace(List<TextRun> runs)
    {
        for (var i = runs.Count - 1; i >= 0; i--)
        {
            if (runs[i].IsSpace) return i;
        }

        return -1;
    }

    private readonly struct TextRun
    {
        public readonly Int32 CodePoint;
        public readonly RenderFont Font;
        public readonly Int32 GlyphIndex;
        public readonly Boolean IsSpace;

        public TextRun(Int32 codePoint, RenderFont font, Int32 glyphIndex, Boolean isSpace)
        {
            CodePoint = codePoint;
            Font = font;
            GlyphIndex = glyphIndex;
            IsSpace = isSpace;
        }
    }
    #endregion
}
